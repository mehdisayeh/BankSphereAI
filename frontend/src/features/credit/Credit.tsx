import { useState } from "react"
import { RouteLink, type Navigate } from "../../app/Shell"
import { uuid, type Send } from "../../shared/api/api"
import { Directory } from "../../shared/banking/Directory"
import { Choices, Facts, money, SortFields, uuidPattern } from "../../shared/banking/Fields"
import { RecordCopilot, RecordTabs } from "../../shared/banking/RecordView"
import { IdFilter, invalidRange, RangeFields } from "../../shared/banking/RiskFilters"
import { EntryList, rationale, reason, WorkflowActions, type Receipt, type WorkflowAction } from "../../shared/banking/Workflow"
import { useRead } from "../../shared/hooks/useRead"
import { DateLabel, label, RequestState } from "../../shared/shared"
import { Button, EmptyState, Input, Notification, SearchInput, StatusBadge } from "../../shared/ui/components"
import { catalogReady } from "../accounts/contracts"
import { allows, type Profile } from "../session/auth"
import { CreditDocumentIntake, documentFields, readRows, RepeatedFields, SubmitCredit } from "./CreditForms"
import { creditStatuses, referencePath, type CreditDetails, type CreditReference, type CreditStatus, type CreditSummary, type Money } from "./contracts"

export function CreditDirectory({ send, navigate, profile, customerId, initial }: {
  send: Send; navigate: Navigate; profile: Profile; customerId?: string; initial?: URLSearchParams
}) {
  const operator = allows(profile, "banking-operator"), reader = allows(profile, "banking-reader")
  const [revision, refresh] = useState(0)
  const [catalogRevision, retry] = useState(0)
  const [creating, setCreating] = useState(false)
  const [receipt, setReceipt] = useState<Receipt>()
  const reference = useRead<CreditReference>(send, operator || allows(profile, "credit-officer") ? referencePath : null, catalogRevision)
  const ready = reference.data && catalogReady(reference.data.products)
  return <>
    {operator && <div className="banking-toolbar">
      <Button variant="primary" disabled={!ready} onClick={() => setCreating(true)}>Submit credit application</Button>
      {!ready && <span className="muted">{reference.error ?? (reference.data ? "Credit product catalog unavailable." : "Loading credit products…")}</span>}
      {reference.error && <Button onClick={() => retry(value => value + 1)}>Retry products</Button>}
    </div>}
    {receipt && <Notification>Application {receipt.id} submitted · version {receipt.version}. Directory visibility depends on the application read grant.</Notification>}
    {creating && ready && reference.data && <SubmitCredit send={send} reference={reference.data} customerId={customerId}
      close={() => setCreating(false)} complete={result => { setReceipt(result); setCreating(false); refresh(value => value + 1) }} />}
    {!reader ? <p>The credit directory requires banking-reader access.</p> : <Directory<CreditSummary> send={send}
      path={customerId ? "/customers/" + customerId + "/credit-applications" : "/credit-applications"} title="Credit applications"
      revision={revision} initial={initial} columns={["Application", "Status", "Product", "Requested amount", "Term", "Officer", "Submitted"]}
      validate={query => {
        if (invalidRange(query)) return "Submission start must precede or equal the end."
        if (query.has("minAmount") && query.has("maxAmount") && Number(query.get("minAmount")) > Number(query.get("maxAmount")))
          return "Minimum amount must not exceed the maximum."
      }}
      filters={query => <>
        <SearchInput label="Application number or ID" name="search" maxLength={100} defaultValue={query.get("search") ?? ""} />
        {!customerId && <IdFilter query={query} name="customerId" label="Customer ID" />}
        <Choices label="Status" name="status" values={reference.data?.statuses ?? creditStatuses} initial={query.get("status")} />
        {[["loanProductId", "Exact credit product code"], ["loanPurpose", "Loan purpose"], ["assignedCreditOfficerId", "Officer subject ID"]]
          .map(([name, title]) => <Input key={name} name={name} label={title} maxLength={250} defaultValue={query.get(name) ?? ""} />)}
        <Input label="Currency code" name="currency" pattern="[A-Za-z]{3}" defaultValue={query.get("currency") ?? ""} />
        <Input label="Minimum amount" name="minAmount" type="number" min={0} step="0.0001" defaultValue={query.get("minAmount") ?? ""} />
        <Input label="Maximum amount" name="maxAmount" type="number" min={0} step="0.0001" defaultValue={query.get("maxAmount") ?? ""} />
        <RangeFields label="Submitted" query={query} />
        <SortFields values={["date", "applicationNumber", "status", "loanProductId", "amount", "currency", "termMonths"]} query={query} descending />
      </>}
      row={item => <><td><RouteLink view="credit-application" id={item.id} navigate={navigate}>{item.applicationNumber}</RouteLink></td>
        <td><StatusBadge>{label(item.status)}</StatusBadge></td><td>{item.loanProductId}</td>
        <td>{money(item.requestedAmount, item.currency)}</td><td>{item.termMonths} months</td>
        <td>{item.assignedCreditOfficerId ?? "Unassigned"}</td><td><DateLabel value={item.submittedAtUtc} /></td></>} />}
    {!reader && allows(profile, "credit-officer") && <form className="filters" onSubmit={event => {
      event.preventDefault()
      const id = String(new FormData(event.currentTarget).get("id"))
      if (uuid.test(id)) navigate("credit-application", id)
    }}><Input label="Known application ID" name="id" pattern={uuidPattern} required />
      <Button type="submit">Open application</Button></form>}
    {operator && <CreditDocumentIntake key={receipt?.id} send={send} initial={receipt} />}
  </>
}

