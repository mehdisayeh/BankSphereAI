// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react"
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest"
import { Dashboard } from "../features/dashboard/Dashboard"
import { AccountDetails, AccountDirectory, lifecycleActions } from "../features/accounts/Accounts"
import type { Account } from "../features/accounts/contracts"
import { CustomerDetails, CustomerDirectory } from "../features/customers/Customers"
import { TransactionDetails, TransactionDirectory } from "../features/transactions/Transactions"
import type { Profile } from "../features/session/auth"
import type { Send } from "../shared/api/api"

const id = "11b70592-35b8-4efb-9eb3-01da60a9312a"
const date = "2026-01-03T00:00:00Z"
const reader: Profile = { id, displayName: "Reader", roles: ["banking-reader"], permissions: ["banking-reader"] }
const operator: Profile = { ...reader, roles: [...reader.roles, "banking-operator"], permissions: [...reader.permissions, "banking-operator"] }
const account = {
  id, accountNumber: "ACC-101", type: "Current", status: "Active", productCode: "CURRENT", productName: "Current", currency: "EUR",
  branchId: "BR-1", purpose: "Operations", dailyTransactionLimit: 20, monthlyTransactionLimit: 100,
  openedAtUtc: date, version: 3, owners: [], restrictions: [],
}
const transaction = {
  id, accountId: id, customerId: id, externalReference: "REF-111", type: "Transfer", direction: "Credit", status: "Booked",
  amount: 12, currency: "EUR", transactionDateUtc: date, source: "fixture", isSynthetic: true, simulatorBatchId: "batch", simulationScenarioId: "scenario",
}
const customer = {
  id, customerNumber: "CUS-101", displayName: "Example Customer", type: "Individual", segment: "Retail", status: "Active", kycStatus: "Verified",
}
const customerRef = { customerTypes: ["Individual"], customerSegments: ["Retail"], customerStatuses: ["Active"], kycStatuses: ["Verified"], countries: ["FR"], employmentStatuses: ["Employed"] }
const accountsRef = {
  accountTypes: ["Current"], accountStatuses: ["Active"], currencies: [{ code: "EUR", fractionDigits: 2 }],
  products: { source: "unavailable", values: [] }, branches: { source: "unavailable", values: [] },
}
const transactionRef = { transactionTypes: ["Transfer"], directions: ["Credit"], statuses: ["Booked"] }
const page = (item: unknown) => Response.json({ items: [item], pageNumber: 1, pageSize: 25, totalCount: 30 })
const fail = (status: number, code: string) => Response.json({ code }, { status, headers: { "Content-Type": "application/problem+json" } })
const route = (path: string) => new URL(path, "https://gateway.test")

beforeEach(() => {
  Object.defineProperties(HTMLDialogElement.prototype, {
    showModal: { configurable: true, value: function (this: HTMLDialogElement) { this.open = true } },
    close: { configurable: true, value: function (this: HTMLDialogElement) { this.open = false } },
  })
})
afterEach(() => {
  cleanup()
  Reflect.deleteProperty(HTMLDialogElement.prototype, "showModal")
  Reflect.deleteProperty(HTMLDialogElement.prototype, "close")
  vi.restoreAllMocks()
})

describe("dashboard", () => {
  it("loads the eight sections independently and renders currency-specific returned values", async () => {
    const profile = { ...reader, roles: ["banking-reader", "fraud-reviewer", "credit-officer", "compliance-officer"],
      permissions: ["banking-reader", "fraud-reviewer", "credit-officer", "compliance-officer"] }
    const send = vi.fn<Send>(async path => {
      const url = route(path)
      if (url.pathname.endsWith("/accounts")) return fail(503, "dependency.unavailable")
      return Response.json({
        readAtUtc: date, window: { fromUtc: "2026-01-01T00:00:00Z", toUtc: date, interval: "day" },
        snapshot: {}, period: url.pathname.endsWith("/transactions") ? { amountByCurrency: [
          { label: "EUR", value: 30, unit: "currency", currency: "EUR" },
          { label: "USD", value: 12, unit: "currency", currency: "USD" },
        ] } : {},
        coverage: url.pathname.endsWith("/monitoring") ? { status: "sourceUnavailable", latestObservedAtUtc: date } : null,
      })
    })
    render(<Dashboard send={send} profile={profile} navigate={vi.fn()} />)
    expect(await screen.findByText("Gross amounts by currency (EUR)")).toBeTruthy()
    expect(screen.getByText("Gross amounts by currency (USD)")).toBeTruthy()
    expect(screen.getByText(/Showing observed activity only/)).toBeTruthy()
    const accounts = within(screen.getByRole("region", { name: "Accounts" }))
    expect(accounts.getByRole("alert").textContent).toContain("temporarily unavailable")
    fireEvent.click(accounts.getByRole("button", { name: "Retry" }))
    await waitFor(() => expect(send).toHaveBeenCalledTimes(9))
    const periods = send.mock.calls.map(([path]) => route(path).search)
    expect(new Set(periods).size).toBe(1)
  })
})

