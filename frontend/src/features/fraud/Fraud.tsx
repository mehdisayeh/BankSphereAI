import { useState } from "react"
import { RouteLink, type Navigate } from "../../app/Shell"
import type { Send } from "../../shared/api/api"
import { Directory } from "../../shared/banking/Directory"
import { Choices, Facts, money, SortFields } from "../../shared/banking/Fields"
import { RecordCopilot, RecordTabs } from "../../shared/banking/RecordView"
import { IdFilter, invalidRange, RangeFields } from "../../shared/banking/RiskFilters"
import { EntryList, rationale, reason, RiskBadge, uuidField, WorkflowActions, WorkflowEditor, type WorkflowAction } from "../../shared/banking/Workflow"
import { useRead } from "../../shared/hooks/useRead"
import { DateLabel, label, RequestState } from "../../shared/shared"
import { Button, EmptyState, Input, Notification, SearchInput, StatusBadge } from "../../shared/ui/components"
import { catalogReady } from "../accounts/contracts"
import { Investigations } from "../investigations/Investigations"
import { allows, type Profile } from "../session/auth"

type Summary = {
  id: string; caseNumber: string; customerId: string; accountId: string; transactionId: string; status: string
  severity: string; priority: number; riskScore: number; riskLevel: string; caseType: string; detectionSource: string
  createdAtUtc: string; reviewDueAtUtc: string; assignedInvestigatorId: string | null; assignedTeamId: string | null; pendingReviewerId: string | null
}
type FraudCase = Omit<Summary, "detectionSource" | "pendingReviewerId"> & {
  isActive: boolean; category: string; description: string; suspectedAmount: number; exposure: number; currency: string
  reportedBy: string; version: number; resolutionCode: string | null; resolutionSummary: string | null; investigationClosedAtUtc: string | null
  humanReviews: { id: string; reviewer: string; reason: string; requestedAtUtc: string; decision: string | null; decidedAtUtc: string | null }[]
  evidence: { id: string; type: string; source: string; description: string; reference: string; integrityHash: string; collectedAtUtc: string }[]
}
type Reference = {
  statuses: string[]; severities: string[]; decisions: string[]
  categories: { source: string; values: { code: string; name: string }[] }
}
type Timeline = { id: string; kind: string; atUtc: string; detail: Record<string, unknown> }
const referencePath = "/reference-data/fraudinvestigation"
const statuses = ["Investigating", "AwaitingHumanReview", "Escalated", "Resolved", "Closed"]
const severities = ["Low", "Medium", "High", "Critical"]

