// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react"
import { afterEach, expect, it, vi } from "vitest"
import { Administration, AuditLog, adminPath } from "../features/administration/Administration"
import { installDialogFixture } from "./dialogFixture"
import { accessFor } from "../app/routes"
import type { Send } from "../shared/api/api"

const id = "11b0141c-c37d-4c64-94da-a4eabaa26902"
const user = { id, displayName: "Example user", email: "example@example.test", enabled: true, emailConfirmed: true }
const permissions = { accounts: false, roles: false, resources: false, audit: false }

installDialogFixture()
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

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

const page = (items: unknown[], nextOffset: number | null = null) => Response.json({ items, nextOffset })
const subject = adminPath + "/users/" + id
const resourceId = "22b0141c-c37d-4c64-94da-a4eabaa26902"

it("uses the capabilities probe for navigation and denies direct entry to another duty", () => {
  const profile = { id, displayName: "Duty account", roles: [], permissions: [] }
  expect(accessFor(profile, permissions).permitted("administration")).toBe(false)
  const names = ["users", "roles", "resources", "audit"]
  const permitted = (caps: typeof permissions) => names.filter(name => accessFor(profile, caps).permitted(name))
  expect(permitted({ ...permissions, accounts: true })).toEqual(["users"])
  expect(permitted({ ...permissions, roles: true })).toEqual(["users", "roles"])
  expect(permitted({ ...permissions, resources: true })).toEqual(["users", "resources"])
  expect(permitted({ ...permissions, audit: true })).toEqual(["audit"])
  const send = vi.fn<Send>()
  const { rerender } = render(<Administration send={send} capabilities={permissions} initialView="resources" />)
  expect(screen.getByText(/Administration is unavailable/)).toBeTruthy()
  rerender(<Administration send={send} capabilities={{ ...permissions, accounts: true }} initialView="resources" />)
  expect(screen.getByText(/requires a dedicated administrative duty/)).toBeTruthy()
  expect(send).not.toHaveBeenCalled()
})

it("shows protected target details and suppresses account and session commands", async () => {
  const send = vi.fn<Send>(async path => path === subject
    ? Response.json({ account: user, roles: [], permissions: [], canManage: false })
    : path.includes("/sessions?") ? page([]) : page([user]))
  render(<Administration send={send} capabilities={{ ...permissions, accounts: true }} />)
  fireEvent.click(await screen.findByRole("button", { name: /Example user/ }))
  expect(await screen.findByText(/Protected account/)).toBeTruthy()
  expect(await screen.findByRole("heading", { name: "Sessions" })).toBeTruthy()
  expect(screen.queryByRole("button", { name: /Deactivate|Unlock|Revoke session/ })).toBeNull()
})

it("revokes a single confirmed session and refreshes the session directory", async () => {
  let revoked = false
  const send = vi.fn<Send>(async (path, request) => {
    if (path === subject + "/sessions/session-one" && request?.method === "DELETE") {
      revoked = true
      return new Response(null, { status: 204 })
    }
    if (path === subject) return Response.json({ account: user, roles: [], permissions: [], canManage: true })
    if (path.includes("/sessions?")) return page(["session-one", "session-two"].map(sessionId => ({
      id: sessionId, clientId: "workspace", expiresAtUtc: "2099-12-01T10:00:00Z",
      revokedAtUtc: revoked && sessionId === "session-one" ? "2026-12-01T10:00:00Z" : null,
    })))
    return page([user])
  })
  render(<Administration send={send} capabilities={{ ...permissions, accounts: true }} />)
  fireEvent.click(await screen.findByRole("button", { name: /Example user/ }))
  fireEvent.click((await screen.findAllByRole("button", { name: "Revoke session" }))[0])
  const dialog = screen.getByRole("dialog")
  expect(dialog.textContent).toContain("session-one")
  expect(dialog.textContent).toContain(user.email)
  fireEvent.click(within(dialog).getByRole("button", { name: "Confirm" }))
  expect(await screen.findByText("Selected session revoked.")).toBeTruthy()
  await waitFor(() => expect(screen.getAllByRole("button", { name: "Revoke session" })).toHaveLength(1))
  expect(send.mock.calls.filter(([, request]) => request?.method === "DELETE")).toHaveLength(1)
})

