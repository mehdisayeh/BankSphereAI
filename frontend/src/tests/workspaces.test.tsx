// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react"
import { afterEach, describe, expect, it, vi } from "vitest"
import { Assistant } from "../features/assistant/Assistant"
import { Investigations } from "../features/investigations/Investigations"
import type { Send } from "../shared/api/api"
import { installDialogFixture } from "./dialogFixture"
import type { Details } from "../features/investigations/contracts"

const id = "11b0141c-c37d-4c64-94da-a4eabaa26902"
const caseId = "62ea64a9-9b96-432e-9ef0-3fc335776d22"
const date = "2026-12-02T09:00:00Z"
const conversation = { id, title: "Mortgage help", summary: "1 retained message", revision: 1,
  createdAtUtc: date, lastActivityAtUtc: date, expiresAtUtc: date }
const session = { ...conversation, messages: [{ role: "user", text: "My saved question" }] }
const execution: Details["execution"] = { caseVersion: 1, startedAtUtc: date, correlationId: null,
  status: { executionId: id, caseId, state: "Completed", revision: 10, route: "Normal", failure: null, updatedAtUtc: date } }
const details: Details = {
  execution, approvals: [], evidence: [{ id, kind: "Transaction" }],
  stages: [{ stage: "Evidence", conclusion: "Clear", modelVersion: "test", evidenceIds: [id, "restricted-reference"] }],
  report: { route: "Normal", nextStep: "StandardReview", draftedAtUtc: date, policyVersion: "1",
    unavailableSources: [], policyAssessment: null }
}
installDialogFixture()
afterEach(() => { cleanup(); vi.restoreAllMocks() })

describe("saved conversations", () => {
  it("searches, pages, restores, renames and deletes with the current revision", async () => {
    let title = session.title
    let revision = 1
    let deleted = false
    const send = vi.fn<Send>(async (path, options) => {
      if (options?.method === "PATCH") {
        expect(JSON.parse(String(options.body))).toEqual({ title: "Mortgage follow-up", revision: 1 })
        title = "Mortgage follow-up"; revision = 2
        return Response.json({ ...conversation, title, revision })
      }
      if (options?.method === "DELETE") {
        expect(path).toContain("?revision=2")
        deleted = true
        return new Response(null, { status: 204 })
      }
      if (path.includes(id)) return Response.json({ ...session, title, revision })
      const query = new URLSearchParams(path.split("?")[1])
      const offset = query.get("offset")
      return Response.json({ items: deleted || offset === "25" ? [] : [{ ...conversation, title, revision }],
        nextOffset: offset === "0" && !deleted ? 25 : null })
    })

    render(<Assistant send={send} />)
    await screen.findByText("Mortgage help")
    fireEvent.change(screen.getByLabelText("Search titles"), { target: { value: "mortgage" } })
    fireEvent.click(screen.getByRole("button", { name: "Search" }))
    await waitFor(() => expect(send.mock.calls.some(([path]) => path.includes("search=mortgage"))).toBe(true))
    await waitFor(() => expect((screen.getByRole("button", { name: "Next" }) as HTMLButtonElement).disabled).toBe(false))
    fireEvent.click(screen.getByRole("button", { name: "Next" }))
    await screen.findByText("No matching conversations.")
    fireEvent.click(screen.getByRole("button", { name: "Previous" }))
    fireEvent.click(await screen.findByRole("button", { name: /Mortgage help/ }))
    await screen.findByText("My saved question")
    fireEvent.change(screen.getByLabelText("Conversation title"), { target: { value: "Mortgage follow-up" } })
    fireEvent.click(screen.getByRole("button", { name: "Rename" }))
    await screen.findByRole("heading", { name: "Mortgage follow-up" })
    fireEvent.click(screen.getByRole("button", { name: "Delete" }))
    fireEvent.click(screen.getByRole("button", { name: "Confirm" }))
    await screen.findByText("Select a saved conversation or start a new one.")
    expect(screen.queryByText("My saved question")).toBeNull()
  })

  it("reloads a conflicted revision without retrying the mutation and clears denied content", async () => {
    let revision = 1
    const send = vi.fn<Send>(async (path, options) => {
      if (options?.method === "PATCH") {
        revision = 2
        return new Response(null, { status: 409 })
      }
      if (options?.method === "DELETE") return new Response(null, { status: 404 })
      return Response.json(path.includes(id) ? { ...session, revision, title: revision === 1 ? session.title : "Updated elsewhere" } :
        { items: [conversation], nextOffset: null })
    })

    render(<Assistant send={send} />)
    fireEvent.click(await screen.findByRole("button", { name: /Mortgage help/ }))
    fireEvent.click(await screen.findByRole("button", { name: "Rename" }))
    await screen.findByText(/This record was changed/)
    await screen.findByRole("heading", { name: "Updated elsewhere" })
    expect(send.mock.calls.filter(([, options]) => options?.method === "PATCH")).toHaveLength(1)
    fireEvent.click(screen.getByRole("button", { name: "Delete" }))
    fireEvent.click(screen.getByRole("button", { name: "Confirm" }))
    await screen.findByText("This record is unavailable.")
    expect(screen.queryByText("My saved question")).toBeNull()
  })
})

describe("execution history", () => {
  it("queries global filters and opens case scope and authorized details", async () => {
    const send = vi.fn<Send>(async path => Response.json(path.endsWith(id) ? details : { items: [execution], nextOffset: null }))
    const openCase = vi.fn()
    const { rerender } = render(<Investigations send={send} caseScope="" openCase={openCase} />)
    await screen.findByRole("button", { name: caseId })
    fireEvent.change(screen.getByLabelText("Case ID"), { target: { value: caseId } })
    fireEvent.change(screen.getByLabelText("State"), { target: { value: "Completed" } })
    fireEvent.change(screen.getByLabelText("From (UTC)"), { target: { value: "2026-12-01" } })
    fireEvent.click(screen.getByRole("button", { name: "Apply filters" }))
    await waitFor(() => expect(send.mock.calls.some(([path]) => path.includes("caseId=" + caseId) &&
      path.includes("state=Completed") && path.includes("fromUtc=2026-12-01"))).toBe(true))
    fireEvent.click(await screen.findByRole("button", { name: caseId }))
    expect(openCase).toHaveBeenCalledWith(caseId)
    rerender(<Investigations key={caseId} send={send} caseScope={caseId} openCase={openCase} />)
    fireEvent.click(await screen.findByRole("button", { name: id }))
    await screen.findByRole("heading", { name: "Advisory report" })
    expect(screen.queryByText("restricted-reference")).toBeNull()
    expect(send.mock.calls.some(([path]) => path.startsWith("/api/investigations/" + caseId + "/executions?"))).toBe(true)
  })

  it("shows a denied execution without exposing or streaming details", async () => {
    const send = vi.fn<Send>(async path => path.endsWith(id) ? new Response(null, { status: 403 }) :
      Response.json({ items: [execution], nextOffset: null }))
    render(<Investigations send={send} caseScope={caseId} openCase={() => undefined} />)
    fireEvent.click(await screen.findByRole("button", { name: id }))
    await screen.findByText("Access denied.")
    expect(screen.queryByRole("button", { name: "Watch progress" })).toBeNull()
    expect(send.mock.calls.some(([path]) => path.endsWith("/events"))).toBe(false)
  })
})
