// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react"
import { afterEach, expect, it, vi } from "vitest"
import { Administration, adminPath } from "./Administration"
import type { Send } from "./api"

const id = "11b0141c-c37d-4c64-94da-a4eabaa26902"
const user = { id, displayName: "Example user", email: "example@example.test", enabled: true, emailConfirmed: true }
const permissions = { accounts: false, roles: false, resources: false, audit: false }

afterEach(cleanup)

it("applies directory filters and confirms an account action before sending it", async () => {
  const send = vi.fn<Send>(async (path, request) => {
    if (request?.method === "PUT") return new Response(null, { status: 409 })
    if (path.includes("/sessions?")) return Response.json({ items: [], nextOffset: null })
    if (path.endsWith(id)) return Response.json({ account: user, roles: [], permissions: [], canManage: true })
    return Response.json({ items: [user], nextOffset: null })
  })
  render(<Administration send={send} capabilities={{ ...permissions, accounts: true }} />)
  expect(screen.queryByRole("button", { name: "Roles and permissions" })).toBeNull()
  fireEvent.change(screen.getByLabelText("Search users"), { target: { value: "example" } })
  fireEvent.click(screen.getByRole("button", { name: "Search" }))
  await waitFor(() => expect(send.mock.calls.some(([path]) => path.includes("search=example"))).toBe(true))
  fireEvent.click(await screen.findByRole("button", { name: /Example user/ }))
  fireEvent.click(await screen.findByRole("button", { name: "Deactivate" }))
  expect(send.mock.calls.some(([, request]) => request?.method === "PUT")).toBe(false)
  fireEvent.click(screen.getByRole("button", { name: "Confirm" }))
  expect((await screen.findByRole("alert")).textContent).toContain("Review the latest version")
  expect(send.mock.calls.some(([path, request]) => path === adminPath + "/users/" + id + "/enabled" &&
    request?.method === "PUT" && request.body === '{"enabled":false}')).toBe(true)
})

it("shows audit details and hides account and resource actions for an auditor", async () => {
  const send = vi.fn<Send>(async () => Response.json({ items: [{ id, actorId: id, entityId: id, action: "grant.revoked",
    occurredAtUtc: "2026-12-02T10:00:00Z", outcome: "succeeded", correlationId: "audit-reference",
    previousState: "Customers/a/read", resultingState: null }], nextOffset: null }))
  render(<Administration send={send} capabilities={{ ...permissions, audit: true }} />)
  expect(screen.queryByRole("button", { name: "Users" })).toBeNull()
  expect(screen.queryByRole("button", { name: "Resource access" })).toBeNull()
  fireEvent.click(await screen.findByRole("button", { name: "View details" }))
  expect(screen.getByText("audit-reference")).toBeTruthy()
  expect(screen.getByText("Customers/a/read")).toBeTruthy()
})
