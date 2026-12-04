import { useState } from "react"
import { RouteLink, type Navigate } from "../../app/Shell"
import type { Send } from "../../shared/api/api"
import { Directory } from "../../shared/banking/Directory"
import { Choices, Facts, SortFields } from "../../shared/banking/Fields"
import { RecordCopilot, RecordTabs } from "../../shared/banking/RecordView"
import { useRead } from "../../shared/hooks/useRead"
import { DateLabel, label, RequestState } from "../../shared/shared"
import { Button, DataTable, EmptyState, Notification, SearchInput, StatusBadge } from "../../shared/ui/components"
import { ComplianceDirectory } from "../compliance/Compliance"
import { CreditDirectory } from "../credit/Credit"
import { AccountDirectory } from "../accounts/Accounts"
import { allows, type Profile } from "../session/auth"
import { TransactionDirectory } from "../transactions/Transactions"
import { CreateCustomer, UpdateContact } from "./CustomerForms"
import type { Customer, CustomerReference, CustomerSummary } from "./contracts"

export function CustomerDirectory({ send, navigate, profile }: { send: Send; navigate: Navigate; profile: Profile }) {
  const [revision, setRevision] = useState(0)
  const [creating, setCreating] = useState(false)
  const [receipt, setReceipt] = useState("")
  const reference = useRead<CustomerReference>(send, "/reference-data/customers", revision)
  const canCreate = reference.data && reference.data.customerTypes.length > 0 && reference.data.countries.length > 0 &&
    reference.data.customerSegments.length > 0 && reference.data.employmentStatuses.length > 0
  return <>
    {allows(profile, "banking-operator") && <div className="banking-toolbar">
      <Button variant="primary" disabled={!canCreate} onClick={() => setCreating(true)}>Create customer</Button>
      {!canCreate && <span className="muted">{reference.error || (reference.data ? "Required customer reference values are unavailable." : "Loading customer reference data…")}</span>}
    </div>}
    {reference.error && <Button onClick={() => setRevision(value => value + 1)}>Retry reference data</Button>}
    {receipt && <Notification>Customer {receipt} created. Directory visibility depends on the customer read grant.</Notification>}
    {creating && reference.data && <CreateCustomer send={send} reference={reference.data} close={() => setCreating(false)} complete={customer => {
      setReceipt(customer.customerNumber || customer.id)
      setCreating(false)
      setRevision(value => value + 1)
    }} />}
    <Directory<CustomerSummary> send={send} path="/customers" title="Customers" revision={revision}
      columns={["Customer number", "Name", "Type", "Segment", "Status", "KYC"]}
      filters={query => <>
        <SearchInput label="Customer number, name, exact email or phone" name="search" defaultValue={query.get("search") ?? ""} maxLength={254} />
        {reference.data && <>
          <Choices label="Customer type" name="type" values={reference.data.customerTypes} initial={query.get("type")} />
          <Choices label="Segment" name="segment" values={reference.data.customerSegments} initial={query.get("segment")} />
          <Choices label="Lifecycle status" name="status" values={reference.data.customerStatuses} initial={query.get("status")} />
          <Choices label="KYC status" name="kycStatus" values={reference.data.kycStatuses} initial={query.get("kycStatus")} />
        </>}
        <SortFields values={["customerNumber", "name", "type", "segment", "status", "kycStatus"]} query={query} />
      </>}
      row={item => <>
        <td><RouteLink view="customer" id={item.id} navigate={navigate}>{item.customerNumber}</RouteLink></td>
        <td>{item.displayName}</td><td>{label(item.type)}</td><td>{label(item.segment)}</td>
        <td><StatusBadge>{label(item.status)}</StatusBadge></td><td><StatusBadge>{label(item.kycStatus)}</StatusBadge></td>
      </>} />
  </>
}

function Eligibility({ send, path }: { send: Send; path: string }) {
  const [revision, setRevision] = useState(0)
  const result = useRead<{ exists: boolean; eligible: boolean }>(send, path + "/eligibility", revision)
  return result.data ? <p>{!result.data.exists ? "Eligibility unavailable." : result.data.eligible ? "Eligible" : "Ineligible"}</p>
    : <RequestState error={result.error} retry={result.denied ? undefined : () => setRevision(value => value + 1)} />
}

