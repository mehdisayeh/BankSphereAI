import { allows, type Profile } from "../features/session/auth"
import type { Capabilities } from "../features/administration/capabilities"
import { uuid } from "../shared/api/api"

export const appPath = "/app"

export const groups = [
  { title: "Overview", entries: [["dashboard", "Operations Dashboard"]] },
  { title: "Banking Operations", entries: [["customers", "Customers"], ["accounts", "Accounts"], ["transactions", "Transactions"]] },
  { title: "Risk and Investigations", entries: [["monitoring", "Transaction Monitoring"], ["fraud", "Fraud Investigations"], ["credit", "Credit Assessments"], ["compliance", "Compliance"]] },
  { title: "Artificial Intelligence", entries: [["assistant", "AI Banking Assistant"], ["investigations", "Investigation Workflows"], ["approvals", "Pending Approvals"], ["knowledge", "Knowledge Base"]] },
  { title: "Administration", entries: [["users", "Users"], ["roles", "Roles and Permissions"], ["resources", "Resource Access"], ["audit", "Audit Logs"]] },
] as const

export const publicViews = ["login", "register", "confirm-email", "forgot-password", "reset-password"] as const
export type PublicView = typeof publicViews[number]
export function isPublic(view: string): view is PublicView {
  return publicViews.some(candidate => candidate === view)
}

const detailParents: Record<string, string> = {
  "monitoring-alert": "monitoring", customer: "customers", account: "accounts", transaction: "transactions",
  "fraud-case": "fraud", "credit-application": "credit", "compliance-case": "compliance",
}

export function parseRoute(search: string) {
  const params = new URLSearchParams(search)
  const caseId = params.get("case") ?? ""
  const view = params.get("view") ?? "assistant"
  const tab = params.get("tab")
  const id = params.get("id") ?? ""
  const filter = params.get("filter")
  return { view, filter: filter && drilldownQuery(view, filter) ? filter : null, id: uuid.test(id) ? id : "", caseId: view === "investigations" && uuid.test(caseId) ? caseId : "", tab }
}

export function routeHref(view: string, caseId = "", tab?: string, filter?: string) {
  const params = new URLSearchParams()
  if (view !== "assistant") params.set("view", view)
  if (view === "investigations" && uuid.test(caseId)) params.set("case", caseId)
  if ((view === "knowledge" || view === "approvals") && uuid.test(caseId)) params.set("id", caseId)
  if (Object.hasOwn(detailParents, view) && uuid.test(caseId)) params.set("id", caseId)
  if (tab) params.set("tab", tab)
  if (filter && drilldownQuery(view, filter)) params.set("filter", filter)
  return appPath + (params.size ? "?" + params : "")
}

export function accessFor(profile: Profile, caps?: Capabilities) {
  const reader = allows(profile, "banking-reader")
  const investigator = reader && allows(profile, "fraud-reviewer")
  const operator = allows(profile, "banking-operator")
  const credit = allows(profile, "credit-officer")
  const compliance = allows(profile, "compliance-officer")
  const domains = reader ? ["customers", "accounts", "transactions", "fraud"] : []
  if (investigator) domains.push("ai-approvals")
  if (reader && credit) domains.push("credit")
  if (compliance) domains.push("compliance")
  if (reader && compliance) domains.push("knowledge")
  const allowed: Record<string, boolean> = {
    dashboard: true, profile: true, customers: reader, accounts: reader, transactions: reader,
    fraud: reader || operator, monitoring: investigator, credit: reader || credit || operator, compliance, assistant: reader, knowledge: reader,
    investigations: investigator, approvals: investigator, users: [caps?.accounts, caps?.roles, caps?.resources].includes(true),
    roles: caps?.roles === true, resources: caps?.resources === true, audit: domains.length > 0 || caps?.audit === true,
    administration: [caps?.accounts, caps?.roles, caps?.resources, caps?.audit].includes(true),
  }
  return { domains, investigator, compliance, permitted: (view: string) => Object.hasOwn(allowed, parentView(view)) && allowed[parentView(view)] && (view !== "credit-application" || reader || credit) && (view !== "fraud-case" || reader) }
}

export function parentView(view: string) {
  return Object.hasOwn(detailParents, view) ? detailParents[view] : view
}

const detailTitles: Record<string, string> = {
  customer: "Customer details", account: "Account details", transaction: "Transaction details",
  "monitoring-alert": "Detection details", "fraud-case": "Fraud investigation details",
  "credit-application": "Credit application status", "compliance-case": "Compliance case details",
  approvals: "Pending approvals",
}

export function routeInfo(view: string) {
  for (const group of groups) {
    const entry = group.entries.find(([key]) => key === parentView(view))
    if (entry) return { group: group.title, title: view === "dashboard" ? "Operations Overview" : Object.hasOwn(detailTitles, view) ? detailTitles[view] : entry[1] }
  }
  if (view === "administration") return { group: "Administration", title: "Administration" }
  if (view === "profile") return { group: "Session", title: "Your profile" }
  if (view === "forbidden") return { title: "Access denied" }
  return undefined
}

const drilldownFields: Record<string, readonly string[]> = {
  monitoring: ["search", "fromUtc", "toUtc"], fraud: ["status", "severity"],
  credit: ["status", "loanProductId"], compliance: ["status", "risk", "type"],
}

export function drilldownQuery(view: string, filter: string | null) {
  if (!filter || filter.length > 500 || !Object.hasOwn(drilldownFields, view)) return undefined
  const allowed = drilldownFields[view]
  const params = new URLSearchParams(filter)
  for (const [key, value] of params) {
    if (!allowed.includes(key) || !value || value.length > (key === "search" ? 100 : 250) || Array.from(value).some(character => character.charCodeAt(0) < 32)) return undefined
    if (key.endsWith("Utc") && !/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?Z$/.test(value)) return undefined
  }
  return params.size ? params : undefined
}