export function creditActions(status: CreditStatus | CreditDetails, profile: Profile, reference?: CreditReference): WorkflowAction[] {
  const result: WorkflowAction[] = []
  if (allows(profile, "banking-operator") && ["Draft", "AwaitingDocuments"].includes(status.status))
    result.push({ route: "/documents", title: "Attach credit document", fields: documentFields })
  if (allows(profile, "banking-operator") && status.status === "AwaitingDocuments")
    result.push({ route: "/resubmission", title: "Resubmit credit application" })
  if (!allows(profile, "credit-officer") || !("financial" in status)) return result
  const item = status
  const assigned = item.assignedCreditOfficerId === profile.id
  if (item.status === "Submitted") result.push({ route: "/assessment-start", title: "Start assessment and assign officer", fields: [
    { name: "officer", label: "Officer subject ID", initial: profile.id }, reason,
  ] })
  if (item.status === "Submitted" || item.status === "Assessing" && assigned)
    result.push({ route: "/document-requests", title: "Request additional documents", fields: [reason] })
  const evidence = { name: "evidenceReference", label: "Attached document", options: [...new Set(item.documents.map(document => document.protectedReference))] }
  const inCycle = (at: string) => !!item.submittedAtUtc && Date.parse(at) >= Date.parse(item.submittedAtUtc)
  if (item.status === "Assessing" && assigned) {
    if (item.documents.length) {
      const factors = [{ name: "code", label: "Risk factor code" }, rationale, evidence]
      result.push({ route: "/assessments", title: "Run policy assessment", hint: "The service calculates affordability and debt-to-income using its configured financial policy.",
        render: <RepeatedFields title="Evidence-backed factor" name="factors" fields={factors} minimum={1} />,
        payload: (_, form) => ({ factors: readRows(form, "factors", factors) }),
      })
    }
    if (item.assessments.some(entry => inCycle(entry.assessedAtUtc)) && reference?.recommendations.length)
      result.push({ route: "/recommendations", title: "Record recommendation", fields: [
        { name: "recommendation", label: "Advisory recommendation", options: reference.recommendations }, rationale, evidence,
      ] })
    if (item.recommendations.some(entry => inCycle(entry.atUtc)))
      result.push({ route: "/reviews", title: "Request independent credit review", fields: [{ name: "reviewer", label: "Reviewer subject ID" }, reason],
        validate: data => data.reviewer === item.assignedCreditOfficerId ? "Select a reviewer other than the assigned assessor." : undefined })
  }
  const pending = item.reviewRequests.at(-1)
  if (item.status === "AwaitingHumanReview" && !assigned && pending?.reviewer === profile.id && !pending.completedAtUtc && item.documents.length)
    result.push({ route: "/decisions", title: "Record human credit decision", fields: [
      { name: "approved", label: "Decision", kind: "boolean", options: [{ code: "true", name: "Approve" }, { code: "false", name: "Reject" }] }, rationale, evidence,
    ] })
  return result
}

