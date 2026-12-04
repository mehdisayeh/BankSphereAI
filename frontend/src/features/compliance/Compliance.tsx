import { useState } from "react"
import { RouteLink, type Navigate } from "../../app/Shell"
import type { Send } from "../../shared/api/api"
import { Directory } from "../../shared/banking/Directory"
import { Choices, Facts, SortFields } from "../../shared/banking/Fields"
import { RecordCopilot, RecordTabs } from "../../shared/banking/RecordView"
import { IdFilter, invalidRange, RangeFields } from "../../shared/banking/RiskFilters"
import { EntryList, rationale, reason, RiskBadge, uuidField, WorkflowActions, WorkflowEditor, type WorkflowAction } from "../../shared/banking/Workflow"
import { useRead } from "../../shared/hooks/useRead"
import { DateLabel, label, RequestState } from "../../shared/shared"
import { Button, EmptyState, Input, Notification, SearchInput, StatusBadge } from "../../shared/ui/components"
import { allows, type Profile } from "../session/auth"

type Summary = {
  id: string; caseNumber: string; customerId: string; type: string; status: string; risk: string; jurisdiction: string
  openedAtUtc: string; dueAtUtc: string; complianceOfficerId: string | null
}
type ComplianceCase = Summary & {
  reason: string; screeningSource: string; decision: string | null; rationale: string | null; version: number
  reviewedAtUtc: string | null; closedAtUtc: string | null; updatedAtUtc: string
  screenings: { id: string; type: string; screeningSource: string; protectedReference: string; potentialMatch: boolean; disposition: string; officer: string; atUtc: string }[]
  kycReviews: { id: string; reviewedAtUtc: string; nextReviewAtUtc: string; officer: string; findings: string; evidenceReference: string }[]
  dueDiligence: { id: string; enhanced: boolean; reason: string; sourceOfFundsAssessment: string; officer: string; evidenceReference: string; atUtc: string }[]
  documents: { id: string; type: string; protectedReference: string; addedAtUtc: string; actor: string | null }[]
  riskFactors: { id: string; classification: string; code: string; rationale: string; assessor: string; atUtc: string }[]
  reviewHistory: { id: string; previousStatus: string; newStatus: string; actor: string; reason: string; atUtc: string }[]
}
type Reference = { caseTypes: string[]; statuses: string[]; riskClassifications: string[]; jurisdictions: string[]; screeningTypes: string[] }
const referencePath = "/reference-data/compliance"

export function ComplianceDirectory({ send, navigate, profile, customerId, initial }: {
  send: Send; navigate: Navigate; profile: Profile; customerId?: string; initial?: URLSearchParams
}) {
  const permitted = allows(profile, "compliance-officer")
  const [revision, refresh] = useState(0)
  const [referenceRevision, retry] = useState(0)
  const [creating, setCreating] = useState(false)
  const [receipt, setReceipt] = useState("")
  const reference = useRead<Reference>(send, permitted ? referencePath : null, referenceRevision)
  const ready = reference.data && reference.data.caseTypes.length > 0 && reference.data.jurisdictions.length > 0
  if (!permitted) return null
  return <>
    <div className="banking-toolbar">
      <Button variant="primary" disabled={!ready} onClick={() => setCreating(true)}>Open compliance case</Button>
      {!ready && <span className="muted">{reference.error ?? (reference.data ? "Required compliance reference data is unavailable." : "Loading compliance reference data…")}</span>}
      {reference.error && <Button onClick={() => retry(value => value + 1)}>Retry reference data</Button>}
    </div>
    {receipt && <Notification>Compliance case {receipt} opened. Directory visibility depends on the case read grant.</Notification>}
    {creating && ready && reference.data && <WorkflowEditor send={send} path="/compliance-cases" close={() => setCreating(false)}
      complete={result => { setReceipt(result.id); setCreating(false); refresh(value => value + 1) }}
      action={{ route: "", title: "Open compliance case", fields: [
        { ...uuidField("customerId", "Customer ID"), initial: customerId },
        { name: "type", label: "Case type", options: reference.data.caseTypes },
        { name: "jurisdiction", label: "Jurisdiction", options: reference.data.jurisdictions },
        reason, { name: "screeningSource", label: "Screening source" }, { name: "dueAtUtc", label: "Review due (UTC)", kind: "utc" },
      ], validate: input => {
        if (customerId && input.customerId !== customerId) return "Use the customer that opened this form."
        if (Date.parse(String(input.dueAtUtc) + "Z") <= Date.now()) return "The due date must be in the future."
      } }} />}
    <Directory<Summary> send={send} path={customerId ? "/customers/" + customerId + "/compliance-cases" : "/compliance-cases"}
      title="Compliance cases" revision={revision} initial={initial} columns={["Case", "Type", "Status", "Jurisdiction", "Risk", "Officer", "Opened", "Due"]}
      validate={query => invalidRange(query) || invalidRange(query, "dueFromUtc", "dueToUtc") ? "Date range starts must precede or equal their ends." : undefined}
      filters={query => <>
        <SearchInput label="Case number or ID" name="search" maxLength={100} defaultValue={query.get("search") ?? ""} />
        {!customerId && <IdFilter query={query} name="customerId" label="Customer ID" />}
        {reference.data && <>
          <Choices label="Case type" name="type" values={reference.data.caseTypes} initial={query.get("type")} />
          <Choices label="Status" name="status" values={reference.data.statuses} initial={query.get("status")} />
          <Choices label="Jurisdiction" name="jurisdiction" values={reference.data.jurisdictions} initial={query.get("jurisdiction")} />
          <Choices label="Risk classification" name="risk" values={reference.data.riskClassifications} initial={query.get("risk")} />
        </>}
        <Input label="Officer subject ID" name="complianceOfficerId" maxLength={250} defaultValue={query.get("complianceOfficerId") ?? ""} />
        <RangeFields label="Opened" query={query} /><RangeFields label="Due" query={query} from="dueFromUtc" to="dueToUtc" />
        <SortFields values={["date", "caseNumber", "type", "status", "jurisdiction", "risk", "dueDate"]} query={query} descending />
      </>}
      row={item => <><td><RouteLink view="compliance-case" id={item.id} navigate={navigate}>{item.caseNumber}</RouteLink></td>
        <td>{label(item.type)}</td><td><StatusBadge>{label(item.status)}</StatusBadge></td><td>{item.jurisdiction}</td>
        <td><RiskBadge value={item.risk} /></td><td>{item.complianceOfficerId ?? "Unassigned"}</td>
        <td><DateLabel value={item.openedAtUtc} /></td><td><DateLabel value={item.dueAtUtc} /></td></>} />
  </>
}