it("assigns and revokes an existing role, refreshing effective roles after each command", async () => {
  const role = "banking-reader"
  let assigned = false
  const send = vi.fn<Send>(async (path, request) => {
    if (path === subject + "/roles/" + role) {
      assigned = request?.method === "PUT"
      return new Response(null, { status: 204 })
    }
    if (path === adminPath + "/roles") return Response.json([{ name: role, permissions: [role] }])
    if (path === subject) return Response.json({ account: user, roles: assigned ? [role] : [], permissions: [], canManage: true })
    return page([user])
  })
  render(<Administration send={send} capabilities={{ ...permissions, roles: true }} initialView="roles" />)
  fireEvent.click(await screen.findByRole("button", { name: /Example user/ }))
  for (const action of ["Assign", "Revoke"]) {
    fireEvent.click(await screen.findByRole("button", { name: action + " " + role }))
    const dialog = screen.getByRole("dialog")
    expect(dialog.textContent).toContain(action + " " + role)
    expect(dialog.textContent).toContain(user.email)
    fireEvent.click(within(dialog).getByRole("button", { name: "Confirm" }))
    expect((await screen.findByRole("status")).textContent).toContain("invalidate")
  }
  expect(await screen.findByRole("button", { name: "Assign " + role })).toBeTruthy()
  expect(send.mock.calls.filter(([path]) => path === subject + "/roles/" + role).map(([, request]) => request?.method)).toEqual(["PUT", "DELETE"])
})

it("assigns approved write and revokes read independently for the same exact resource", async () => {
  const read = { resource: "Customers", resourceId, write: false }
  const write = { ...read, write: true }
  let grants = [read]
  const send = vi.fn<Send>(async (path, request) => {
    if (path === subject) return Response.json({ account: user, roles: [], permissions: [], canManage: true })
    if (path === subject + "/grants") return Response.json(grants)
    if (path.includes("/resource-catalog?")) return page([read, write])
    if (path.includes("/grant-history?")) return page([])
    if (request?.method === "PUT") grants = [...grants, write]
    if (request?.method === "DELETE") grants = grants.filter(grant => grant.write)
    return request?.method ? new Response(null, { status: 204 }) : page([user])
  })
  render(<Administration send={send} capabilities={{ ...permissions, resources: true }} />)
  fireEvent.click(await screen.findByRole("button", { name: /Example user/ }))
  const writeButton = await screen.findByRole("button", { name: "Grant write" })
  await waitFor(() => expect((writeButton as HTMLButtonElement).disabled).toBe(false))
  expect((screen.getByRole("button", { name: "Grant read" }) as HTMLButtonElement).disabled).toBe(true)
  fireEvent.click(writeButton)
  const dialog = screen.getByRole("dialog")
  expect(dialog.textContent).toContain("Grant write access to Customers " + resourceId)
  expect(dialog.textContent).toContain(user.email)
  fireEvent.click(within(dialog).getByRole("button", { name: "Confirm" }))
  expect(await screen.findByRole("button", { name: "Revoke write" })).toBeTruthy()
  fireEvent.click(screen.getByRole("button", { name: "Revoke read" }))
  fireEvent.click(within(screen.getByRole("dialog")).getByRole("button", { name: "Confirm" }))
  await waitFor(() => expect(grants).toEqual([write]))
  expect(await screen.findByRole("button", { name: "Revoke write" })).toBeTruthy()
  expect(send.mock.calls.filter(([, request]) => request?.method).map(([path, request]) => [request?.method, path]))
    .toEqual([["PUT", subject + "/grants/Customers/" + resourceId + "/write"],
      ["DELETE", subject + "/grants/Customers/" + resourceId + "/read"]])
})

