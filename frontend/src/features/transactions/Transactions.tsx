import { useState } from "react"
import { FraudDirectory } from "../fraud/Fraud"
import { Monitoring } from "../monitoring/Monitoring"
import type { Navigate } from "../../app/Shell"
import { RouteLink } from "../../app/Shell"
import { allows, type Profile } from "../session/auth"
import type { Send } from "../../shared/api/api"
import { Directory } from "../../shared/banking/Directory"
import { Choices, Facts, money, SortFields } from "../../shared/banking/Fields"
import { RecordCopilot, RecordTabs } from "../../shared/banking/RecordView"
import { useRead } from "../../shared/hooks/useRead"
import { DateLabel, label, RequestState } from "../../shared/shared"
import { EmptyState, Input, SearchInput, StatusBadge } from "../../shared/ui/components"

type Transaction = {
  id: string; accountId: string; customerId: string; externalReference: string
  type: string; direction: string; amount: number; currency: string; status: string; transactionDateUtc: string
}
type Details = Transaction & { source: string; simulatorBatchId: string; simulationScenarioId: string; isSynthetic: boolean }
type Reference = { transactionTypes: string[]; directions: string[]; statuses: string[] }
export function TransactionDirectory({ send, navigate, path = "/transactions" }: { send: Send; navigate: Navigate; path?: string }) {
  const reference = useRead<Reference>(send, "/reference-data/transactions", 0)
  return <>
    {reference.error && <p role="status">Transaction filter options are unavailable. Search and range filters remain available.</p>}
    <Directory<Transaction> send={send} path={path} title="Transactions" validate={query => {
      const from = query.get("fromUtc"), to = query.get("toUtc")
      const minimum = query.get("minAmount"), maximum = query.get("maxAmount")
      if (from && to && Date.parse(from) >= Date.parse(to)) return "From must precede the exclusive end date."
      if (minimum && maximum && Number(minimum) > Number(maximum)) return "Minimum amount must not exceed maximum amount."
    }}
      columns={["External reference", "Date", "Direction", "Type", "Status", "Amount"]}
      filters={query => <>
        <SearchInput label="Transaction ID or external reference" name="search" defaultValue={query.get("search") ?? ""} maxLength={100} />
        {reference.data && <>
          <Choices label="Type" name="type" values={reference.data.transactionTypes} initial={query.get("type")} />
          <Choices label="Direction" name="direction" values={reference.data.directions} initial={query.get("direction")} />
          <Choices label="Status" name="status" values={reference.data.statuses} initial={query.get("status")} />
        </>}
        <Input label="Currency code" name="currency" defaultValue={query.get("currency") ?? ""} pattern="[A-Za-z]{3}" maxLength={3} />
        <Input label="Minimum amount" name="minAmount" type="number" min="0" max="999999999999999.9999" step="0.0001" defaultValue={query.get("minAmount") ?? ""} />
        <Input label="Maximum amount" name="maxAmount" type="number" min="0" max="999999999999999.9999" step="0.0001" defaultValue={query.get("maxAmount") ?? ""} />
        <Input label="From (UTC, inclusive)" type="datetime-local" name="fromUtc" defaultValue={query.get("fromUtc")?.slice(0, 16)} />
        <Input label="To (UTC, exclusive)" type="datetime-local" name="toUtc" defaultValue={query.get("toUtc")?.slice(0, 16)} />
        <SortFields values={["date", "amount", "type", "direction", "status", "currency", "externalReference"]} query={query} descending />
      </>}
      row={item => <>
        <td><RouteLink view="transaction" id={item.id} navigate={navigate}>{item.externalReference}</RouteLink></td>
        <td><DateLabel value={item.transactionDateUtc} /></td><td>{label(item.direction)}</td><td>{label(item.type)}</td>
        <td><StatusBadge>{label(item.status)}</StatusBadge></td><td>{money(item.amount, item.currency)}</td>
      </>} />
  </>
}

export function TransactionDetails({ send, navigate, profile, id, tab }: {
  send: Send; navigate: Navigate; profile: Profile; id: string; tab: string | null
}) {
  const path = "/transactions/" + id
  const [revision, setRevision] = useState(0)
  const result = useRead<Details>(send, id ? path : null, revision)
  if (!id) return <EmptyState>This record is unavailable.</EmptyState>
  if (!result.data) return <RequestState error={result.error} retry={result.denied ? undefined : () => setRevision(value => value + 1)} />
  const item = result.data
  const items = [{ key: "overview", label: "Overview", content: <>
    <Facts values={[
      ["External reference", item.externalReference], ["Amount", money(item.amount, item.currency)], ["Currency", item.currency],
      ["Direction", label(item.direction)], ["Type", label(item.type)], ["Status", <StatusBadge>{label(item.status)}</StatusBadge>],
      ["Transaction date", <DateLabel value={item.transactionDateUtc} />], ["Source", item.source],
      ["Customer", <RouteLink view="customer" id={item.customerId} navigate={navigate}>Open customer</RouteLink>],
      ["Account", <RouteLink view="account" id={item.accountId} navigate={navigate}>Open account</RouteLink>],
      ...(item.isSynthetic ? [["Processing context", "Synthetic transaction"], ["Simulator batch", item.simulatorBatchId],
        ["Simulation scenario", item.simulationScenarioId]] as [string, string][] : []),
    ]} />
    <RecordCopilot send={send} context={{ entityType: "Transaction", entityId: id }} />
  </> }, {
    key: "fraud", label: "Fraud investigations", content: <FraudDirectory send={send} navigate={navigate} profile={profile} transactionId={id} />,
  }]
  if (allows(profile, "fraud-reviewer")) items.push({
    key: "monitoring", label: "Detection history", content: <Monitoring send={send} navigate={navigate} transactionId={id} />,
  })
  return <RecordTabs tab={tab} select={key => navigate("transaction", id, key)} items={items} />
}
