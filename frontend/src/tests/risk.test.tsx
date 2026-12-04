// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react"
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest"
import { parseRoute, routeHref } from "../app/routes"
import { AlertDetails, Monitoring } from "../features/monitoring/Monitoring"
import { FraudDetails, fraudActions } from "../features/fraud/Fraud"
import { CreditApplication, creditActions } from "../features/credit/Credit"
import type { CreditDetails } from "../features/credit/contracts"
import { ComplianceDetails, complianceActions } from "../features/compliance/Compliance"
import { Dashboard } from "../features/dashboard/Dashboard"
import type { Profile } from "../features/session/auth"
import type { Send } from "../shared/api/api"
import { MutationMemory } from "../shared/banking/Mutation"

const id = "11b70592-35b8-4efb-9eb3-01da60a9312a"
const relatedId = "22b70592-35b8-4efb-9eb3-01da60a9312a"
const date = "2026-01-03T00:00:00Z"
const profile = (subject: string, ...roles: string[]): Profile => ({
  id: subject, displayName: "Fixture user", roles, permissions: roles,
})
const reader = profile("reader", "banking-reader")
const operator = profile("operator", "banking-reader", "banking-operator")
const reviewer = profile("reviewer", "banking-reader", "fraud-reviewer")
const assessor = profile("assessor", "banking-reader", "credit-officer")
const creditReviewer = profile("credit-reviewer", "banking-reader", "credit-officer")
const officer = profile("officer", "banking-reader", "compliance-officer")
const fraudRef = {
  statuses: ["Investigating", "AwaitingHumanReview", "Escalated", "Resolved", "Closed"], severities: ["High"],
  decisions: ["FraudConfirmed", "FalsePositive", "Inconclusive"], categories: { source: "configured", values: [{ code: "CAT", name: "Category" }] },
}
const fraud: Parameters<typeof fraudActions>[0] = {
  id, caseNumber: "FRD-1", customerId: relatedId, accountId: relatedId, transactionId: relatedId, status: "AwaitingHumanReview",
  severity: "High", priority: 3, riskScore: 65, riskLevel: "High", caseType: "Manual", createdAtUtc: date, reviewDueAtUtc: date,
  assignedInvestigatorId: "operator", assignedTeamId: "Team", isActive: true, category: "CAT", description: "Fixture",
  suspectedAmount: 120, exposure: 130, currency: "EUR", reportedBy: "operator", version: 3, resolutionCode: null,
  resolutionSummary: null, investigationClosedAtUtc: null,
  humanReviews: [{ id, reviewer: "reviewer", reason: "Check evidence", requestedAtUtc: date, decision: null, decidedAtUtc: null }],
  evidence: [{ id, type: "Document", source: "Operator", description: "Fixture document", reference: "vault:one", integrityHash: "a".repeat(64), collectedAtUtc: date }],
}
const money = { amount: 40, currency: { code: "EUR" } }
const credit: CreditDetails = {
  id, applicationNumber: "CR-1", customerId: relatedId, loanProductId: "PROD", loanPurpose: "Fixture", requestedAmount: money,
  requestedTermMonths: 12, status: "Assessing", submissionChannel: "Branch", createdAtUtc: date, updatedAtUtc: date, submittedAtUtc: date,
  reviewedAtUtc: null, assignedCreditOfficerId: "assessor", version: 7,
  financial: { employmentType: "Employed", declaredMonthlyIncome: money, declaredMonthlyExpenses: money, existingMonthlyDebtPayments: money, housingExpenses: money },
  incomeSources: [], existingDebts: [], obligations: [], collateral: [], documents: [{ id, type: "Income evidence", protectedReference: "vault:income", addedAtUtc: date, actor: null }],
  assessments: [], recommendations: [], reviewRequests: [], decisionHistory: [], statusHistory: [],
}
const complianceRef = {
  caseTypes: ["PeriodicKyc"], statuses: ["Open", "UnderReview", "Approved"], riskClassifications: ["High"], jurisdictions: ["FR"], screeningTypes: ["Sanctions"],
}
const compliance: Parameters<typeof complianceActions>[0] = {
  id, caseNumber: "CMP-1", customerId: relatedId, type: "PeriodicKyc", status: "UnderReview", risk: "High", jurisdiction: "FR",
  openedAtUtc: date, dueAtUtc: date, complianceOfficerId: "officer", reason: "Fixture", screeningSource: "Manual",
  decision: null, rationale: null, version: 4, reviewedAtUtc: null, closedAtUtc: null, updatedAtUtc: date, screenings: [],
  kycReviews: [{ id, reviewedAtUtc: date, nextReviewAtUtc: date, officer: "officer", findings: "Fixture", evidenceReference: "vault:kyc" }],
  dueDiligence: [], documents: [{ id, type: "Document", protectedReference: "vault:doc", addedAtUtc: date, actor: "officer" }],
  riskFactors: [{ id, classification: "High", code: "R", rationale: "Fixture rationale", assessor: "officer", atUtc: date }],
  reviewHistory: [],
}
const alert = { id, transactionId: relatedId, accountId: relatedId, customerId: relatedId, detectedAtUtc: date, rule: "Velocity",
  riskScore: 70, processingStatus: "InvestigationCreated", investigations: [{ caseId: relatedId, createdAtUtc: date, severity: "High", riskLevel: "High" }] }