const amount = (value: Money) => money(value.amount, value.currency.code)

export function CreditApplication({ send, navigate, profile, id, tab }: {
  send: Send; navigate: Navigate; profile: Profile; id: string; tab: string | null
}) {
  const [revision, setRevision] = useState(0)
  const [notice, setNotice] = useState("")
  const [referenceRevision, retryReference] = useState(0)
  const officer = allows(profile, "credit-officer"), reader = allows(profile, "banking-reader")
  const path = "/credit-applications/" + id
  const full = useRead<CreditDetails>(send, id && officer ? path : null, revision)
  const partial = useRead<CreditStatus>(send, id && reader && (!officer || full.denied) ? path + "/status" : null, revision)
  const reference = useRead<CreditReference>(send, full.data?.status === "Assessing" &&
    full.data.assignedCreditOfficerId === profile.id && full.data.assessments.length ? referencePath : null, referenceRevision)
  const result = officer && !(full.denied && reader) ? full : partial
  const item = result.data
  const details = full.data
  const refresh = () => setRevision(value => value + 1)
  if (!id) return <EmptyState>This record is unavailable.</EmptyState>
  if (!item) return <RequestState error={result.error} retry={result.denied ? undefined : refresh} />
  const items = [{ key: "overview", label: "Overview", content: <>
    <Facts values={[
      ["Application number", item.applicationNumber], ["Status", <StatusBadge>{label(item.status)}</StatusBadge>],
      ["Product", "loanProductId" in item ? item.loanProductId : item.productId],
      ["Purpose", "loanPurpose" in item ? item.loanPurpose : item.purpose],
      ["Requested amount", "requestedTermMonths" in item ? amount(item.requestedAmount) : money(item.requestedAmount, item.currency)],
      ["Term", ("requestedTermMonths" in item ? item.requestedTermMonths : item.termMonths) + " months"],
      ["Officer", ("assignedCreditOfficerId" in item ? item.assignedCreditOfficerId : item.assignedOfficer) ?? "Unassigned"],
      ["Submitted", <DateLabel value={item.submittedAtUtc} />], ["Reviewed", <DateLabel value={item.reviewedAtUtc} />],
      ["Customer", reader ? <RouteLink view="customer" id={item.customerId} navigate={navigate}>Open customer</RouteLink> : item.customerId],
    ]} />
    {reader && <RecordCopilot send={send} context={{ entityType: "CreditApplication", entityId: id }} />}
  </> }]
  if (details) items.push(
    { key: "financial", label: "Financial profile", content: <>
      <Facts values={[
        ["Employment", details.financial.employmentType], ["Declared income", amount(details.financial.declaredMonthlyIncome)],
        ["Declared expenses", amount(details.financial.declaredMonthlyExpenses)], ["Debt payments", amount(details.financial.existingMonthlyDebtPayments)],
        ["Housing expenses", amount(details.financial.housingExpenses)],
      ]} />
      <h3>Income sources</h3><EntryList items={details.incomeSources} empty="No income sources." values={entry => [
        ["Type", entry.type], ["Monthly amount", money(entry.monthlyAmount, entry.currencyCode)], ["Evidence", entry.evidenceReference],
      ]} />
      <h3>Existing debt</h3><EntryList items={details.existingDebts} empty="No debts recorded." values={entry => [
        ["Lender", entry.lenderReference], ["Outstanding", money(entry.outstandingAmount, entry.currencyCode)], ["Monthly payment", money(entry.monthlyPayment, entry.currencyCode)],
      ]} />
      <h3>Obligations</h3><EntryList items={details.obligations} empty="No obligations recorded." values={entry => [
        ["Type", entry.type], ["Monthly amount", money(entry.monthlyAmount, entry.currencyCode)],
      ]} />
    </> },
    { key: "evidence", label: "Evidence", content: <>
      <h3>Documents</h3><EntryList items={details.documents} empty="No documents attached." values={entry => [
        ["Type", entry.type], ["Protected reference", entry.protectedReference], ["Actor", entry.actor], ["Added", <DateLabel value={entry.addedAtUtc} />],
      ]} />
      <h3>Collateral</h3><EntryList items={details.collateral} empty="No collateral recorded." values={entry => [
        ["Type", entry.type], ["Protected reference", entry.protectedReference], ["Declared value", money(entry.declaredValue, entry.currencyCode)],
      ]} />
    </> },
    { key: "assessments", label: "Assessments", content: <>
      <EntryList items={details.assessments} empty="Policy calculations unavailable. No assessment has been recorded." values={entry => [
        ["Assessment time", <DateLabel value={entry.assessedAtUtc} />], ["Assessor", entry.assessor], ["Policy version", entry.policyVersion],
        ["Debt-to-income", new Intl.NumberFormat(undefined, { style: "percent", maximumFractionDigits: 2 }).format(entry.debtToIncomeRatio)],
        ["Disposable monthly income", money(entry.disposableMonthlyIncome, entry.currencyCode)],
        ["Risk factors", <EntryList items={entry.riskFactors} empty="No factors recorded." values={factor => [
          ["Code", factor.code], ["Rationale", factor.rationale], ["Evidence", factor.evidenceReference],
        ]} />],
      ]} />
      <h3>Advisory recommendations</h3><EntryList items={details.recommendations} empty="No recommendations." values={entry => [
        ["Recommendation", label(entry.recommendation)], ["Rationale", entry.rationale], ["Evidence", entry.evidenceReference],
        ["Officer", entry.actor], ["Recorded", <DateLabel value={entry.atUtc} />],
      ]} />
    </> },
    { key: "decisions", label: "Human review and decisions", content: <>
      <h3>Independent review</h3><EntryList items={details.reviewRequests} empty="No review requested." values={entry => [
        ["Reviewer", entry.reviewer], ["Reason", entry.reason], ["Requested", <DateLabel value={entry.requestedAtUtc} />],
        ["Completed", entry.completedAtUtc ? <DateLabel value={entry.completedAtUtc} /> : "Pending"],
      ]} />
      <h3>Decision history</h3><EntryList items={details.decisionHistory} empty="No decisions recorded." values={entry => [
        ["Status", label(entry.status)], ["Rationale", entry.rationale], ["Evidence", entry.evidenceReference],
        ["Officer", entry.actor], ["Recorded", <DateLabel value={entry.atUtc} />],
      ]} />
    </> },
    { key: "history", label: "Status history", content: <EntryList items={details.statusHistory} empty="No history recorded." values={entry => [
      ["From", label(entry.previousStatus)], ["To", label(entry.newStatus)], ["Actor", entry.actor],
      ["Reason", entry.reason], ["Recorded", <DateLabel value={entry.atUtc} />],
    ]} /> },
  )
  return <>
    {notice && <Notification>{notice}</Notification>}
    {reference.error && <RequestState error={reference.error} retry={() => retryReference(value => value + 1)} />}
    <WorkflowActions send={send} path={path} record={{ number: item.applicationNumber, version: item.version }}
      actions={creditActions(item, profile, reference.data)} refresh={refresh} notify={setNotice} />
    <RecordTabs tab={tab} select={key => navigate("credit-application", id, key)} items={items} />
  </>
}
