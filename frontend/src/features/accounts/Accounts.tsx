import { useState } from "react"
import { RouteLink, type Navigate } from "../../app/Shell"
import type { Send } from "../../shared/api/api"
import { Directory } from "../../shared/banking/Directory"
import { Choices, Facts, money, SortFields } from "../../shared/banking/Fields"
import { RecordCopilot, RecordTabs } from "../../shared/banking/RecordView"
import { useRead } from "../../shared/hooks/useRead"
import { DateLabel, label, RequestState } from "../../shared/shared"
import { Button, Card, DataTable, EmptyState, Notification, SearchInput, StatusBadge } from "../../shared/ui/components"
import { allows, type Profile } from "../session/auth"
import { TransactionDirectory } from "../transactions/Transactions"
import { LifecycleForm, OpenAccount, type LifecycleAction } from "./AccountForms"
import { activeRestriction, canClose, catalogReady, type Account, type AccountReference, type AccountSummary, type Balance, type History } from "./contracts"

export function AccountDirectory({ send, navigate, profile, customerId }: {
  send: Send; navigate: Navigate; profile: Profile; customerId?: string
}) {
  const [revision, setRevision] = useState(0)
  const [creating, setCreating] = useState(false)
  const [receipt, setReceipt] = useState("")
  const reference = useRead<AccountReference>(send, "/reference-data/accounts", revision)
  const catalogAvailable = reference.data && catalogReady(reference.data.products) && catalogReady(reference.data.branches)
  return <>
    {allows(profile, "banking-operator") && <div className="banking-toolbar">
      <Button variant="primary" disabled={!catalogAvailable} onClick={() => setCreating(true)}>Open account</Button>
      {!catalogAvailable && <span className="muted">{reference.data ? "Product or branch catalog unavailable." : reference.error || "Loading account catalogs…"}</span>}
      {reference.error && <Button onClick={() => setRevision(value => value + 1)}>Retry catalogs</Button>}
    </div>}
    {receipt && <Notification>Account {receipt} opened. Directory visibility depends on the account read grant.</Notification>}
    {creating && reference.data && <OpenAccount send={send} reference={reference.data} customerId={customerId}
      close={() => setCreating(false)} complete={account => {
        setReceipt(account.accountNumber || account.id)
        setCreating(false)
        setRevision(value => value + 1)
      }} />}
    <Directory<AccountSummary> send={send} path={customerId ? "/customers/" + customerId + "/accounts" : "/accounts"} revision={revision}
      title="Accounts" columns={["Account number", "Type", "Product", "Currency", "Status", ...(customerId ? ["Ownership"] : [])]}
      filters={query => <>
        <SearchInput label="Account number, ID, IBAN or BIC" name="search" defaultValue={query.get("search") ?? ""} maxLength={64} />
        {reference.data && <>
          <Choices label="Account type" name="type" values={reference.data.accountTypes} initial={query.get("type")} />
          <Choices label="Currency" name="currency" values={reference.data.currencies.map(item => item.code)} initial={query.get("currency")} />
          <Choices label="Lifecycle status" name="status" values={reference.data.accountStatuses} initial={query.get("status")} />
        </>}
        <SearchInput label="Exact product code" name="productCode" maxLength={250} defaultValue={query.get("productCode") ?? ""} />
        <SortFields values={["accountNumber", "productCode", "type", "currency", "status", "openedAt"]} query={query} />
      </>}
      row={item => <>
        <td><RouteLink view="account" id={item.id} navigate={navigate}>{item.accountNumber}</RouteLink></td>
        <td>{label(item.type)}</td><td>{item.productName} · {item.productCode}</td><td>{item.currency}</td>
        <td><StatusBadge>{label(item.status)}</StatusBadge></td>{customerId && <td>{item.customerOwnershipType ?? "Unavailable"}</td>}
      </>} />
  </>
}

