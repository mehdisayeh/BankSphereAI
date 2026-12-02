import { useState, type FormEvent, type ReactNode } from "react"
import { json, problem, read, type Page, type Send } from "./api"
import { DateLabel, PageControls, RequestState, useRead } from "./shared"

export const adminPath = "/identity/administration"
export type Capabilities = { accounts: boolean; roles: boolean; audit: boolean; resources: boolean }
type User = { id: string; email: string; displayName: string; enabled: boolean; emailConfirmed: boolean; lockoutEndUtc: string | null }
type Details = { account: User; roles: string[]; permissions: string[]; canManage: boolean }
type Role = { name: string; permissions: string[] }
type Session = { id: string; clientId: string; lastUsedAtUtc: string; expiresAtUtc: string; revokedAtUtc: string | null }
type Audit = { id: string; caseId?: string; actorId: string; entityId: string; action: string; occurredAtUtc: string; outcome: string; correlationId: string; previousState: string | null; resultingState: string | null }
const resources = ["Customers", "Accounts", "Transactions", "FraudCases", "CreditApplications", "ComplianceCases", "AiApprovals"]
type Grant = { resource: string; resourceId: string; write: boolean }
const grantMode = (grant: Grant) => grant.write ? "write" : "read"
const grantKey = (grant: Grant) => [grant.resource, grant.resourceId, grantMode(grant)].join("/")
type Change = { label: string; path: string; options: RequestInit }

function query(form: HTMLFormElement) {
  const params = new URLSearchParams()
  for (const [name, value] of new FormData(form)) if (typeof value === "string" && value.trim()) params.set(name, value.trim())
  return params
}

function Directory<T>({ send, path, filters, revision, children, retry }: {
  send: Send; path: string; filters: URLSearchParams; revision: number; children: (rows: T[]) => ReactNode; retry: () => void
}) {
  const [offset, setOffset] = useState(0)
  const params = new URLSearchParams(filters)
  params.set("offset", String(offset))
  const result = useRead<Page<T>>(send, path + "?" + params, revision)
  if (!result.data) return <RequestState error={result.error} retry={retry} />
  return <>
    {result.data.items.length ? children(result.data.items) : <p>No matching records.</p>}
    <PageControls offset={offset} next={result.data.nextOffset} move={setOffset} />
  </>
}