const error = (status: number, code: string) => Response.json({ code }, { status, headers: { "Content-Type": "application/problem+json" } })
const route = (path: string) => new URL(path, "https://gateway.test")
const page = (item: unknown) => Response.json({ items: [item], pageNumber: 1, pageSize: 25, totalCount: 30 })
const post = (mock: ReturnType<typeof vi.fn<Send>>) => mock.mock.calls.filter(([, options]) => options?.method === "POST")
const buttons = (actions: { route: string }[]) => actions.map(action => action.route)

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
})

describe("monitoring", () => {
  it("requests search, independent risk and UTC filters, sort and page through Gateway", async () => {
    const send = vi.fn<Send>(async () => page(alert))
    render(<Monitoring send={send} navigate={vi.fn()} />)
    const inputs = [
      ["Alert ID, transaction ID or rule prefix", "Vel"], ["Transaction ID", relatedId],
      ["Minimum risk score", "50"], ["Detection from (UTC, inclusive)", "2026-01-01T10:12"], ["Sort by", "riskScore"],
    ]
    await screen.findByRole("link", { name: "Velocity" })
    for (const [label, value] of inputs) fireEvent.change(screen.getByLabelText(label), { target: { value } })
    fireEvent.click(screen.getByRole("button", { name: "Apply filters" }))
    await screen.findByRole("link", { name: "Velocity" })
    fireEvent.click(screen.getByRole("button", { name: "Next" }))
    await waitFor(() => {
      const query = route(send.mock.calls.at(-1)![0]).searchParams
      expect(Object.fromEntries(query)).toMatchObject({
        search: "Vel", transactionId: relatedId, minRiskScore: "50", fromUtc: "2026-01-01T10:12:00.000Z",
        sort: "riskScore", pageNumber: "2",
      })
    })
  })

  it("links only returned cases and checks related banking entities on navigation", async () => {
    const send = vi.fn<Send>(async () => Response.json(alert))
    const navigate = vi.fn()
    render(<AlertDetails send={send} navigate={navigate} id={id} />)
    fireEvent.click(await screen.findByRole("link", { name: relatedId }))
    expect(navigate).toHaveBeenLastCalledWith("fraud-case", relatedId, undefined)
    fireEvent.click(screen.getByRole("link", { name: "Open transaction detection history" }))
    expect(navigate).toHaveBeenLastCalledWith("transaction", relatedId, "monitoring")
    expect(send.mock.calls.map(([path]) => path)).toEqual(["/monitoring/alerts/" + id])
  })

  it("retains a bounded dashboard filter in the drill-down link", async () => {
    const send: Send = async path => Response.json({
      readAtUtc: date, window: { fromUtc: date, toUtc: "2026-01-04T00:00:00Z" }, snapshot: path.includes("/fraud?") ? {
        severity: [{ label: "High", value: 2, unit: "count" }],
      } : {}, period: {},
    })
    render(<Dashboard send={send} profile={reviewer} navigate={vi.fn()} />)
    await screen.findByText("severity (count)")
    const link = screen.getByText("High", { selector: "a" }) as HTMLAnchorElement
    expect(link.getAttribute("href")).toBe(routeHref("fraud", "", undefined, "severity=High"))
    expect(parseRoute(new URL(link.href).search).filter).toBe("severity=High")
    expect(parseRoute("?view=fraud&filter=customerId%3D" + id).filter).toBeNull()
  })
})