describe("core directories", () => {
  it.each([
    { title: "Customers", search: "Customer number, name, exact email or phone", path: "/customers",
      ref: customerRef, item: customer, link: "CUS-101", view: "customer", Component: CustomerDirectory },
    { title: "Accounts", search: "Account number, ID, IBAN or BIC", path: "/accounts",
      ref: accountsRef, item: account, link: "ACC-101", view: "account", Component: AccountDirectory },
    { title: "Transactions", search: "Transaction ID or external reference", path: "/transactions",
      ref: transactionRef, item: transaction, link: "REF-111", view: "transaction", Component: TransactionDirectory },
  ])("searches, pages, and deep-links $title through Gateway", async ({ search, path, ref, item, link, view, Component }) => {
    const send = vi.fn<Send>(async request => request.startsWith("/reference-data/") ? Response.json(ref) : page(item))
    const navigate = vi.fn()
    render(<Component send={send} navigate={navigate} profile={reader} />)
    const row = await screen.findByRole("link", { name: link })
    expect(row.getAttribute("href")).toBe("/app?view=" + view + "&id=" + id)
    fireEvent.click(row)
    expect(navigate).toHaveBeenCalledWith(view, id, undefined)
    fireEvent.change(screen.getByLabelText(search), { target: { value: "  search + test  " } })
    fireEvent.click(screen.getByRole("button", { name: "Apply filters" }))
    await screen.findByRole("link", { name: link })
    fireEvent.click(screen.getByRole("button", { name: "Next" }))
    await waitFor(() => {
      const urls = send.mock.calls.map(([request]) => route(request)).filter(url => url.pathname === path)
      expect(urls.at(-2)?.searchParams.get("pageNumber")).toBe("1")
      expect(urls.at(-1)?.searchParams.get("pageNumber")).toBe("2")
      expect(urls.at(-1)?.searchParams.get("search")).toBe("search + test")
    })
  })

  it("disables account opening when required business catalogs are unavailable", async () => {
    const send: Send = async path => path.startsWith("/reference-data/") ? Response.json(accountsRef) : page(account)
    render(<AccountDirectory send={send} profile={operator} navigate={vi.fn()} />)
    expect(await screen.findByText("Product or branch catalog unavailable.")).toBeTruthy()
    expect((screen.getByRole("button", { name: "Open account" }) as HTMLButtonElement).disabled).toBe(true)
  })
})

