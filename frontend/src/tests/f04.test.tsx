// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, within } from "@testing-library/react"
import { afterEach, expect, it, vi } from "vitest"
import { accessFor, parseRoute } from "../app/routes"
import { QuickQuestion } from "../features/assistant/QuickQuestion"
import { Copilot, type EntityContext } from "../features/copilot/Copilot"
import { Approvals } from "../features/investigations/Approvals"
import { WorkflowStages } from "../features/investigations/ExecutionPanels"
import { Investigations } from "../features/investigations/Investigations"
import type { Progress } from "../features/investigations/contracts"
import { Knowledge } from "../features/knowledge/Knowledge"
import { installDialogFixture } from "./dialogFixture"
import type { Send } from "../shared/api/api"

const caseId = "62ea64a9-9b96-432e-9ef0-3fc335776d22"
const id = "11b0141c-c37d-4c64-94da-a4eabaa26902"
const date = "2026-03-02T09:00:00Z"
const future = "2099-12-02T09:00:00Z"
const sseHeaders = { "Content-Type": "text/event-stream" }
const frame = (type: string, value: unknown) => "event: " + type + "\r\ndata: " + JSON.stringify(value) + "\r\n\r\n"
const occurrence = (sequence: number, type: string, occurredAtUtc: string): Progress => ({
  sequence, type, occurredAtUtc, caseId, executionId: id, correlationId: null,
  stage: "Transaction", tool: null, terminal: false, state: "Running",
})
installDialogFixture()

afterEach(() => {
  cleanup()
  history.replaceState(null, "", "/")
  vi.restoreAllMocks()
})

it("streams a stateless answer, retains partial Markdown on stop and returns focus", async () => {
  let stream!: ReadableStreamDefaultController<Uint8Array>
  const cancel = vi.fn()
  const send = vi.fn<Send>(async () => new Response(new ReadableStream<Uint8Array>({
    start(controller) { stream = controller }, cancel,
  }), { headers: sseHeaders }))
  render(<QuickQuestion send={send} />)
  const composer = screen.getByRole("textbox", { name: "Question" })
  fireEvent.click(screen.getByRole("button", { name: /suspicious transaction/ }))
  expect(document.activeElement).toBe(composer)
  fireEvent.click(screen.getByRole("button", { name: "Send question" }))
  expect(send.mock.calls[0][0]).toBe("/api/ai/chat/stream")
  const data = new TextEncoder().encode(frame("delta", { text: "**Review** [unsafe](https://example.test) ![tracking](https://example.test/img)" }))
  await act(async () => { stream.enqueue(data.slice(0, 7)); stream.enqueue(data.slice(7)) })
  await screen.findByText("Receiving response")
  fireEvent.click(screen.getByRole("button", { name: "Stop response" }))
  expect(await screen.findByText("Review")).toHaveProperty("tagName", "STRONG")
  expect(screen.queryByRole("link")).toBeNull()
  expect(screen.queryByRole("img")).toBeNull()
  expect(screen.getByRole("status").textContent).toMatch(/Response stopped/)
  expect(document.activeElement).toBe(composer)
  expect(send.mock.calls[0][1]?.signal?.aborted).toBe(true)
  expect(cancel).toHaveBeenCalledOnce()
})

it("visualizes only returned stages and uses journal timestamps for duration", () => {
  const started = occurrence(1, "stage.started", date)
  const finished = occurrence(2, "stage.completed", "2026-03-02T09:00:02Z")
  const { rerender } = render(<WorkflowStages stages={[]} evidence={[]} events={[started]} state="Running" />)
  expect(screen.getByText("Active")).toBeTruthy()
  rerender(<WorkflowStages stages={[{ stage: "Transaction", conclusion: "Review", modelVersion: "fixture", evidenceIds: [id] }]}
    evidence={[]} events={[started, finished]} state="Completed" />)
  const stages = screen.getByRole("list", { name: "Workflow stages" })
  expect(within(stages).getAllByRole("listitem")).toHaveLength(1)
  expect(within(stages).getByText("Duration 2 s")).toBeTruthy()
  expect(within(stages).queryByText(id)).toBeNull()
  rerender(<WorkflowStages stages={[]} evidence={[]} events={[started]} state="Cancelled" />)
  expect(screen.getByText("Completion unrecorded")).toBeTruthy()
})

