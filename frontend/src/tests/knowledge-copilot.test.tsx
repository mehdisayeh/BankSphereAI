// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, within } from "@testing-library/react"
import { afterEach, expect, it, vi } from "vitest"
import { Knowledge } from "../features/knowledge/Knowledge"
import { Copilot } from "../features/copilot/Copilot"
import type { Send } from "../shared/api/api"

const id = "11b0141c-c37d-4c64-94da-a4eabaa26902"
const revision = "62ea64a9-9b96-432e-9ef0-3fc335776d22"
const metadata = { documentId: id, source: "Due diligence", version: "2", effectiveDate: "2025-01-01",
  classification: "Restricted", accessPolicies: ["compliance-officer"] }
const document = { metadata, revision, lifecycle: "Active", indexState: "Failed", indexed: null,
  archivedAtUtc: null, deleteEligibleAtUtc: null, canReindex: true }
const citation = { chunkId: id, documentId: id, source: metadata.source, version: "2", quote: "Seek independent review.", location: "Section 1" }

afterEach(cleanup)

it("applies catalog filters and pages on the server, then retries indexing with the current revision", async () => {
  const send = vi.fn<Send>(async (path, init) => {
    if (init?.method === "POST") {
      expect(path).toBe("/api/knowledge/documents/" + id + "/reindex?revision=" + revision)
      return Response.json({})
    }
    if (path.endsWith(id)) return Response.json({ document, history: [{ metadata: { ...metadata, version: "1" } }] })
    const params = new URLSearchParams(path.split("?")[1])
    expect(params.get("limit")).toBe("25")
    return Response.json(params.get("offset") === "25" ? { items: [], nextOffset: null } : { items: [document], nextOffset: 25 })
  })
  render(<Knowledge send={send} canWrite />)
  await screen.findByText("Due diligence")
  fireEvent.change(screen.getByLabelText("Search source or version"), { target: { value: "diligence" } })
  fireEvent.change(screen.getByLabelText("Lifecycle"), { target: { value: "Active" } })
  fireEvent.click(screen.getByRole("button", { name: "Apply filters" }))
  await screen.findByText("Due diligence")
  expect(send.mock.calls.at(-1)?.[0]).toContain("search=diligence&lifecycle=Active")
  fireEvent.click(screen.getByRole("button", { name: "Next" }))
  await screen.findByText("No matching documents.")
  fireEvent.click(screen.getByRole("button", { name: "Previous" }))
  fireEvent.click(await screen.findByRole("button", { name: /Due diligence/ }))
  await screen.findByText(/Due diligence v1/)
  fireEvent.click(screen.getByRole("button", { name: "Retry indexing" }))
  await screen.findByText("Index rebuilt.")
})

it("sends a replacement as multipart with the selected document revision", async () => {
  const send = vi.fn<Send>(async (path, init) => {
    if (init?.method === "POST") {
      expect(path).toBe("/api/knowledge/documents")
      const body = init.body as FormData
      expect(body.get("documentId")).toBe(id)
      expect(body.get("revision")).toBe(revision)
      expect(body.get("version")).toBe("3")
      expect(body.get("file")).toBeInstanceOf(File)
      expect(init.headers).toBeUndefined()
      return Response.json({ document: { metadata } }, { status: 201 })
    }
    if (path.endsWith(id)) return Response.json({ document, history: [], pendingMetadata: null })
    return Response.json({ items: [document], nextOffset: null })
  })
  render(<Knowledge send={send} canWrite />)
  fireEvent.click(await screen.findByRole("button", { name: /Due diligence/ }))
  await screen.findByText("No previous indexed revisions.")
  const form = screen.getByRole("button", { name: "Upload" }).closest("form")!
  fireEvent.change(within(form).getByLabelText("Version"), { target: { value: "3" } })
  fireEvent.change(within(form).getByLabelText("File"), { target: { files: [new File(["Policy"], "policy.md")] } })
  fireEvent.click(within(form).getByLabelText("Replace selected document"))
  fireEvent.submit(form)
  await screen.findByText("Policy upload completed.")
})

it("shows policy citations and omits write actions for readers", async () => {
  const send = vi.fn<Send>(async (path, init) => {
    if (path.endsWith("/ask")) {
      expect(JSON.parse(String(init?.body))).toEqual({ query: "What evidence is required?" })
      return Response.json({ supported: true, answer: citation.quote, citations: [citation] })
    }
    return new Response(null, { status: 403 })
  })
  render(<Knowledge send={send} canWrite={false} />)
  await screen.findByRole("alert")
  expect(screen.queryByRole("button", { name: "Upload" })).toBeNull()
  fireEvent.change(screen.getByLabelText("Search terms or policy question"), { target: { value: "What evidence is required?" } })
  fireEvent.click(screen.getByRole("button", { name: "Ask policy question" }))
  expect(await screen.findByRole("list", { name: "Policy citations" })).toBeTruthy()
})

const frame = (type: string, value: unknown) => new TextEncoder().encode("event: " + type + "\ndata: " + JSON.stringify(value) + "\n\n")

it("renders contextual results as frames arrive, including unavailable evidence and follow-ups", async () => {
  let stream!: ReadableStreamDefaultController<Uint8Array>
  const body = new ReadableStream<Uint8Array>({ start(controller) { stream = controller } })
  const send = vi.fn<Send>(async (path, init) => {
    expect(path).toBe("/api/ai/copilot/stream")
    expect(JSON.parse(String(init?.body))).toEqual({ entityId: id, entityType: "Account", question: "What evidence is required?" })
    return new Response(body, { headers: { "Content-Type": "text/event-stream" } })
  })
  render(<Copilot send={send} context={{ entityId: id, entityType: "Account" }} />)
  fireEvent.change(screen.getByLabelText("Contextual question"), { target: { value: "What evidence is required?" } })
  fireEvent.click(screen.getByRole("button", { name: "Ask Copilot" }))
  await act(async () => { stream.enqueue(frame("status", { stage: "checking_policies" })) })
  await screen.findByText("Checking policy evidence...")
  await act(async () => { stream.enqueue(frame("citation", citation)) })
  await screen.findByRole("list", { name: "Policy citations" })
  expect(screen.queryByText("Approved entity evidence is unavailable.")).toBeNull()
  await act(async () => { stream.enqueue(frame("done", { evidenceStatus: "unavailable", policyStatus: "supported",
    advisory: "Seek review.", suggestedQuestions: ["What should the reviewer check?"] })) })
  await screen.findByText("Approved entity evidence is unavailable.")
  fireEvent.click(screen.getByRole("button", { name: "What should the reviewer check?" }))
  expect((screen.getByLabelText("Contextual question") as HTMLTextAreaElement).value).toBe("What should the reviewer check?")
})

it("cancels the active Copilot request", async () => {
  const cancel = vi.fn()
  const send = vi.fn<Send>(async () => new Response(new ReadableStream({ cancel }),
    { headers: { "Content-Type": "text/event-stream" } }))
  render(<Copilot send={send} context={{ entityId: id, entityType: "Transaction" }} />)
  fireEvent.change(screen.getByLabelText("Contextual question"), { target: { value: "What evidence is required?" } })
  fireEvent.click(screen.getByRole("button", { name: "Ask Copilot" }))
  await act(async () => {})
  fireEvent.click(screen.getByRole("button", { name: "Cancel request" }))
  await screen.findByText("Request cancelled.")
  expect(send.mock.calls[0][1]?.signal?.aborted).toBe(true)
  expect(cancel).toHaveBeenCalledOnce()
})