describe("record access and lifecycle", () => {
  it("shows a generic missing record and makes no follow-up calls", async () => {
    const send = vi.fn<Send>(async () => fail(404, "customer.not_found"))
    render(<CustomerDetails send={send} id={id} tab="accounts" profile={reader} navigate={vi.fn()} />)
    expect((await screen.findByRole("alert")).textContent).toContain("This record is unavailable.")
    expect(send.mock.calls.map(([path]) => path)).toEqual(["/customers/" + id])
  })

  it("opens fixed-context Copilot and restricts monitoring to eligible users", async () => {
    render(<TransactionDetails send={async () => Response.json(transaction)} id={id} tab={null} profile={reader} navigate={vi.fn()} />)
    fireEvent.click(await screen.findByRole("button", { name: "Open contextual Copilot" }))
    const drawer = within(screen.getByRole("dialog", { name: "Contextual Copilot" }))
    expect(drawer.getByText(/limited to approved synthetic records/)).toBeTruthy()
    expect(screen.queryByRole("tab", { name: "Detection history" })).toBeNull()
  })

  it("withholds lifecycle actions from read-only roles", async () => {
    const send: Send = async path => path.endsWith("/balance") ? fail(404, "account.balance_unavailable") : Response.json(account)
    render(<AccountDetails send={send} id={id} tab={null} profile={reader} navigate={vi.fn()} />)
    expect(await screen.findByText("Balance unavailable.")).toBeTruthy()
    expect(screen.queryByRole("button", { name: "Suspend account" })).toBeNull()
  })

  it.each([403, 409, 503])("handles lifecycle HTTP %s without automatically resubmitting", async status => {
    const send = vi.fn<Send>(async (path, options) => {
      if (options?.method === "POST") {
        const headers = new Headers(options.headers)
        return headers.has("Idempotency-Reconcile") ? Response.json({ id, version: 4 })
          : fail(status, status === 409 ? "account.version" : "request.failed")
      }
      return path.endsWith("/balance") ? fail(404, "account.balance_unavailable") : Response.json(account)
    })
    render(<AccountDetails send={send} id={id} tab={null} profile={operator} navigate={vi.fn()} />)
    fireEvent.click(await screen.findByRole("button", { name: "Suspend account" }))
    const dialog = within(screen.getByRole("dialog", { name: "Suspend account" }))
    fireEvent.change(dialog.getByLabelText("Rationale"), { target: { value: "Reviewed state" } })
    fireEvent.click(dialog.getByRole("button", { name: "Confirm suspend account" }))
    const alert = await dialog.findByRole("alert")
    const posts = () => send.mock.calls.filter(([, options]) => options?.method === "POST")
    expect(posts()).toHaveLength(1)
    expect(posts()[0][0]).toBe("/accounts/" + id + "/suspension")
    expect(JSON.parse(String(posts()[0][1]?.body))).toEqual({ expectedVersion: 3, reason: "Reviewed state" })
    if (status === 403) expect(alert.textContent).toContain("Access denied")
    if (status === 409) expect(dialog.getByRole("button", { name: "Reload and review record" })).toBeTruthy()
    if (status === 503) {
      fireEvent.click(dialog.getByRole("button", { name: "Check original outcome" }))
      await screen.findByText(/completed/)
      const original = posts()[0][1], reconcile = posts()[1][1]
      expect(reconcile?.body).toBe(original?.body)
      expect(new Headers(reconcile?.headers).get("Idempotency-Key")).toBe(new Headers(original?.headers).get("Idempotency-Key"))
      expect(new Headers(reconcile?.headers).get("Idempotency-Reconcile")).toBe("true")
    }
  })
})

it("opens an account with the selected catalog values and preserves separate read authorization", async () => {
  const available = { ...accountsRef,
    products: { source: "configured", values: [{ code: "CURRENT", name: "Current product", type: "Current", currency: "EUR" }] },
    branches: { source: "configured", values: [{ code: "BR-1", name: "Branch one" }] },
  }
  const send = vi.fn<Send>(async (path, options) => {
    if (options?.method === "POST") return Response.json(account, { status: 201 })
    if (path.startsWith("/reference-data/")) return Response.json(available)
    return Response.json({ items: [], pageNumber: 1, pageSize: 25, totalCount: 0 })
  })
  const navigate = vi.fn()
  render(<AccountDirectory send={send} profile={operator} navigate={navigate} customerId={id} />)
  const open = screen.getByRole("button", { name: "Open account" })
  await waitFor(() => expect((open as HTMLButtonElement).disabled).toBe(false))
  fireEvent.click(open)
  const dialog = within(screen.getByRole("dialog", { name: "Open account" }))
  for (const [label, value] of [["Account product", "CURRENT"], ["Branch", "BR-1"], ["Purpose", "Account servicing"],
    ["Daily transaction limit", "20"], ["Monthly transaction limit", "100"]]) {
    fireEvent.change(dialog.getByLabelText(label), { target: { value } })
  }
  fireEvent.click(dialog.getByRole("button", { name: "Open account" }))
  expect(await screen.findByText(/Directory visibility depends on the account read grant/)).toBeTruthy()
  const post = send.mock.calls.find(([, options]) => options?.method === "POST")
  expect(post?.[0]).toBe("/accounts")
  expect(JSON.parse(String(post?.[1]?.body))).toMatchObject({
    customerId: id, type: "Current", currency: "EUR", productName: "Current product", branchId: "BR-1",
    dailyTransactionLimit: 20, monthlyTransactionLimit: 100,
  })
  expect(new Headers(post?.[1]?.headers).get("Idempotency-Key")).toBeTruthy()
  expect(navigate).not.toHaveBeenCalled()
})