it("routes Transactions and Knowledge audit, resetting pagination and filters when appropriate", async () => {
  const profile = { id, displayName: "Compliance reader", roles: ["banking-reader", "compliance-officer"], permissions: ["banking-reader", "compliance-officer"] }
  expect(accessFor(profile).domains).toContain("transactions")
  expect(accessFor(profile).domains).toContain("knowledge")
  expect(accessFor({ ...profile, permissions: ["banking-reader"] }).domains).not.toContain("knowledge")
  const send = vi.fn<Send>(async path => {
    if (path.startsWith("/api/knowledge/audit?")) return new Response(null, { status: 404 })
    return page([], path.includes("offset=25") ? null : 25)
  })
  render(<AuditLog send={send} domains={["transactions", "knowledge"]} />)
  fireEvent.click(await screen.findByRole("button", { name: "Next" }))
  await waitFor(() => expect(send).toHaveBeenLastCalledWith("/operations/audit/transactions?offset=25", expect.anything()))
  fireEvent.change(screen.getByLabelText("Actor ID"), { target: { value: "actor-1" } })
  fireEvent.click(screen.getByRole("button", { name: "Apply filters" }))
  await waitFor(() => expect(send).toHaveBeenLastCalledWith("/operations/audit/transactions?actor=actor-1&offset=0", expect.anything()))
  fireEvent.click(await screen.findByRole("button", { name: "Next" }))
  await waitFor(() => expect(send).toHaveBeenLastCalledWith("/operations/audit/transactions?actor=actor-1&offset=25", expect.anything()))
  fireEvent.change(screen.getByLabelText("Audit source"), { target: { value: "knowledge" } })
  expect(await screen.findByText(/Knowledge Base lifecycle is unavailable/)).toBeTruthy()
  expect(send).toHaveBeenLastCalledWith("/api/knowledge/audit?offset=0", expect.anything())
})

it("shows a denied source and prevents invalid audit filters from reaching the Gateway", async () => {
  const send = vi.fn<Send>(async () => new Response(null, { status: 403 }))
  render(<AuditLog send={send} domains={["identity"]} />)
  expect(await screen.findByText(/permissions do not allow access/)).toBeTruthy()
  fireEvent.change(screen.getByLabelText("Actor ID"), { target: { value: "not-a-uuid" } })
  fireEvent.click(screen.getByRole("button", { name: "Apply filters" }))
  expect(await screen.findByText(/Enter a valid UUID/)).toBeTruthy()
  expect(send).toHaveBeenCalledTimes(1)
})

it.each([403, 404])("keeps denied user details read-only (%s)", async status => {
  const send = vi.fn<Send>(async path => path === subject ? new Response(null, { status }) : page([user]))
  render(<Administration send={send} capabilities={{ ...permissions, accounts: true }} />)
  fireEvent.click(await screen.findByRole("button", { name: /Example user/ }))
  expect((await screen.findByRole("alert")).textContent).toContain(status === 403 ? "Access denied" : "record is unavailable")
  expect(screen.queryByRole("button", { name: "Deactivate" })).toBeNull()
  expect(send.mock.calls.every(([, options]) => !options?.method)).toBe(true)
})

it("shows missing resource catalog capability without creating grant choices", async () => {
  const send = vi.fn<Send>(async path => {
    if (path === subject) return Response.json({ account: user, roles: [], permissions: [], canManage: true })
    if (path === subject + "/grants") return Response.json([])
    if (path.includes("/resource-catalog?")) return new Response(null, { status: 501 })
    return page(path.includes("/grant-history?") ? [] : [user])
  })
  render(<Administration send={send} capabilities={{ ...permissions, resources: true }} />)
  fireEvent.click(await screen.findByRole("button", { name: /Example user/ }))
  expect(await screen.findByText(/resource catalog is unavailable/)).toBeTruthy()
  expect(screen.queryByRole("button", { name: /Grant read|Grant write/ })).toBeNull()
})

it("copies the correlation ID and opens an authorized related resource from audit details", async () => {
  const writeText = vi.fn(async () => {})
  const openResource = vi.fn()
  vi.stubGlobal("navigator", { clipboard: { writeText } })
  const send = vi.fn<Send>(async () => page([{ id, actorId: id, entityId: resourceId,
    action: "ingest", occurredAtUtc: "2026-12-01T10:00:00Z", outcome: "succeeded", correlationId: "trace-reference",
  }]))
  render(<AuditLog send={send} domains={["transactions"]} canOpen={view => view === "transaction"} openResource={openResource} />)
  const launcher = await screen.findByRole("button", { name: "View details" })
  launcher.focus()
  fireEvent.click(launcher)
  const drawer = screen.getByRole("dialog", { name: "Audit details" })
  fireEvent.click(within(drawer).getByRole("button", { name: "Copy correlation ID" }))
  expect(await within(drawer).findByText("Correlation ID copied.")).toBeTruthy()
  expect(writeText).toHaveBeenCalledWith("trace-reference")
  fireEvent.click(within(drawer).getByRole("button", { name: "Open related resource" }))
  expect(openResource).toHaveBeenCalledWith("transaction", resourceId)
  fireEvent.click(within(drawer).getByRole("button", { name: "Close" }))
  expect(document.activeElement).toBe(launcher)
})