export function Administration({ send, capabilities }: { send: Send; capabilities: Capabilities }) {
  const [view, setView] = useState(capabilities.audit ? "audit" : capabilities.resources ? "resources" : "users")
  const [user, setUser] = useState("")
  const [filters, setFilters] = useState(new URLSearchParams())
  const [revision, setRevision] = useState(0)
  const [change, setChange] = useState<Change | null>(null)
  const [submitting, setSubmitting] = useState(false)
  const [error, setError] = useState("")
  const [resource, setResource] = useState(resources[0])
  const refresh = () => setRevision(value => value + 1)
  const userPath = adminPath + "/users/" + user
  const details = useRead<Details>(send, user && (view === "users" || view === "resources") ? userPath : null, revision)
  const roles = useRead<Role[]>(send, capabilities.roles && view !== "audit" ? adminPath + "/roles" : null, revision)
  const grants = useRead<Grant[]>(send, user && view === "resources" ? userPath + "/grants" : null, revision)
  function changeGrant(grant: Grant, assigned: boolean) {
    propose((assigned ? "Grant " : "Revoke ") + grantMode(grant) + " access to " + grant.resourceId,
      "/grants/" + grantKey(grant), json(assigned ? "PUT" : "DELETE"))
  }
  function filter(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const values = query(event.currentTarget)
    setFilters(values)
    setUser("")
    setChange(null)
    refresh()
  }
  function select(next: string) {
    setView(next); setFilters(new URLSearchParams()); setUser(""); setChange(null); setError("")
  }
  function propose(label: string, suffix: string, options: RequestInit) {
    setError("")
    setChange({ label, path: userPath + suffix, options })
  }
  async function confirm() {
    if (!change || submitting) return
    setSubmitting(true)
    try { await read<void>(send, change.path, change.options); setChange(null); refresh() }
    catch (failure) { setError(problem(failure)); setChange(null); refresh() }
    finally { setSubmitting(false) }
  }
  const account = details.data?.account
  return <section className="panel" aria-label="Administration">
    <div className="paging">
      {(capabilities.accounts || capabilities.roles || capabilities.resources) && <button aria-pressed={view === "users"} disabled={submitting} onClick={() => select("users")}>Users</button>}
      {capabilities.roles && <button aria-pressed={view === "roles"} disabled={submitting} onClick={() => select("roles")}>Roles and permissions</button>}
      {capabilities.resources && <button aria-pressed={view === "resources"} disabled={submitting} onClick={() => select("resources")}>Resource access</button>}
      {capabilities.audit && <button aria-pressed={view === "audit"} disabled={submitting} onClick={() => select("audit")}>Audit logs</button>}
    </div>
    {(view === "users" || view === "resources") && <>
      <form onSubmit={filter}>
        <label>Search users<input name="search" maxLength={256} /></label>
        <label>Account status<select name="enabled"><option value="">All</option><option value="true">Enabled</option><option value="false">Disabled</option></select></label>
        <label>Email confirmation<select name="confirmed"><option value="">All</option><option value="true">Confirmed</option><option value="false">Pending</option></select></label>
        <label>Sort<select name="sort"><option value="email">Email ascending</option><option value="email-desc">Email descending</option><option value="newest">Newest first</option></select></label>
        <button disabled={submitting}>Search</button>
      </form>
      <Directory<User> key={filters.toString()} send={send} path={adminPath + "/users"} filters={filters} revision={revision} retry={refresh}>
        {rows => <ul>{rows.map(row => <li key={row.id}><button disabled={submitting} onClick={() => { setUser(row.id); setChange(null); setError("") }}>
          {row.displayName} · {row.email} · {row.enabled ? "Enabled" : "Disabled"}
        </button></li>)}</ul>}
      </Directory>
      {user && (!account || !details.data ? <RequestState error={details.error} retry={refresh} /> : <section aria-label="Selected user">
        <h2>{account.displayName}</h2>
        <p>{account.email} · {account.enabled ? "Enabled" : "Disabled"} · Email {account.emailConfirmed ? "confirmed" : "pending"}</p>
        {account.lockoutEndUtc && <p>Lockout end <DateLabel value={account.lockoutEndUtc} /></p>}
        <p>Roles {details.data.roles.join(", ") || "None"}</p>
        <p>Permissions {details.data.permissions.join(", ") || "None"}</p>
        {details.data.canManage && capabilities.accounts && <div className="paging">
          <button disabled={submitting || (!account.enabled && !account.emailConfirmed)} onClick={() => propose(account.enabled ? "Deactivate account" : "Activate account", "/enabled", json("PUT", { enabled: !account.enabled }))}>{account.enabled ? "Deactivate" : "Activate"}</button>
          <button disabled={submitting} onClick={() => propose("Lock account", "/lockout", json("PUT", { locked: true }))}>Lock</button>
          <button disabled={submitting} onClick={() => propose("Clear account lockout", "/lockout", json("PUT", { locked: false }))}>Unlock</button>
        </div>}
        {details.data.canManage && capabilities.roles && (roles.data ? <ul>
          {roles.data.map(role => {
            const assigned = details.data!.roles.includes(role.name)
            const label = (assigned ? "Revoke " : "Assign ") + role.name
            return <li key={role.name}><button disabled={submitting || (!assigned && (!account.enabled || !account.emailConfirmed))}
              onClick={() => propose(label, "/roles/" + encodeURIComponent(role.name), json(assigned ? "DELETE" : "PUT"))}>{label}</button></li>
          })}
        </ul> : <RequestState error={roles.error} retry={refresh} />)}
        {capabilities.accounts && <section><h3>Sessions</h3>
          <Directory<Session> key={user} send={send} path={userPath + "/sessions"} filters={new URLSearchParams()} revision={revision} retry={refresh}>
            {rows => <ul>{rows.map(session => <li key={session.id}>{session.clientId} · Last used <DateLabel value={session.lastUsedAtUtc} />{" "}
              {session.revokedAtUtc ? "Revoked" : new Date(session.expiresAtUtc).getTime() <= Date.now() ? "Expired" : details.data!.canManage &&
                <button disabled={submitting} onClick={() => propose("Revoke session for " + session.clientId, "/sessions/" + encodeURIComponent(session.id), json("DELETE"))}>Revoke session</button>}
            </li>)}</ul>}
          </Directory>
        </section>}
        {view === "resources" && <section aria-label="Resource access">
          <h3>Current grants</h3>
          {!grants.data ? <RequestState error={grants.error} retry={refresh} /> : grants.data.length ?
            <ul>{grants.data.map(grant => <li key={grantKey(grant)}>{grant.resource} · {grant.resourceId} · {grantMode(grant)}{" "}
              {details.data!.canManage && <button disabled={submitting} onClick={() => changeGrant(grant, false)}>Revoke {grantMode(grant)}</button>}
            </li>)}</ul> : <p>No managed grants.</p>}
          {details.data.canManage && account.enabled && account.emailConfirmed && <>
            <h3>Approved resources</h3>
            <label>Resource type<select value={resource} onChange={event => setResource(event.target.value)}>{resources.map(kind =>
              <option key={kind}>{kind}</option>)}</select></label>
            <Directory<Grant> key={resource} send={send} path={adminPath + "/resource-catalog"}
              filters={new URLSearchParams({ resource })} revision={revision} retry={refresh}>
              {rows => <ul>{rows.map(grant => <li key={grantKey(grant)}>{grant.resourceId}{" "}
                <button disabled={submitting || !grants.data || grants.data.some(item => grantKey(item) === grantKey(grant))}
                  onClick={() => changeGrant(grant, true)}>Grant {grantMode(grant)}</button>
              </li>)}</ul>}
            </Directory>
          </>}
          <h3>Grant history</h3>
          <Directory<Audit> key={user} send={send} path={userPath + "/grant-history"} filters={new URLSearchParams()} revision={revision} retry={refresh}>
            {rows => <ul>{rows.map(item => <li key={item.id}><DateLabel value={item.occurredAtUtc} /> · {item.action} · {item.resultingState ?? item.previousState} · {item.actorId}</li>)}</ul>}
          </Directory>
        </section>}
      </section>)}
    </>}
    {view === "roles" && (roles.data ? <ul>{roles.data.map(role => <li key={role.name}><strong>{role.name}</strong> · {role.permissions.join(", ") || "No permissions"}</li>)}</ul> : <RequestState error={roles.error} retry={refresh} />)}
    {view === "audit" && <AuditLog send={send} domains={["identity"]} />}
    {change && <section aria-label="Confirm administrative action" className="notice">
      <p>{change.label} for {account?.email}?</p>
      <button disabled={submitting} onClick={() => void confirm()}>{submitting ? "Submitting..." : "Confirm"}</button>{" "}
      <button disabled={submitting} onClick={() => setChange(null)}>Cancel</button>
    </section>}
    {error && <p className="notice" role="alert">{error}</p>}
  </section>
}


