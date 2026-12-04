// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, within } from "@testing-library/react"
import { afterEach, beforeEach, expect, it, vi } from "vitest"
import { App } from "../app/App"
import { parseRoute, routeHref } from "../app/routes"
import { BrowserSession, type Profile } from "../features/session/auth"

const reader: Profile = { id: "reader", displayName: "Analyst", roles: ["banking-reader", "fraud-reviewer"], permissions: ["banking-reader"] }
let endSession: () => void

beforeEach(() => {
  vi.stubGlobal("matchMedia", vi.fn((query: string) => ({
    matches: false, media: query, addEventListener: vi.fn(), removeEventListener: vi.fn(),
  }) as unknown as MediaQueryList))
})

afterEach(() => {
  cleanup()
  vi.restoreAllMocks()
  vi.unstubAllGlobals()
  localStorage.clear()
  history.replaceState(null, "", "/app")
})

function mount(view: string, profile: Profile | null = reader, fetchResponse?: () => Promise<Response>) {
  history.replaceState(null, "", routeHref(view))
  vi.spyOn(BrowserSession.prototype, "initialize").mockImplementation(function (this: BrowserSession) {
    endSession = () => this.clear()
    Object.defineProperty(this, "send", { value: vi.fn((path: string) => path.startsWith("/operations/dashboard/")
      ? Promise.resolve(Response.json({ readAtUtc: "2026-01-02T00:00:00Z", window: {}, snapshot: {}, period: {} }))
      : path.startsWith("/customers") || path.startsWith("/reference-data/") ? Promise.resolve(new Response(null, { status: 503 }))
      : fetchResponse ? fetchResponse() : Promise.resolve(Response.json({
      accounts: false, roles: false, audit: false, resources: false,
    }))) })
    return Promise.resolve(profile)
  })
  render(<App />)
}

it("preserves the default and safe case links", () => {
  const id = "11b70592-35b8-4efb-9eb3-01da60a9312a"
  expect(routeHref("assistant")).toBe("/app")
  expect(parseRoute("?view=investigations&case=" + id)).toMatchObject({ view: "investigations", caseId: id })
  expect(parseRoute("?view=investigations&case=invalid").caseId).toBe("")
})

it("requests sign-in before entering a protected deep link", async () => {
  mount("investigations", null)
  expect(await screen.findByRole("button", { name: "Sign in" })).toBeTruthy()
  expect(location.search).toBe("?view=investigations")
  fireEvent.click(screen.getByRole("link", { name: "Forgot password?" }))
  fireEvent.click(screen.getByRole("link", { name: "Return to sign in" }))
  expect(location.search).toBe("?view=investigations")
})

it("matches navigation to effective permissions and blocks disabled administration on direct entry", async () => {
  mount("administration")
  expect((await screen.findByRole("alert")).textContent).toContain("Access denied")
  const navigation = within(screen.getByRole("navigation", { name: "Workspaces" }))
  expect(navigation.getByRole("link", { name: "Customers" })).toBeTruthy()
  expect(navigation.queryByRole("link", { name: "Investigation Workflows" })).toBeNull()
  expect(navigation.queryByRole("link", { name: "Users" })).toBeNull()
  fireEvent.click(navigation.getByRole("link", { name: "Customers" }))
  expect(screen.getByRole("heading", { name: "Customers" })).toBeTruthy()
  act(() => {
    history.replaceState(null, "", "/app?view=investigations")
    dispatchEvent(new PopStateEvent("popstate"))
  })
  expect(screen.getByRole("alert").textContent).toContain("Access denied")
})

it("shows only the available administration duty", async () => {
  mount("dashboard", reader, () => Promise.resolve(Response.json({ accounts: false, roles: false, audit: false, resources: true })))
  const navigation = within(await screen.findByRole("navigation", { name: "Workspaces" }))
  expect(await navigation.findByRole("link", { name: "Resource Access" })).toBeTruthy()
  expect(navigation.queryByRole("link", { name: "Roles and Permissions" })).toBeNull()
})

it("removes the protected workspace when the session expires", async () => {
  mount("dashboard")
  await screen.findByRole("heading", { name: "Operations Dashboard" })
  act(() => endSession())
  expect(screen.getByRole("status").textContent).toContain("Your session has ended")
  expect(screen.queryByRole("navigation", { name: "Workspaces" })).toBeNull()
})

it("surfaces a capability probe failure and allows a retry", async () => {
  const fetchResponse = vi.fn<() => Promise<Response>>()
  fetchResponse.mockResolvedValueOnce(new Response(null, { status: 503, headers: { "X-Correlation-ID": "reference-1" } }))
  fetchResponse.mockResolvedValueOnce(Response.json({ accounts: false, roles: false, audit: false, resources: false }))
  mount("administration", reader, fetchResponse)
  expect(screen.getByRole("status")).toBeTruthy()
  expect((await screen.findByRole("alert")).textContent).toContain("Reference reference-1")
  fireEvent.click(screen.getByRole("button", { name: "Retry" }))
  await screen.findByText(/Access denied/)
  expect(fetchResponse).toHaveBeenCalledTimes(2)
})

it("starts collapsed at compact widths and supports keyboard dismissal", async () => {
  vi.mocked(window.matchMedia).mockImplementation(query => ({
    matches: query === "(max-width: 1023px)", media: query, addEventListener: vi.fn(), removeEventListener: vi.fn(),
  }) as unknown as MediaQueryList)
  mount("dashboard")
  const toggle = await screen.findByRole("button", { name: "Navigation" })
  expect(toggle.getAttribute("aria-expanded")).toBe("false")
  expect(screen.queryByRole("navigation", { name: "Workspaces" })).toBeNull()
  fireEvent.click(toggle)
  const navigation = screen.getByRole("navigation", { name: "Workspaces" })
  fireEvent.keyDown(navigation, { key: "Escape" })
  expect(toggle.getAttribute("aria-expanded")).toBe("false")
  expect(document.activeElement).toBe(toggle)
})

it("focuses the committed destination heading on navigation and history changes", async () => {
  mount("dashboard")
  await screen.findByRole("heading", { name: "Operations Dashboard", level: 1 })
  const focusedHeadings: string[] = []
  const recordFocus = (event: FocusEvent) => {
    if (event.target instanceof HTMLHeadingElement) focusedHeadings.push(event.target.textContent ?? "")
  }
  document.addEventListener("focusin", recordFocus)
  try {
    fireEvent.click(screen.getByRole("link", { name: "Customers" }))
    expect(document.activeElement).toBe(screen.getByRole("heading", { name: "Customers", level: 1 }))
    screen.getByRole("button", { name: "Navigation" }).focus()
    act(() => {
      history.replaceState(null, "", routeHref("dashboard"))
      dispatchEvent(new PopStateEvent("popstate"))
    })
    expect(focusedHeadings).toEqual(["Customers", "Operations Dashboard"])
  } finally {
    document.removeEventListener("focusin", recordFocus)
  }
})

it("activates tabs with the keyboard and keeps focus on the active tab", async () => {
  mount("profile")
  const profileTab = await screen.findByRole("tab", { name: "Profile" })
  profileTab.focus()
  fireEvent.keyDown(profileTab, { key: "ArrowRight" })
  const security = screen.getByRole("tab", { name: "Security" })
  expect(security.getAttribute("aria-selected")).toBe("true")
  expect(document.activeElement).toBe(security)
  expect(screen.getByRole("tabpanel", { name: "Security" })).toBeTruthy()
})