export function complianceActions(item: ComplianceCase, profile: Profile, reference?: Reference): WorkflowAction[] {
  const actions: WorkflowAction[] = []
  if (!allows(profile, "compliance-officer")) return actions
  if (item.status === "Closed") return actions
  if (["Approved", "Rejected"].includes(item.status)) return [{ route: "/closure", title: "Close compliance case" }]
  if (item.status === "Open" || item.status === "AwaitingEvidence") actions.push({
    route: "/review-start", title: item.status === "Open" ? "Start compliance review" : "Resume compliance review",
    hint: "This operation assigns the review to the signed-in officer.",
  })
  if (item.status === "UnderReview") actions.push({ route: "/evidence-requests", title: "Request compliance evidence", fields: [reason] })
  if (reference?.screeningTypes.length) actions.push({ route: "/screenings", title: "Record manual screening",
    hint: "Enter the screening result gathered by the officer.",
    fields: [
      { name: "type", label: "Screening type", options: reference.screeningTypes }, { name: "source", label: "Screening source" },
      { name: "protectedReference", label: "Protected screening reference" }, { name: "match", label: "Potential match", kind: "boolean" },
      { name: "disposition", label: "Disposition", maxLength: 2000 },
    ],
  })
  actions.push(
    { route: "/kyc-reviews", title: "Record KYC review", fields: [
      { name: "findings", label: "Findings", maxLength: 2000 }, { name: "evidenceReference", label: "Evidence reference" },
      { name: "nextReviewAtUtc", label: "Next review (UTC)", kind: "utc" },
    ], validate: input => Date.parse(String(input.nextReviewAtUtc) + "Z") <= Date.now() ? "The next review must be in the future." : undefined },
    { route: "/due-diligence", title: "Record due diligence", fields: [
      { name: "enhanced", label: "Enhanced diligence", kind: "boolean" }, { ...reason, maxLength: 250 },
      { name: "sourceOfFunds", label: "Source-of-funds assessment", maxLength: 2000 }, { name: "evidenceReference", label: "Evidence reference" },
    ] },
    { route: "/documents", title: "Attach compliance document", fields: [
      { name: "type", label: "Document type" }, { name: "protectedReference", label: "Protected document reference" },
    ] },
  )
  if (reference?.riskClassifications.length) actions.push({ route: "/risk-assessments", title: "Record compliance risk assessment",
    fields: [{ name: "risk", label: "Risk classification", options: reference.riskClassifications }, { name: "code", label: "Risk factor code" }, rationale] })
  if (item.status === "UnderReview" && item.kycReviews.length && item.documents.length && item.riskFactors.length) {
    const canApprove = item.dueDiligence.length > 0 && (item.risk !== "High" || item.dueDiligence.some(entry => entry.enhanced))
    actions.push({ route: "/decisions", title: "Record human compliance decision", fields: [
      { name: "approved", label: "Decision", kind: "boolean", options: [
        ...(canApprove ? [{ code: "true", name: "Approve" }] : []), { code: "false", name: "Reject" },
      ] }, rationale,
    ], hint: canApprove ? undefined : "Approval requires due diligence and enhanced diligence for high-risk cases." })
  }
  return actions
}