function LifecycleHistory({ send, path, revision }: { send: Send; path: string; revision: number }) {
  const [retry, setRetry] = useState(0)
  const result = useRead<History[]>(send, path + "/lifecycle-history", revision + retry)
  if (!result.data) return <RequestState error={result.error} retry={result.denied ? undefined : () => setRetry(value => value + 1)} />
  if (!result.data.length) return <EmptyState>No lifecycle history.</EmptyState>
  return <DataTable caption="Account lifecycle history">
    <thead><tr>{["Changed at", "Actor", "Action", "Previous", "New", "Rationale", "Restriction", "Version"].map(column => <th scope="col" key={column}>{column}</th>)}</tr></thead>
    <tbody>{result.data.map(entry => <tr key={entry.id}>
      <td><DateLabel value={entry.changedAtUtc} /></td><td>{entry.changedBy}</td><td>{entry.action ?? "Status changed"}</td>
      <td>{entry.previousStatus}</td><td>{entry.newStatus}</td><td>{entry.reason}</td><td>{entry.restrictionId ?? "—"}</td><td>{entry.version ?? "—"}</td>
    </tr>)}</tbody>
  </DataTable>
}

export function lifecycleActions(account: Account, profile: Profile, balance: Balance | undefined, now: number): LifecycleAction[] {
  const operator = allows(profile, "banking-operator")
  const compliance = allows(profile, "compliance-officer")
  const { status, restrictions } = account
  const actions: LifecycleAction[] = []
  if (operator && ["Pending", "Suspended"].includes(status) && !restrictions.some(item => activeRestriction(item, now)))
    actions.push({ route: "activation", label: "Activate account" })
  if (operator && status === "Active") actions.push({ route: "suspension", label: "Suspend account" })
  if (operator && ["Pending", "Active", "Suspended"].includes(status) && canClose(account, balance, now))
    actions.push({ route: "closure", label: "Close account" })
  if (compliance && ["Active", "Suspended"].includes(status)) actions.push({ route: "freeze", label: "Freeze account" })
  if (compliance && status === "Frozen") actions.push({ route: "unfreeze", label: "Unfreeze account" })
  if (compliance && status !== "Closed") actions.push({ route: "restrictions", label: "Add restriction" })
  return actions
}