export function CustomerDetails({ send, navigate, profile, id, tab }: {
  send: Send; navigate: Navigate; profile: Profile; id: string; tab: string | null
}) {
  const [revision, setRevision] = useState(0)
  const [editing, setEditing] = useState(false)
  const [receipt, setReceipt] = useState("")
  const path = "/customers/" + id
  const result = useRead<Customer>(send, id ? path : null, revision)
  function refresh() { setEditing(false); setRevision(value => value + 1) }
  if (!id) return <EmptyState>This record is unavailable.</EmptyState>
  if (!result.data) return <RequestState error={result.error} retry={result.denied ? undefined : refresh} />
  const item = result.data
  const profileFields = item.individual ?? item.corporate
  const name = item.individual ? item.individual.legalFirstName + " " + item.individual.legalLastName : item.corporate?.registeredBusinessName
  const items = [
    { key: "overview", label: "Overview", content: <>
      <Facts values={[
        ["Customer number", item.customerNumber], ["Name", name], ["Type", label(item.type)], ["Segment", label(item.segment)],
        ["Status", <StatusBadge>{label(item.status)}</StatusBadge>], ["KYC", <StatusBadge>{label(item.kycStatus)}</StatusBadge>],
        ["Created", <DateLabel value={item.createdAtUtc} />], ["Onboarding channel", item.onboardingChannel],
        ["Preferred language", item.language], ["Communication channel", item.communicationChannel],
      ]} />
      <RecordCopilot send={send} context={{ entityType: "Customer", entityId: id }} />
    </> },
    { key: "profile", label: item.individual ? "Personal information" : "Corporate information", content: profileFields
      ? <Facts values={Object.entries(profileFields).map(([key, value]) => [label(key), value])} /> : <EmptyState>Profile unavailable.</EmptyState> },
    { key: "contact", label: "Contact", content: <>
      <h2>Contact information</h2>
      {item.contacts.length ? <ul>{item.contacts.map(contact => <li key={contact.type + contact.value}>{label(contact.type)} · {contact.value} · {contact.verified ? "Verified" : "Unverified"}</li>)}</ul> : <p>No contacts recorded.</p>}
      {item.status !== "Closed" && allows(profile, "banking-operator") && <Button onClick={() => setEditing(true)}>Update contact</Button>}
      <h2 className="detail">Addresses</h2>
      {item.addresses.length ? <ul>{item.addresses.map(address => <li key={address.type + address.fromUtc}>
        {label(address.type)} · {[address.street, address.city, address.region, address.postalCode, address.country].filter(Boolean).join(", ")} · <DateLabel value={address.fromUtc} /> to {address.toUtc ? <DateLabel value={address.toUtc} /> : "current"}
      </li>)}</ul> : <p>No addresses recorded.</p>}
    </> },
    { key: "kyc", label: "KYC and risk", content: <>
      <Facts values={[["KYC status", label(item.kycStatus)], ["Tax residence", item.taxResidencyCountries.join(", ") || "Unavailable"],
        ["Additional nationalities", item.additionalNationalities.join(", ") || "None recorded"],
        ...Object.entries(item.financial).map(([key, value]): [string, string | null] => [label(key), value])]} />
      <h2>Identity documents</h2>
      {item.documents.length ? <DataTable caption="Identity documents"><thead><tr>
        {["Type", "Country", "Issued", "Expires", "Verified"].map(column => <th scope="col" key={column}>{column}</th>)}
      </tr></thead><tbody>{item.documents.map(document => <tr key={document.id}><td>{document.type}</td><td>{document.country}</td>
        <td>{document.issueDate}</td><td>{document.expiryDate}</td><td>{document.verified ? "Yes" : "No"}</td></tr>)}</tbody></DataTable> : <p>No documents recorded.</p>}
    </> },
    { key: "eligibility", label: "Eligibility", content: <Eligibility send={send} path={path} /> },
    { key: "accounts", label: "Accounts", content: <AccountDirectory send={send} navigate={navigate} profile={profile} customerId={id} /> },
    { key: "transactions", label: "Transactions", content: <TransactionDirectory send={send} navigate={navigate} path={path + "/transactions"} /> },
    { key: "credit", label: "Credit applications", content: <CreditDirectory send={send} navigate={navigate} profile={profile} customerId={id} /> },
  ]
  if (allows(profile, "compliance-officer")) items.push({ key: "compliance", label: "Compliance cases",
    content: <ComplianceDirectory send={send} navigate={navigate} profile={profile} customerId={id} /> })
  return <>
    {receipt && <Notification>{receipt}</Notification>}
    {editing && <UpdateContact send={send} customer={item} close={() => setEditing(false)} refresh={refresh}
      complete={() => { setReceipt("Customer contact updated."); refresh() }} />}
    <RecordTabs tab={tab} select={key => navigate("customer", id, key)} items={items} />
  </>
}