it("applies role, account state, restriction and balance rules separately", () => {
  const item: Account = { ...account, primaryOwnerId: id, iban: null, bic: null, closedAtUtc: null, activatedAtUtc: date }
  const now = Date.parse(date)
  const compliance = { ...reader, roles: [...reader.roles, "compliance-officer"], permissions: [...reader.permissions, "compliance-officer"] }
  const ledger = { source: "AuthoritativeLedger", asOfUtc: date, bookedBalance: 0, availableBalance: 0, pendingAmount: 0, currency: "EUR", ledgerReference: "ledger" }
  const routes = (value: Account, profile: Profile, balance = ledger, at = now) => lifecycleActions(value, profile, balance, at).map(action => action.route)
  expect(routes(item, operator)).toEqual(["suspension", "closure"])
  expect(routes(item, operator, { ...ledger, source: "Simulator" })).toEqual(["suspension"])
  expect(routes(item, operator, ledger, now + 300001)).toEqual(["suspension"])
  expect(routes(item, compliance)).toEqual(["freeze", "restrictions"])
  expect(routes({ ...item, status: "Frozen" }, compliance)).toEqual(["unfreeze", "restrictions"])
  const restricted = { ...item, status: "Pending", restrictions: [{ id, effectiveAtUtc: date, expiresAtUtc: null, removedAtUtc: null, reason: "Review", type: "Review" }] }
  expect(routes(restricted, operator)).toEqual(["closure"])
  expect(routes({ ...item, status: "Closed" }, compliance)).toEqual([])
})

it("updates only documented customer contact fields with the read version", async () => {
  const detail = { ...customer, individual: { legalFirstName: "Example", legalLastName: "Customer" },
    contacts: [{ type: "email", value: "old@example.test", verified: true }], addresses: [], documents: [],
    taxResidencyCountries: ["FR"], additionalNationalities: [], financial: {}, version: 5 }
  const send = vi.fn<Send>(async () => Response.json(detail))
  render(<CustomerDetails send={send} id={id} tab="contact" profile={operator} navigate={vi.fn()} />)
  fireEvent.click(await screen.findByRole("button", { name: "Update contact" }))
  const dialog = within(screen.getByRole("dialog", { name: "Update customer contact" }))
  fireEvent.change(dialog.getByLabelText("Email"), { target: { value: "new@example.test" } })
  fireEvent.click(dialog.getByRole("button", { name: "Save contact" }))
  await screen.findByText("Customer contact updated.")
  const write = send.mock.calls.find(([, options]) => options?.method === "PUT")
  expect(write?.[0]).toBe("/customers/" + id + "/contact")
  expect(JSON.parse(String(write?.[1]?.body))).toEqual({ email: "new@example.test", phone: null, expectedVersion: 5 })
  expect(new Headers(write?.[1]?.headers).has("Idempotency-Key")).toBe(false)
})

it("requests transaction detection history independently with the transaction scope", async () => {
  const investigator = { ...reader, roles: [...reader.roles, "fraud-reviewer"], permissions: [...reader.permissions, "fraud-reviewer"] }
  const send = vi.fn<Send>(async path => path.startsWith("/monitoring/") ? page({
    id, rule: "Fixture rule", detectedAtUtc: date, riskScore: 0.9, processingStatus: "Detected", investigations: [],
  }) : Response.json(transaction))
  render(<TransactionDetails send={send} id={id} tab="monitoring" profile={investigator} navigate={vi.fn()} />)
  expect((await screen.findByRole("link", { name: "Fixture rule" })).getAttribute("href")).toBe("/app?view=monitoring-alert&id=" + id)
  expect(send.mock.calls.map(([path]) => path)).toEqual([
    "/transactions/" + id, "/monitoring/alerts?transactionId=" + id + "&pageNumber=1&pageSize=25",
  ])
})