export function AccountDetails({ send, navigate, profile, id, tab }: {
  send: Send; navigate: Navigate; profile: Profile; id: string; tab: string | null
}) {
  const [revision, setRevision] = useState(0)
  const [balanceRetry, setBalanceRetry] = useState(0)
  const [action, setAction] = useState<LifecycleAction>()
  const [receipt, setReceipt] = useState("")
  const path = "/accounts/" + id
  const result = useRead<Account>(send, id ? path : null, revision)
  const balance = useRead<Balance>(send, result.data ? path + "/balance" : null, revision + balanceRetry)
  function refresh() { setAction(undefined); setRevision(value => value + 1) }
  if (!id) return <EmptyState>This record is unavailable.</EmptyState>
  if (!result.data) return <RequestState error={result.error} retry={result.denied ? undefined : refresh} />
  const account = result.data, snapshot = balance.data
  const now = Date.now()
  const actions = lifecycleActions(account, profile, snapshot, now)
  return <>
    {receipt && <Notification>{receipt}</Notification>}
    {actions.length > 0 && <div className="banking-toolbar">{actions.map(item => <Button key={item.route} onClick={() => setAction(item)}>{item.label}</Button>)}</div>}
    {action && <LifecycleForm send={send} account={account} action={action} close={() => setAction(undefined)}
      refresh={refresh} complete={() => { setReceipt(action.label + " completed."); refresh() }} />}
    <RecordTabs tab={tab} select={key => navigate("account", id, key)} items={[
      { key: "overview", label: "Overview", content: <>
        <Facts values={[
          ["Account number", account.accountNumber], ["Status", <StatusBadge>{label(account.status)}</StatusBadge>],
          ["Type", label(account.type)], ["Product", account.productName + " · " + account.productCode],
          ["Currency", account.currency], ["Branch", account.branchId], ["Purpose", account.purpose],
          ["IBAN", account.iban], ["BIC", account.bic], ["Opened", <DateLabel value={account.openedAtUtc} />],
          ["Activated", <DateLabel value={account.activatedAtUtc} />], ["Closed", <DateLabel value={account.closedAtUtc} />],
          ["Daily limit", money(account.dailyTransactionLimit, account.currency)], ["Monthly limit", money(account.monthlyTransactionLimit, account.currency)],
        ]} />
        <RecordCopilot send={send} context={{ entityType: "Account", entityId: id }} />
        <Card className="detail"><h2>Balance projection</h2>
          {snapshot ? <Facts values={[
            ["Booked", money(snapshot.bookedBalance, snapshot.currency)], ["Available", money(snapshot.availableBalance, snapshot.currency)],
            ["Pending", money(snapshot.pendingAmount, snapshot.currency)], ["As of UTC", snapshot.asOfUtc],
            ["Source", snapshot.source === "AuthoritativeLedger" ? "Authoritative ledger projection"
              : snapshot.source === "Simulator" ? "Synthetic simulator projection" : "Unverified source " + snapshot.source],
            ["Ledger reference", snapshot.ledgerReference],
          ]} /> : <RequestState error={balance.denied ? "Balance unavailable." : balance.error}
            retry={balance.denied ? undefined : () => setBalanceRetry(value => value + 1)} />}
          {allows(profile, "banking-operator") && ["Active", "Pending", "Suspended"].includes(account.status) && !canClose(account, snapshot, now) &&
            <p className="muted">Closure requires a matching-currency, authoritative zero balance recorded within the last five minutes.</p>}
        </Card>
      </> },
      { key: "owners", label: "Ownership", content: account.owners.length ? <DataTable caption="Account ownership">
        <thead><tr>{["Customer", "Relationship", "From", "To"].map(column => <th scope="col" key={column}>{column}</th>)}</tr></thead>
        <tbody>{account.owners.map(owner => <tr key={owner.customerId + owner.fromUtc}>
          <td><RouteLink view="customer" id={owner.customerId} navigate={navigate}>Open customer</RouteLink></td><td>{label(owner.type)}</td>
          <td><DateLabel value={owner.fromUtc} /></td><td>{owner.toUtc ? <DateLabel value={owner.toUtc} /> : "Current"}</td>
        </tr>)}</tbody></DataTable> : <EmptyState>No ownership history.</EmptyState> },
      { key: "restrictions", label: "Restrictions", content: account.restrictions.length ? <DataTable caption="Account restrictions">
        <thead><tr>{["Type", "Status", "Reason", "Effective", "Expires", "Removed", "Actions"].map(column => <th scope="col" key={column}>{column}</th>)}</tr></thead>
        <tbody>{account.restrictions.map(entry => <tr key={entry.id}>
          <td>{entry.type}</td><td><StatusBadge>{entry.removedAtUtc ? "Removed" : activeRestriction(entry, now) ? "Active" : "Inactive"}</StatusBadge></td><td>{entry.reason}</td>
          <td><DateLabel value={entry.effectiveAtUtc} /></td><td><DateLabel value={entry.expiresAtUtc} /></td><td><DateLabel value={entry.removedAtUtc} /></td>
          <td>{!entry.removedAtUtc && account.status !== "Closed" && allows(profile, "compliance-officer") &&
            <Button onClick={() => setAction({ route: "restriction-removal", label: "Remove restriction", restrictionId: entry.id })}>Remove</Button>}</td>
        </tr>)}</tbody></DataTable> : <EmptyState>No restrictions recorded.</EmptyState> },
      { key: "transactions", label: "Transactions", content: <TransactionDirectory send={send} navigate={navigate} path={path + "/transactions"} /> },
      { key: "lifecycle", label: "Lifecycle history", content: <LifecycleHistory send={send} path={path} revision={revision} /> },
    ]} />
  </>
}
