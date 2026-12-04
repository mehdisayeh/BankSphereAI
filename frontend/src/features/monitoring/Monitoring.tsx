import { useState } from "react"
import { RouteLink, type Navigate } from "../../app/Shell"
import type { Send } from "../../shared/api/api"
import { Directory } from "../../shared/banking/Directory"
import { Facts, SortFields } from "../../shared/banking/Fields"
import { IdFilter, invalidRange, RangeFields } from "../../shared/banking/RiskFilters"
import { RiskBadge } from "../../shared/banking/Workflow"
import { useRead } from "../../shared/hooks/useRead"
import { DateLabel, label, RequestState } from "../../shared/shared"
import { Card, EmptyState, Input, SearchInput, StatusBadge } from "../../shared/ui/components"

type Alert = {
  id: string; transactionId: string; accountId: string; customerId: string; detectedAtUtc: string
  rule: string; riskScore: number; processingStatus: string
  investigations: { caseId: string; createdAtUtc: string; riskLevel: string | null; severity: string | null }[]
}

export function Monitoring({ send, navigate, transactionId, initial }: { send: Send; navigate: Navigate; transactionId?: string; initial?: URLSearchParams }) {
  return <>
    <p className="muted">Coverage includes observed detections. Case links appear as authorized investigation events become available.</p>
    <Directory<Alert> send={send} path={"/monitoring/alerts" + (transactionId ? "?transactionId=" + transactionId : "")} title="Suspicious transaction alerts" initial={initial}
      columns={["Detection time (UTC)", "Rule", "Risk score", "Status", "Investigations"]}
      validate={query => {
        if (invalidRange(query, "fromUtc", "toUtc", true)) return "The detection window must end after it starts."
        if (query.has("minRiskScore") && query.has("maxRiskScore") && Number(query.get("minRiskScore")) > Number(query.get("maxRiskScore")))
          return "Minimum risk score must not exceed the maximum."
      }}
      filters={query => <>
        <SearchInput label="Alert ID, transaction ID or rule prefix" name="search" maxLength={100} defaultValue={query.get("search") ?? ""} />
        {!transactionId && <IdFilter query={query} name="transactionId" label="Transaction ID" />}
        <IdFilter query={query} name="accountId" label="Account ID" /><IdFilter query={query} name="customerId" label="Customer ID" />
        <Input label="Minimum risk score" name="minRiskScore" type="number" min={0} max={100} step="any" defaultValue={query.get("minRiskScore") ?? ""} />
        <Input label="Maximum risk score" name="maxRiskScore" type="number" min={0} max={100} step="any" defaultValue={query.get("maxRiskScore") ?? ""} />
        <RangeFields query={query} label="Detection" endLabel="exclusive" />
        <SortFields values={["date", "riskScore", "rule"]} query={query} descending />
      </>}
      row={item => <>
        <td><time dateTime={item.detectedAtUtc}>{item.detectedAtUtc}</time></td>
        <td><RouteLink view="monitoring-alert" id={item.id} navigate={navigate}>{item.rule}</RouteLink></td>
        <td>{item.riskScore}</td><td><StatusBadge>{label(item.processingStatus)}</StatusBadge></td>
        <td>{item.investigations.length ? item.investigations.map(entry => <div key={entry.caseId}>
          <RouteLink view="fraud-case" id={entry.caseId} navigate={navigate}>Open case {entry.caseId}</RouteLink>
          {entry.severity && <> <RiskBadge value={entry.severity} /></>}
        </div>) : "No visible case reference"}</td>
      </>} />
  </>
}

export function AlertDetails({ send, navigate, id }: { send: Send; navigate: Navigate; id: string }) {
  const [revision, retry] = useState(0)
  const alert = useRead<Alert>(send, id ? "/monitoring/alerts/" + id : null, revision)
  if (!id) return <EmptyState>This record is unavailable.</EmptyState>
  if (!alert.data) return <RequestState error={alert.error} retry={alert.denied ? undefined : () => retry(value => value + 1)} />
  const item = alert.data
  return <Card><Facts values={[
    ["Rule", item.rule], ["Detection time (UTC)", <time dateTime={item.detectedAtUtc}>{item.detectedAtUtc}</time>], ["Risk score", item.riskScore],
    ["Processing status", <StatusBadge>{label(item.processingStatus)}</StatusBadge>],
    ["Customer", <RouteLink view="customer" id={item.customerId} navigate={navigate}>Open customer</RouteLink>],
    ["Account", <RouteLink view="account" id={item.accountId} navigate={navigate}>Open account</RouteLink>],
    ["Transaction", <RouteLink view="transaction" id={item.transactionId} navigate={navigate}>Open transaction</RouteLink>],
    ["Detection history", <RouteLink view="transaction" id={item.transactionId} tab="monitoring" navigate={navigate}>Open transaction detection history</RouteLink>],
  ]} />
    <h2>Authorized investigation references</h2>
    {item.investigations.length ? <ul>{item.investigations.map(entry => <li key={entry.caseId}>
      <RouteLink view="fraud-case" id={entry.caseId} navigate={navigate}>{entry.caseId}</RouteLink> · <DateLabel value={entry.createdAtUtc} />
      {entry.riskLevel && <> · Risk {label(entry.riskLevel)}</>}
      {entry.severity && <> · <RiskBadge value={entry.severity} /></>}
    </li>)}</ul> : <p>No visible case reference for this detection.</p>}
  </Card>
}