it("requires confirmation to start and uses the existing case-scoped command", async () => {
  const send = vi.fn<Send>(async (_, init) => init?.method === "POST" ? Response.json({}, { status: 202 }) :
    Response.json({ items: [], nextOffset: null }))
  render(<Investigations send={send} caseScope={caseId} openCase={() => undefined} />)
  fireEvent.click(screen.getByRole("button", { name: "Start AI investigation" }))
  expect(send.mock.calls.some(([, init]) => init?.method === "POST")).toBe(false)
  fireEvent.click(within(screen.getByRole("dialog")).getByRole("button", { name: "Confirm" }))
  await screen.findByText(/Gateway returned a workflow status/)
  expect(send).toHaveBeenCalledWith("/api/investigations/" + caseId + "/start", { method: "POST" })
})

const approval = { id, investigationId: caseId, workflowId: id, status: "Pending", route: "Normal",
  recommendation: "StandardReview", checkpointVersion: 4, createdAtUtc: date, expiresAtUtc: future }
const executionDetails = { evidence: [{ id, kind: "Transaction" }], report: { route: "Normal",
  nextStep: "StandardReview", policyVersion: "2", draftedAtUtc: date, unavailableSources: [], policyAssessment: null } }

it("keeps the approval route gated and handles independent reviewer denial", async () => {
  expect(accessFor({ id, roles: ["banking-reader"], permissions: ["banking-reader"], displayName: "Reader" }).permitted("approvals")).toBe(false)
  const send = vi.fn<Send>(async (path, init) => {
    if (init?.method === "POST") return Response.json({ code: "approval.separation_of_duties" },
      { status: 403, headers: { "Content-Type": "application/problem+json" } })
    if (path.endsWith("/pending")) return Response.json([approval])
    return Response.json(path.includes("/executions/") ? executionDetails : approval)
  })
  render(<Approvals send={send} initialApproval="" />)
  fireEvent.click(await screen.findByRole("button", { name: /Standard Review/i }))
  const dialog = screen.getByRole("dialog")
  expect((await within(dialog).findByRole("link", { name: caseId })).getAttribute("href")).toContain("view=fraud-case")
  const approve = await within(dialog).findByRole("button", { name: "Approve advisory report" })
  fireEvent.click(approve)
  fireEvent(screen.getByRole("dialog", { name: "Approve advisory report?" }), new Event("cancel", { bubbles: true, cancelable: true }))
  expect(screen.getByRole("dialog", { name: "Approval details" })).toBe(dialog)
  expect(screen.queryByRole("dialog", { name: "Approve advisory report?" })).toBeNull()
  fireEvent.click(approve)
  fireEvent.click(screen.getByRole("button", { name: "Confirm" }))
  await screen.findByText("The workflow requester cannot review their own report.")
  await screen.findByRole("heading", { name: "Advisory report" })
  expect(screen.queryByRole("button", { name: "Approve advisory report" })).toBeNull()
  expect(send.mock.calls.filter(([, init]) => init?.method === "POST").map(([path, init]) => [path, JSON.parse(String(init?.body))]))
    .toEqual([["/api/approvals/" + id + "/approve", { checkpointVersion: 4 }]])
})

it("refreshes a conflicted approval and uses the new version only after another confirmation", async () => {
  let version = 4
  let status = "Pending"
  const send = vi.fn<Send>(async (path, init) => {
    if (init?.method === "POST") {
      if (version++ === 4) return new Response(null, { status: 409 })
      status = "Rejected"
      return Response.json({})
    }
    if (path.endsWith("/pending")) return Response.json([])
    return Response.json(path.includes("/executions/") ? executionDetails : { ...approval, checkpointVersion: version, status })
  })
  render(<Approvals send={send} initialApproval={id} />)
  fireEvent.click(await screen.findByRole("button", { name: "Approve advisory report" }))
  fireEvent.click(await screen.findByRole("button", { name: "Confirm" }))
  await screen.findByText(/This record was changed/)
  await screen.findByText("5")
  fireEvent.click(await screen.findByRole("button", { name: "Reject advisory report" }))
  fireEvent.click(await screen.findByRole("button", { name: "Confirm" }))
  await screen.findByText("Rejected")
  expect(send.mock.calls.filter(([, init]) => init?.method === "POST").map(([, init]) => JSON.parse(String(init?.body))))
    .toEqual([{ checkpointVersion: 4 }, { checkpointVersion: 5 }])
})