describe("fraud", () => {
  it("gates lifecycle and decisions by aggregate state, role and independent reviewer", () => {
    expect(buttons(fraudActions(fraud, operator, fraudRef))).toEqual(["/assignments", "/evidence", "/notes"])
    expect(buttons(fraudActions(fraud, reviewer, fraudRef))).toEqual(["/decisions"])
    expect(fraudActions(fraud, profile("operator", "banking-reader", "fraud-reviewer"), fraudRef)).toEqual([])
    expect(fraudActions({ ...fraud, assignedInvestigatorId: reviewer.id }, reviewer, fraudRef)).toEqual([])
    expect(buttons(fraudActions({ ...fraud, status: "Resolved", isActive: false }, operator, fraudRef))).toEqual(["/closure", "/reopening"])
    expect(buttons(fraudActions({ ...fraud, status: "Investigating" }, operator, fraudRef))).not.toContain("/resolution")
  })

  it("records the selected human classification and attached evidence with the case version", async () => {
    const send = vi.fn<Send>(async (path, request) => request?.method === "POST" ? Response.json({ id, version: 4 })
      : Response.json(path.startsWith("/reference-data/") ? fraudRef : fraud))
    render(<FraudDetails send={send} profile={reviewer} navigate={vi.fn()} id={id} tab="reviews" />)
    fireEvent.click(await screen.findByRole("button", { name: "Record human fraud decision" }))
    const dialog = within(screen.getByRole("dialog"))
    fireEvent.change(dialog.getByLabelText("Decision classification"), { target: { value: "FalsePositive" } })
    fireEvent.change(dialog.getByLabelText("Rationale"), { target: { value: "Reviewed supplied evidence" } })
    fireEvent.change(dialog.getByLabelText("Attached evidence"), { target: { value: "vault:one" } })
    fireEvent.click(dialog.getByRole("button", { name: "Confirm record human fraud decision" }))
    await screen.findByText("Case change confirmed.")
    expect(post(send)[0][0]).toBe("/investigations/" + id + "/decisions")
    expect(JSON.parse(String(post(send)[0][1]?.body))).toEqual({
      classification: "FalsePositive", rationale: "Reviewed supplied evidence", evidenceReference: "vault:one", expectedVersion: 3,
    })
  })

  it("does not fetch linked records after a denied or hidden case", async () => {
    const send = vi.fn<Send>(async () => error(404, "request.invalid_or_missing"))
    render(<FraudDetails send={send} profile={reader} navigate={vi.fn()} id={id} tab="timeline" />)
    expect(await screen.findByText("This record is unavailable.")).toBeTruthy()
    expect(send.mock.calls.map(([path]) => path)).toEqual(["/investigations/" + id])
  })
})

describe("credit", () => {
  it("shows unavailable calculations and preserves the service's policy-unavailable outcome", async () => {
    const send = vi.fn<Send>(async (_, request) => request?.method === "POST" ? error(409, "credit.policy_unavailable") : Response.json(credit))
    render(<CreditApplication send={send} profile={assessor} navigate={vi.fn()} id={id} tab="assessments" />)
    expect(await screen.findByText(/No assessment has been recorded/)).toBeTruthy()
    fireEvent.click(screen.getByRole("button", { name: "Run policy assessment" }))
    const dialog = within(screen.getByRole("dialog"))
    for (const [label, value] of [["Risk factor code", "RISK"], ["Rationale", "Reviewed evidence"], ["Attached document", "vault:income"]])
      fireEvent.change(dialog.getByLabelText(label), { target: { value } })
    fireEvent.click(dialog.getByRole("button", { name: "Confirm run policy assessment" }))
    expect(await dialog.findByText(/financial calculation policy is unavailable/)).toBeTruthy()
    expect(post(send)).toHaveLength(1)
    expect(JSON.parse(String(post(send)[0][1]?.body))).toEqual({
      expectedVersion: 7, factors: [{ code: "RISK", rationale: "Reviewed evidence", evidenceReference: "vault:income" }],
    })
  })

  it("limits a credit decision to the named independent officer and current review", () => {
    const pending = { ...credit, status: "AwaitingHumanReview", reviewRequests: [{ id, reviewer: creditReviewer.id, reason: "Review", requestedAtUtc: date, completedAtUtc: null }] }
    expect(buttons(creditActions(pending, assessor))).not.toContain("/decisions")
    expect(buttons(creditActions(pending, reader))).toEqual([])
    expect(buttons(creditActions(pending, creditReviewer))).toEqual(["/decisions"])
    expect(buttons(creditActions({ ...pending, status: "Approved" }, creditReviewer))).toEqual([])
  })
})