export function FraudDirectory({ send, navigate, profile, transactionId, initial }: {
  send: Send; navigate: Navigate; profile: Profile; transactionId?: string; initial?: URLSearchParams
}) {
  const operator = allows(profile, "banking-operator")
  const [revision, setRevision] = useState(0)
  const [creating, setCreating] = useState(false)
  const [receipt, setReceipt] = useState("")
  const reference = useRead<Reference>(send, operator || allows(profile, "fraud-reviewer") ? referencePath : null, revision)
  const ready = reference.data && catalogReady(reference.data.categories) && reference.data.severities.length > 0
  return <>
    {operator && <div className="banking-toolbar">
      <Button variant="primary" disabled={!ready} onClick={() => setCreating(true)}>Open manual investigation</Button>
      {!ready && <span className="muted">{reference.error ?? (reference.data ? "Fraud category catalog unavailable." : "Loading fraud categories…")}</span>}
      {reference.error && <Button onClick={() => setRevision(value => value + 1)}>Retry categories</Button>}
    </div>}
    {receipt && <Notification>Investigation {receipt} opened. Directory visibility depends on the case read grant.</Notification>}
    {creating && ready && reference.data && <WorkflowEditor send={send} path="/investigations" close={() => setCreating(false)}
      complete={result => { setReceipt(result.id); setCreating(false); setRevision(value => value + 1) }}
      action={{ route: "", title: "Open manual investigation", hint: "Select a category and identify the authorized synthetic transaction.",
        fields: [
          { ...uuidField("transactionId", "Synthetic transaction ID"), initial: transactionId },
          { name: "caseType", label: "Case type" }, { name: "category", label: "Fraud category", options: reference.data.categories.values },
          { name: "severity", label: "Severity", options: reference.data.severities },
          { name: "priority", label: "Priority", kind: "number", min: 1, max: 5, step: "1" },
          { name: "detectionSource", label: "Detection source" }, { name: "detectedAtUtc", label: "Detected at (UTC)", kind: "utc" },
          { name: "riskScore", label: "Risk score", kind: "number", min: 0, max: 100, step: "any" },
          { name: "riskLevel", label: "Risk level" }, { name: "description", label: "Case description", maxLength: 2000 },
          { name: "suspectedFraudAmount", label: "Suspected fraud amount (transaction currency)", kind: "number", min: 0, step: "0.0001" },
          { name: "estimatedFinancialExposure", label: "Estimated exposure (transaction currency)", kind: "number", min: 0, step: "0.0001" },
          { name: "reviewDueAtUtc", label: "Review due (UTC)", kind: "utc" },
        ],
        validate: data => {
          if (transactionId && data.transactionId !== transactionId) return "Use the transaction that opened this form."
          if (Date.parse(String(data.detectedAtUtc) + "Z") > Date.now() || Date.parse(String(data.reviewDueAtUtc) + "Z") <= Date.now())
            return "Detection must have occurred and the review due date must be in the future."
        },
      }} />}
    {allows(profile, "banking-reader") && <Directory<Summary> send={send} path={transactionId ? "/transactions/" + transactionId + "/investigations" : "/investigations"}
      title="Fraud investigations" revision={revision} initial={initial}
      columns={["Case", "Status", "Severity", "Priority", "Risk score", "Investigator", "Created", "Review due"]}
      validate={query => invalidRange(query) ? "Creation start must precede or equal the end." : undefined}
      filters={query => <>
        <SearchInput label="Case number, case ID or transaction ID" name="search" maxLength={100} defaultValue={query.get("search") ?? ""} />
        {!transactionId && <IdFilter query={query} name="transactionId" label="Transaction ID" />}
        <IdFilter query={query} name="customerId" label="Customer ID" /><IdFilter query={query} name="accountId" label="Account ID" />
        <Choices label="Status" name="status" values={reference.data?.statuses ?? statuses} initial={query.get("status")} />
        <Choices label="Severity" name="severity" values={reference.data?.severities ?? severities} initial={query.get("severity")} />
        <Input label="Priority" name="priority" type="number" min={1} max={5} defaultValue={query.get("priority") ?? ""} />
        {[["assignedInvestigatorId", "Investigator ID"], ["reviewerId", "Pending reviewer ID"], ["caseType", "Case type"],
          ["detectionSource", "Detection source"], ["riskLevel", "Risk level"]].map(([name, title]) =>
          <Input key={name} label={title} name={name} maxLength={250} defaultValue={query.get(name) ?? ""} />)}
        <RangeFields query={query} label="Created" />
        <SortFields values={["date", "caseNumber", "status", "severity", "priority", "riskScore", "reviewDueAtUtc"]} query={query} descending />
      </>}
      row={item => <>
        <td><RouteLink view="fraud-case" id={item.id} navigate={navigate}>{item.caseNumber}</RouteLink></td>
        <td><StatusBadge>{label(item.status)}</StatusBadge></td><td><RiskBadge value={item.severity} /></td>
        <td>{item.priority}</td><td>{item.riskScore}</td><td>{item.assignedInvestigatorId ?? "Unassigned"}</td>
        <td><DateLabel value={item.createdAtUtc} /></td><td><DateLabel value={item.reviewDueAtUtc} /></td>
      </>} />}
  </>
}