export function ComplianceDetails({ send, navigate, profile, id, tab }: {
  send: Send; navigate: Navigate; profile: Profile; id: string; tab: string | null
}) {
  const [revision, setRevision] = useState(0)
  const [notice, setNotice] = useState("")
  const [referenceRevision, retryReference] = useState(0)
  const path = "/compliance-cases/" + id
  const result = useRead<ComplianceCase>(send, id ? path : null, revision)
  const reference = useRead<Reference>(send, result.data && !["Approved", "Rejected", "Closed"].includes(result.data.status) ? referencePath : null, referenceRevision)
  const refresh = () => setRevision(value => value + 1)
  if (!id) return <EmptyState>This record is unavailable.</EmptyState>
  if (!result.data) return <RequestState error={result.error} retry={result.denied ? undefined : refresh} />
  const item = result.data
  const reader = allows(profile, "banking-reader")
  return <>
    {notice && <Notification>{notice}</Notification>}
    {reference.error && <RequestState error={reference.error} retry={() => retryReference(value => value + 1)} />}
    <WorkflowActions send={send} path={path} record={{ number: item.caseNumber, version: item.version }}
      actions={complianceActions(item, profile, reference.data)} refresh={refresh} notify={setNotice} />
    <RecordTabs tab={tab} select={key => navigate("compliance-case", id, key)} items={[
      { key: "overview", label: "Overview", content: <>
        <Facts values={[
          ["Case number", item.caseNumber], ["Type", label(item.type)], ["Status", <StatusBadge>{label(item.status)}</StatusBadge>],
          ["Jurisdiction", item.jurisdiction], ["Risk", <RiskBadge value={item.risk} />], ["Reason", item.reason],
          ["Screening source", item.screeningSource], ["Responsible officer", item.complianceOfficerId ?? "Unassigned"],
          ["Opened", <DateLabel value={item.openedAtUtc} />], ["Due", <DateLabel value={item.dueAtUtc} />],
          ["Customer", reader ? <RouteLink view="customer" id={item.customerId} navigate={navigate}>Open customer</RouteLink> : item.customerId],
        ]} />
        {reader && <RecordCopilot send={send} context={{ entityType: "ComplianceCase", entityId: id }} />}
      </> },
      { key: "screenings", label: "Manual screening", content: <>
        <p>These are results recorded by compliance officers.</p>
        <EntryList items={item.screenings} empty="No screening results recorded." values={entry => [
          ["Type", label(entry.type)], ["Source", entry.screeningSource], ["Potential match", entry.potentialMatch ? "Yes" : "No"],
          ["Disposition", entry.disposition], ["Evidence", entry.protectedReference], ["Officer", entry.officer], ["Recorded", <DateLabel value={entry.atUtc} />],
        ]} />
      </> },
      { key: "kyc", label: "KYC and diligence", content: <>
        <h3>KYC reviews</h3><EntryList items={item.kycReviews} empty="No KYC reviews recorded." values={entry => [
          ["Findings", entry.findings], ["Evidence", entry.evidenceReference], ["Officer", entry.officer],
          ["Reviewed", <DateLabel value={entry.reviewedAtUtc} />], ["Next review", <DateLabel value={entry.nextReviewAtUtc} />],
        ]} />
        <h3>Due diligence</h3><EntryList items={item.dueDiligence} empty="No due diligence recorded." values={entry => [
          ["Level", entry.enhanced ? "Enhanced" : "Standard"], ["Reason", entry.reason], ["Source-of-funds assessment", entry.sourceOfFundsAssessment],
          ["Evidence", entry.evidenceReference], ["Officer", entry.officer], ["Recorded", <DateLabel value={entry.atUtc} />],
        ]} />
      </> },
      { key: "evidence", label: "Evidence and risk", content: <>
        <h3>Evidence references</h3><EntryList items={item.documents} empty="No documents attached." values={entry => [
          ["Type", entry.type], ["Protected reference", entry.protectedReference], ["Actor", entry.actor], ["Added", <DateLabel value={entry.addedAtUtc} />],
        ]} />
        <h3>Risk assessment</h3><EntryList items={item.riskFactors} empty="No risk factors recorded." values={entry => [
          ["Classification", <RiskBadge value={entry.classification} />], ["Factor", entry.code], ["Rationale", entry.rationale],
          ["Assessor", entry.assessor], ["Recorded", <DateLabel value={entry.atUtc} />],
        ]} />
      </> },
      { key: "review", label: "Decision and review history", content: <>
        <Facts values={[
          ["Decision", item.decision ?? "Pending"], ["Rationale", item.rationale],
          ["Reviewed", item.reviewedAtUtc ? <DateLabel value={item.reviewedAtUtc} /> : null],
          ["Closed", item.closedAtUtc ? <DateLabel value={item.closedAtUtc} /> : null],
        ]} />
        <EntryList items={item.reviewHistory} empty="No review history." values={entry => [
          ["From", label(entry.previousStatus)], ["To", label(entry.newStatus)], ["Actor", entry.actor],
          ["Reason", entry.reason], ["Recorded", <DateLabel value={entry.atUtc} />],
        ]} />
      </> },
    ]} />
  </>
}