describe("compliance", () => {
  it("requires review evidence and enhanced diligence before exposing high-risk approval", () => {
    expect(buttons(complianceActions({ ...compliance, status: "Open" }, officer, complianceRef))).toContain("/review-start")
    expect(buttons(complianceActions({ ...compliance, riskFactors: [] }, officer, complianceRef))).not.toContain("/decisions")
    expect(buttons(complianceActions(compliance, reader, complianceRef))).toEqual([])
    const decision = complianceActions(compliance, officer, complianceRef).find(action => action.route === "/decisions")
    expect(decision?.fields?.[0].options).toEqual([{ code: "false", name: "Reject" }])
    const enhanced = { ...compliance, dueDiligence: [{ id, enhanced: true, reason: "Review", sourceOfFundsAssessment: "Fixture", officer: "officer", evidenceReference: "vault:diligence", atUtc: date }] }
    expect(complianceActions(enhanced, officer, complianceRef).find(action => action.route === "/decisions")?.fields?.[0].options)
      .toContainEqual({ code: "true", name: "Approve" })
    expect(buttons(complianceActions({ ...enhanced, status: "Approved" }, officer))).toEqual(["/closure"])
  })

  it("retains the original manual screening payload and key across a closed dialog", async () => {
    const send = vi.fn<Send>(async (path, request) => {
      if (request?.method !== "POST") return Response.json(path.startsWith("/reference-data/") ? complianceRef : compliance)
      return new Headers(request.headers).has("Idempotency-Reconcile")
        ? Response.json({ id, version: 5 }) : error(503, "dependency.unavailable")
    })
    render(<MutationMemory.Provider value={new Map()}><ComplianceDetails send={send} profile={officer} navigate={vi.fn()} id={id} tab="screenings" /></MutationMemory.Provider>)
    fireEvent.click(await screen.findByRole("button", { name: "Record manual screening" }))
    const dialog = within(screen.getByRole("dialog"))
    for (const [label, value] of [["Screening type", "Sanctions"], ["Screening source", "Approved manual review"], ["Protected screening reference", "vault:screening"],
      ["Potential match", "false"], ["Disposition", "No match"]]) fireEvent.change(dialog.getByLabelText(label), { target: { value } })
    fireEvent.click(dialog.getByRole("button", { name: "Confirm record manual screening" }))
    await dialog.findByRole("button", { name: "Check original outcome" })
    fireEvent.click(dialog.getByRole("button", { name: "Close" }))
    fireEvent.click(screen.getByRole("button", { name: "Check screenings outcome" }))
    fireEvent.click(screen.getByRole("button", { name: "Check original outcome" }))
    await screen.findByText("Case change confirmed.")
    const [original, reconcile] = post(send)
    expect(original[0]).toBe("/compliance-cases/" + id + "/screenings")
    expect(JSON.parse(String(original[1]?.body))).toMatchObject({ match: false, expectedVersion: 4 })
    expect(reconcile[1]?.body).toBe(original[1]?.body)
    expect(new Headers(reconcile[1]?.headers).get("Idempotency-Reconcile")).toBe("true")
    expect(new Headers(reconcile[1]?.headers).get("Idempotency-Key")).toBe(new Headers(original[1]?.headers).get("Idempotency-Key"))
  })

  it("shows advisory-only credit and compliance Copilot evidence", async () => {
    render(<ComplianceDetails send={async path => Response.json(path.startsWith("/reference-data/") ? complianceRef : compliance)}
      profile={officer} navigate={vi.fn()} id={id} tab={null} />)
    fireEvent.click(await screen.findByRole("button", { name: "Open contextual Copilot" }))
    const dialog = within(screen.getByRole("dialog", { name: "Contextual Copilot" }))
    expect(dialog.getByText(/Operational evidence is unavailable/)).toBeTruthy()
  })
})

it("records the compliance decision with the read version and refreshes the case", async () => {
  const send = vi.fn<Send>(async (path, request) => request?.method === "POST" ? Response.json({ id, version: 5 })
    : Response.json(path.startsWith("/reference-data/") ? complianceRef : compliance))
  render(<ComplianceDetails send={send} id={id} profile={officer} navigate={vi.fn()} tab="review" />)
  fireEvent.click(await screen.findByRole("button", { name: "Record human compliance decision" }))
  const dialog = within(screen.getByRole("dialog"))
  expect(dialog.queryByRole("option", { name: "Approve" })).toBeNull()
  fireEvent.change(dialog.getByLabelText("Decision"), { target: { value: "false" } })
  fireEvent.change(dialog.getByLabelText("Rationale"), { target: { value: "The case did not meet policy requirements" } })
  fireEvent.click(dialog.getByRole("button", { name: "Confirm record human compliance decision" }))
  await screen.findByText("Case change confirmed.")
  expect(post(send)[0][0]).toBe("/compliance-cases/" + id + "/decisions")
  expect(JSON.parse(String(post(send)[0][1]?.body))).toEqual({
    approved: false, rationale: "The case did not meet policy requirements", expectedVersion: 4,
  })
  expect(send.mock.calls.filter(([path, request]) => path === "/compliance-cases/" + id && !request?.method)).toHaveLength(2)
})

it("reuses the case-scoped AI execution history", async () => {
  const send = vi.fn<Send>(async path => {
    if (path.startsWith("/api/investigations/")) return Response.json({ items: [], nextOffset: null })
    return Response.json(path.startsWith("/reference-data/") ? fraudRef : fraud)
  })
  render(<FraudDetails send={send} profile={reviewer} navigate={vi.fn()} id={id} tab="ai" />)
  expect(await screen.findByRole("heading", { name: "Case execution history" })).toBeTruthy()
  await waitFor(() => expect(send.mock.calls.some(([path]) => path.startsWith("/api/investigations/" + id + "/executions?"))).toBe(true))
  expect(post(send)).toHaveLength(0)
})