it.each<EntityContext["entityType"]>(["Customer", "Account", "CreditApplication", "ComplianceCase", "Transaction", "FraudInvestigation"])(
  "honors evidence scope and separates policy availability for %s", async entityType => {
    const evidence = { entityType: "Transaction", entityId: caseId, amount: 25, currency: "EUR", occurredAtUtc: date }
    const send = vi.fn<Send>(async () => new Response(
      frame("evidence", evidence) + frame("done", { evidenceStatus: "available", policyStatus: "unavailable",
        advisory: "Policy guidance is currently unavailable.", suggestedQuestions: [] }), { headers: sseHeaders }))
    render(<Copilot send={send} context={{ entityType, entityId: id }} />)
    const input = screen.getByRole("textbox", { name: "Contextual question" })
    fireEvent.click(within(screen.getByRole("group", { name: "Suggested questions" })).getByRole("button"))
    expect(document.activeElement).toBe(input)
    fireEvent.click(screen.getByRole("button", { name: "Ask Copilot" }))
    await screen.findByText("Policy evidence is unavailable.")
    expect(Boolean(screen.queryByLabelText("Authorized synthetic transaction evidence"))).toBe(entityType === "FraudInvestigation")
  }
)

it("navigates from a validated citation to the document record and shows a concealed record", async () => {
  const send = vi.fn<Send>(async path => path.endsWith("/ask") ? Response.json({
    supported: true, answer: "**See policy**", citations: [{ documentId: id, chunkId: id,
      source: "Review policy", version: "2", location: "Section 4", quote: "Seek review." }],
  }) : path.endsWith(id) ? new Response(null, { status: 404 }) : Response.json({ items: [], nextOffset: null }))
  const { rerender } = render(<Knowledge send={send} canWrite={false} />)
  fireEvent.change(screen.getByLabelText("Search terms or policy question"), { target: { value: "What do I review?" } })
  fireEvent.click(screen.getByRole("button", { name: "Ask policy question" }))
  const link = await screen.findByRole("link", { name: "Open current document record" })
  expect(screen.getByText(/Review policy v2.*Section 4/)).toBeTruthy()
  fireEvent.click(link)
  const route = parseRoute(location.search)
  expect(route).toMatchObject({ view: "knowledge", id })
  rerender(<Knowledge key={route.id} send={send} canWrite={false} initialDocument={route.id} />)
  await screen.findByText("This record is unavailable.")
})

it("archives and deletes a policy only with current revisions and after retention", async () => {
  installDialogFixture()
  let archived = false
  let eligible = false
  let removed = false
  const send = vi.fn<Send>(async (path, init) => {
    if (init?.method === "PATCH") {
      expect(path).toBe("/api/knowledge/documents/" + id + "/lifecycle")
      expect(JSON.parse(String(init.body))).toEqual({ revision: "active-revision", lifecycle: "Archived" })
      archived = true
      return Response.json({})
    }
    if (init?.method === "DELETE") {
      expect(path).toBe("/api/knowledge/documents/" + id + "?revision=archived-revision")
      removed = true
      return new Response(null, { status: 204 })
    }
    const document = { metadata: { documentId: id, source: "Review policy", version: "2", effectiveDate: "2026-03-02",
      classification: "Internal", accessPolicies: ["compliance-officer"] }, revision: archived ? "archived-revision" : "active-revision",
      lifecycle: archived ? "Archived" : "Active", indexState: "Indexed", indexed: null, archivedAtUtc: archived ? date : null,
      deleteEligibleAtUtc: archived ? eligible ? date : future : null, canReindex: !archived }
    return Response.json(path.endsWith(id) ? { document, history: [], pendingMetadata: null }
      : { items: removed ? [] : [document], nextOffset: null })
  })
  render(<Knowledge send={send} canWrite initialDocument={id} />)
  fireEvent.click(await screen.findByRole("button", { name: "Archive" }))
  fireEvent.click(await screen.findByRole("button", { name: "Confirm" }))
  await screen.findByText("Document archived.")
  await screen.findByText(/Permanent deletion requires/)
  expect(screen.queryByRole("button", { name: "Delete" })).toBeNull()
  eligible = true
  fireEvent.click(screen.getByRole("button", { name: "Refresh" }))
  fireEvent.click(await screen.findByRole("button", { name: "Delete" }))
  fireEvent.click(await screen.findByRole("button", { name: "Confirm" }))
  await screen.findByText("Document deleted.")
})