const auditDomains: Record<string, string> = {
  identity: "Identity", customers: "Customers", accounts: "Accounts",
  fraud: "Fraud investigations", "ai-approvals": "AI approvals", credit: "Credit assessment", compliance: "Compliance",
}

export function AuditLog({ send, domains, openCase }: {
  send: Send; domains: string[]; openCase?: (id: string) => void
}) {
  const [domain, setDomain] = useState(domains[0])
  const [filters, setFilters] = useState(new URLSearchParams())
  const [revision, setRevision] = useState(0)
  const [audit, setAudit] = useState<Audit | null>(null)
  const refresh = () => setRevision(value => value + 1)
  const path = domain === "identity" ? adminPath + "/audit" : "/operations/audit/" + domain
  function filter(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const values = query(event.currentTarget)
    for (const name of ["from", "to"]) {
      const value = values.get(name)
      if (value) values.set(name, new Date(value).toISOString())
    }
    const selected = values.get("domain")
    if (selected && domains.includes(selected)) setDomain(selected)
    setFilters(values)
    setAudit(null)
    refresh()
  }
  return <section aria-label="Audit logs">
    <form onSubmit={filter}>
      {domains.length > 1 && <label>Business domain<select name="domain" defaultValue={domain}>{domains.map(value =>
        <option value={value} key={value}>{auditDomains[value]}</option>)}</select></label>}
      <label>Actor ID<input name="actor" /></label><label>Entity ID<input name="entity" /></label>
      <label>Entity type<input name="entityType" maxLength={40} /></label>
      <label>Action<input name="action" maxLength={domain === "identity" ? 80 : 200} /></label>
      <label>Outcome<input name="outcome" maxLength={20} /></label>
      <label>From<input type="datetime-local" name="from" /></label><label>To<input type="datetime-local" name="to" /></label>
      <label>Correlation ID<input name="correlation" maxLength={128} /></label><button>Apply filters</button>
    </form>
    <Directory<Audit> key={domain + filters.toString()} send={send} path={path} filters={filters} revision={revision} retry={refresh}>
      {rows => <div style={{ overflowX: "auto" }}><table><thead><tr>{["Actor", "Action", "Entity", "Timestamp", "Outcome", "Details"].map(column =>
        <th key={column} scope="col">{column}</th>)}</tr></thead>
        <tbody>{rows.map(row => <tr key={row.id}><td>{row.actorId}</td><td>{row.action}</td><td>{row.entityId}</td>
          <td><DateLabel value={row.occurredAtUtc} /></td><td>{row.outcome}</td><td><button onClick={() => setAudit(row)}>View details</button></td></tr>)}</tbody>
      </table></div>}
    </Directory>
    {audit && <aside className="notice" aria-label="Audit details">
      <h2>{audit.action}</h2>
      <dl><dt>Correlation ID</dt><dd>{audit.correlationId}</dd><dt>Previous state</dt><dd>{audit.previousState ?? "None recorded"}</dd>
        <dt>Resulting state</dt><dd>{audit.resultingState ?? "None recorded"}</dd></dl>
      {(domain === "fraud" || audit.caseId) && openCase && <button onClick={() => openCase(audit.caseId ?? audit.entityId)}>Open investigation</button>}{" "}
      <button onClick={() => setAudit(null)}>Close details</button>
    </aside>}
  </section>
}