export function fraudActions(item: FraudCase, profile: Profile, reference?: Reference): WorkflowAction[] {
  const actions: WorkflowAction[] = []
  const pending = item.humanReviews.find(review => !review.decidedAtUtc)
  const open = item.status === "Investigating" || item.status === "Escalated"
  if (allows(profile, "banking-operator")) {
    if (item.isActive) actions.push(
      { route: "/assignments", title: item.assignedInvestigatorId ? "Reassign investigator" : "Assign investigator", fields: [
        { name: "investigator", label: "Investigator subject ID", initial: item.assignedInvestigatorId ?? undefined },
        { name: "team", label: "Team", initial: item.assignedTeamId ?? undefined }, reason,
      ], validate: data => data.investigator === pending?.reviewer ? "The investigator and pending reviewer must be different." : undefined },
      { route: "/evidence", title: "Attach evidence", fields: [
        { name: "type", label: "Evidence type" }, { name: "source", label: "Evidence source" },
        { name: "description", label: "Description", maxLength: 2000 }, { name: "reference", label: "Immutable evidence reference" },
        { name: "sha256", label: "SHA-256 digest", pattern: "[0-9A-Fa-f]{64}", maxLength: 64 },
      ] },
      { route: "/notes", title: "Add note", fields: [
        { name: "content", label: "Note", maxLength: 2000 }, { name: "visibility", label: "Visibility classification" },
      ], hint: "Visibility is note metadata within the case grant." },
    )
    if (item.isActive && item.status === "Investigating") actions.push({ route: "/escalation", title: "Escalate investigation", fields: [reason] })
    if (item.isActive && open) {
      actions.push({ route: "/reviews", title: "Request human review", fields: [{ name: "reviewer", label: "Reviewer subject ID" }, reason],
        validate: data => data.reviewer === item.assignedInvestigatorId || data.reviewer === profile.id ? "Select an independent reviewer." : undefined })
      if (item.humanReviews.some(review => review.decidedAtUtc)) actions.push({ route: "/resolution", title: "Resolve investigation",
        fields: [{ name: "code", label: "Resolution code" }, { name: "summary", label: "Resolution summary", maxLength: 2000 }] })
    }
    if (item.status === "Resolved") actions.push({ route: "/closure", title: "Close investigation", fields: [reason] })
    if (item.status === "Resolved" || item.status === "Closed") actions.push({ route: "/reopening", title: "Reopen investigation", fields: [reason] })
  }
  if (item.status === "AwaitingHumanReview" && allows(profile, "fraud-reviewer") && pending?.reviewer === profile.id &&
      item.assignedInvestigatorId !== profile.id && item.evidence.length && reference?.decisions.length) {
    actions.push({ route: "/decisions", title: "Record human fraud decision", fields: [
      { name: "classification", label: "Decision classification", options: reference.decisions }, rationale,
      { name: "evidenceReference", label: "Attached evidence", options: [...new Set(item.evidence.map(entry => entry.reference))] },
    ] })
  }
  return actions
}

export function FraudDetails({ send, navigate, profile, id, tab }: {
  send: Send; navigate: Navigate; profile: Profile; id: string; tab: string | null
}) {
  const [revision, setRevision] = useState(0)
  const [notice, setNotice] = useState("")
  const [referenceRevision, setReferenceRevision] = useState(0)
  const path = "/investigations/" + id
  const result = useRead<FraudCase>(send, id ? path : null, revision)
  const investigator = allows(profile, "fraud-reviewer")
  const reference = useRead<Reference>(send, investigator && result.data?.status === "AwaitingHumanReview" ? referencePath : null, referenceRevision)
  const refresh = () => setRevision(value => value + 1)
  if (!id) return <EmptyState>This record is unavailable.</EmptyState>
  if (!result.data) return <RequestState error={result.error} retry={result.denied ? undefined : refresh} />
  const item = result.data
  const items = [
    { key: "overview", label: "Overview", content: <>
      <Facts values={[
        ["Case number", item.caseNumber], ["Status", <StatusBadge>{label(item.status)}</StatusBadge>],
        ["Severity", <RiskBadge value={item.severity} />], ["Risk level", item.riskLevel], ["Risk score", item.riskScore],
        ["Priority", item.priority], ["Type", item.caseType], ["Category", item.category], ["Description", item.description],
        ["Suspected amount", money(item.suspectedAmount, item.currency)], ["Exposure", money(item.exposure, item.currency)],
        ["Reported by", item.reportedBy], ["Created", <DateLabel value={item.createdAtUtc} />], ["Review due", <DateLabel value={item.reviewDueAtUtc} />],
        ["Investigator", item.assignedInvestigatorId ?? "Unassigned"], ["Team", item.assignedTeamId ?? "Unassigned"],
        ["Resolution code", item.resolutionCode], ["Resolution summary", item.resolutionSummary],
        ["Closed", item.investigationClosedAtUtc ? <DateLabel value={item.investigationClosedAtUtc} /> : null],
        ["Transaction", <RouteLink view="transaction" id={item.transactionId} navigate={navigate}>Open transaction</RouteLink>],
        ["Customer", <RouteLink view="customer" id={item.customerId} navigate={navigate}>Open customer</RouteLink>],
        ["Account", <RouteLink view="account" id={item.accountId} navigate={navigate}>Open account</RouteLink>],
      ]} />
      <RecordCopilot send={send} context={{ entityType: "FraudInvestigation", entityId: id }} />
    </> },
    { key: "evidence", label: "Evidence", content: <EntryList items={item.evidence} empty="No evidence attached." values={entry => [
      ["Type", entry.type], ["Source", entry.source], ["Description", entry.description], ["Reference", entry.reference],
      ["SHA-256", entry.integrityHash], ["Collected", <DateLabel value={entry.collectedAtUtc} />],
    ]} /> },
    { key: "reviews", label: "Human review", content: <>
      <EntryList items={item.humanReviews} empty="No human reviews requested." values={entry => [
        ["Reviewer", entry.reviewer], ["Request reason", entry.reason], ["Requested", <DateLabel value={entry.requestedAtUtc} />],
        ["Decision", entry.decision ? label(entry.decision) : "Pending"], ["Decided", entry.decidedAtUtc ? <DateLabel value={entry.decidedAtUtc} /> : null],
      ]} />
      <Button onClick={() => navigate("fraud-case", id, "timeline")}>View decision rationale in timeline</Button>
    </> },
    { key: "timeline", label: "Timeline, notes and indicators", content: <Directory<Timeline> send={send} path={path + "/timeline"}
      title="Investigation timeline" revision={revision} columns={["Event", "Recorded", "Details"]}
      row={entry => <><td>{label(entry.kind)}</td><td><DateLabel value={entry.atUtc} /></td>
        <td><Facts values={Object.entries(entry.detail).filter(([key, value]) => key !== "id" && value != null)
          .map(([key, value]) => [label(key), String(value)])} /></td></>} /> },
  ]
  if (investigator && allows(profile, "banking-reader")) items.push({ key: "ai", label: "AI execution history and reports",
    content: <Investigations send={send} caseScope={id} allowStart openCase={caseId => navigate("investigations", caseId)} /> })
  return <>
    {notice && <Notification>{notice}</Notification>}
    {reference.error && <RequestState error={reference.error} retry={() => setReferenceRevision(value => value + 1)} />}
    <WorkflowActions send={send} path={path} record={{ number: item.caseNumber, version: item.version }}
      actions={fraudActions(item, profile, reference.data)} refresh={refresh} notify={setNotice} />
    <RecordTabs tab={tab} select={key => navigate("fraud-case", id, key)} items={items} />
  </>
}
