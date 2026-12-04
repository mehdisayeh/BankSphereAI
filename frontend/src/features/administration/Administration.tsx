import { useRef, useState, type FormEvent, type ReactNode } from "react"
import { json, problem, read, uuid, type Page, type Send } from "../../shared/api/api"
import { ConfirmDialog, DataTable, Drawer, EmptyState, ForbiddenState } from "../../shared/ui/components"
import { DateLabel, PageControls, RequestState } from "../../shared/shared"
import { useRead } from "../../shared/hooks/useRead"

import { adminPath, type Capabilities } from "./capabilities"
export { adminPath, type Capabilities } from "./capabilities"
type User = { id: string; email: string | null; createdAtUtc: string; displayName: string; enabled: boolean; emailConfirmed: boolean; lockoutEndUtc: string | null }
type Details = { account: User; roles: string[]; permissions: string[]; canManage: boolean }
type Role = { name: string; permissions: string[] }
type Session = { id: string; clientId: string; createdAtUtc: string; lastUsedAtUtc: string; expiresAtUtc: string; revokedAtUtc: string | null }
type Audit = { id: string; caseId?: string; entityType?: string; actorId: string; entityId: string; action: string; occurredAtUtc: string; outcome: string; correlationId: string; previousState: string | null; resultingState: string | null }
const resources = ["Customers", "Accounts", "Transactions", "FraudCases", "CreditApplications", "ComplianceCases", "AiApprovals"]
type Grant = { resource: string; resourceId: string; write: boolean }
const grantMode = (grant: Grant) => grant.write ? "write" : "read"
const grantKey = (grant: Grant) => [grant.resource, grant.resourceId, grantMode(grant)].join("/")
type Change = { label: string; path: string; options: RequestInit; subject: string; invalidatesSessions: boolean }

function query(form: HTMLFormElement) {
  const params = new URLSearchParams()
  for (const [name, value] of new FormData(form)) if (typeof value === "string" && value.trim()) params.set(name, value.trim())
  return params
}

function Directory<T>({ send, path, filters, revision, children, retry, empty = "No matching records.", source }: {
  send: Send; path: string; filters: URLSearchParams; revision: number; children: (rows: T[]) => ReactNode; retry: () => void; empty?: string; source?: string
}) {
  const [offset, setOffset] = useState(0)
  const params = new URLSearchParams(filters)
  params.set("offset", String(offset))
  const result = useRead<Page<T>>(send, path + "?" + params, revision)
  if (source && result.status === 403) return <ForbiddenState>Your permissions do not allow access to {source}.</ForbiddenState>
  if (source && (result.status === 404 || result.status === 405 || result.status === 501))
    return <EmptyState>{source} is unavailable through the Gateway.</EmptyState>
  if (!result.data) return <RequestState error={result.error} retry={retry} />
  return <>
    {result.data.items.length ? children(result.data.items) : <EmptyState>{empty}</EmptyState>}
    <PageControls offset={offset} next={result.data.nextOffset} move={setOffset} />
  </>
}

export function Administration({ send, capabilities, initialView, onNavigate }: {
  send: Send; capabilities: Capabilities; initialView?: string; onNavigate?: (view: string) => void
}) {
  const directoryAllowed = capabilities.accounts || capabilities.roles || capabilities.resources
  const allowed: Record<string, boolean> = { users: directoryAllowed, roles: capabilities.roles, resources: capabilities.resources, audit: capabilities.audit }
  const enabled = Object.values(allowed).some(Boolean)
  const [localView, setView] = useState(initialView ?? (capabilities.audit ? "audit" : capabilities.resources ? "resources" : "users"))
  const view = onNavigate && initialView ? initialView : localView
  const permitted = Object.hasOwn(allowed, view) && allowed[view]
  const showUsers = permitted && (view === "users" || view === "resources" || view === "roles")
  const [user, setUser] = useState("")
  const [filters, setFilters] = useState(new URLSearchParams())
  const [search, setSearch] = useState(0)
  const [revision, setRevision] = useState(0)
  const [change, setChange] = useState<Change | null>(null)
  const [submitting, setSubmitting] = useState(false)
  const [error, setError] = useState("")
  const [notice, setNotice] = useState("")
  const inFlight = useRef(false)
  const feedback = useRef<HTMLDivElement>(null)
  const [mode, setMode] = useState("")
  const [resource, setResource] = useState(resources[0])
  const refresh = () => setRevision(value => value + 1)
  const userPath = adminPath + "/users/" + user
  const details = useRead<Details>(send, user && showUsers ? userPath : null, revision)
  const roles = useRead<Role[]>(send, permitted && capabilities.roles && view !== "audit" ? adminPath + "/roles" : null, revision)
  const grants = useRead<Grant[]>(send, user && permitted && view === "resources" ? userPath + "/grants" : null, revision)
  function changeGrant(grant: Grant, assigned: boolean) {
    propose((assigned ? "Grant " : "Revoke ") + grantMode(grant) + " access to " + grant.resource + " " + grant.resourceId,
      "/grants/" + grantKey(grant), json(assigned ? "PUT" : "DELETE"))
  }
  function filter(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const values = query(event.currentTarget)
    setFilters(values)
    setSearch(value => value + 1)
    setUser("")
    setChange(null)
    setError("")
    setNotice("")
    refresh()
  }
  function select(next: string) {
    if (onNavigate && next !== view) {
      onNavigate(next)
      return
    }
    setView(next)
    setFilters(new URLSearchParams())
    setUser("")
    setChange(null)
    setError("")
    setNotice("")
  }
  function propose(label: string, suffix: string, options: RequestInit) {
    if (!details.data?.canManage || inFlight.current) return
    const account = details.data.account
    setError("")
    setNotice("")
    setChange({
      label, path: userPath + suffix, options,
      subject: [account.displayName, account.email, account.id].filter(Boolean).join(" · "),
      invalidatesSessions: !suffix.startsWith("/sessions/"),
    })
  }
  async function confirm() {
    if (!change || inFlight.current) return
    inFlight.current = true
    setSubmitting(true)
    try {
      await read<void>(send, change.path, change.options)
      setNotice(change.invalidatesSessions
        ? "Change saved. Changes to account status, lockout, roles or grants invalidate the affected user's existing sessions."
        : "Selected session revoked.")
    } catch (failure) {
      setError(problem(failure))
    } finally {
      setChange(null)
      refresh()
      inFlight.current = false
      setSubmitting(false)
      requestAnimationFrame(() => feedback.current?.focus())
    }
  }
  const account = details.data?.account
  if (!enabled) return <ForbiddenState>Administration is unavailable for this deployment or session.</ForbiddenState>
  if (!permitted) return <ForbiddenState>This workspace requires a dedicated administrative duty.</ForbiddenState>
  return <section className="panel" aria-label="Administration">
    <p>Administrative duty {capabilities.accounts ? "Accounts" : capabilities.roles ? "Roles" : capabilities.resources ? "Resources" : "Audit"}</p>
    <div className="paging">
      {(capabilities.accounts || capabilities.roles || capabilities.resources) && <button aria-pressed={view === "users"} disabled={submitting} onClick={() => select("users")}>Users</button>}
      {capabilities.roles && <button aria-pressed={view === "roles"} disabled={submitting} onClick={() => select("roles")}>Roles and permissions</button>}
      {capabilities.resources && <button aria-pressed={view === "resources"} disabled={submitting} onClick={() => select("resources")}>Resource access</button>}
      {capabilities.audit && <button aria-pressed={view === "audit"} disabled={submitting} onClick={() => select("audit")}>Audit logs</button>}
    </div>
    <div ref={feedback} tabIndex={-1}>
      {notice && <p role="status">{notice}</p>}
      {error && <p className="notice" role="alert">{error}</p>}
    </div>
    {view === "roles" && <section aria-label="Banking role directory">
      <h2>Banking roles</h2>
      {roles.data ? roles.data.map(role => <details key={role.name}><summary>{role.name}</summary>
        <p>Permissions {role.permissions.join(", ") || "None"}</p></details>) : <RequestState error={roles.error} retry={refresh} />}
    </section>}
    {showUsers && <>
      <form className="filters" onSubmit={filter}>
        <label>Search users<input name="search" maxLength={256} /></label>
        <label>Account status<select name="enabled"><option value="">All</option><option value="true">Enabled</option><option value="false">Disabled</option></select></label>
        <label>Email confirmation<select name="confirmed"><option value="">All</option><option value="true">Confirmed</option><option value="false">Pending</option></select></label>
        <label>Sort<select name="sort"><option value="email">Email ascending</option><option value="email-desc">Email descending</option><option value="newest">Newest first</option></select></label>
        <button disabled={submitting}>Search</button>
      </form>
      <Directory<User> key={view + search} send={send} path={adminPath + "/users"} filters={filters} revision={revision} retry={refresh}>
        {rows => <DataTable caption="User directory">
          <thead><tr><th scope="col">User</th><th scope="col">Email</th><th scope="col">Account status</th></tr></thead>
          <tbody>{rows.map(row => <tr key={row.id}>
            <td><button disabled={submitting} onClick={() => { setUser(row.id); setChange(null); setError(""); setNotice("") }}>
              {row.displayName || row.id}
            </button></td>
            <td>{row.email ?? "No email address"}</td>
            <td>{row.enabled ? "Enabled" : "Disabled"}</td>
          </tr>)}</tbody>
        </DataTable>}
      </Directory>
      {user && (!account || !details.data ? <RequestState error={details.error} retry={refresh} /> : <section aria-label="Selected user">
        <h2>{account.displayName}</h2>
        <p>{account.email ?? "No email address"} · {account.enabled ? "Enabled" : "Disabled"} · Email {account.emailConfirmed ? "confirmed" : "pending"}</p>
        <p>User ID {account.id} · Created <DateLabel value={account.createdAtUtc} /></p>
        {!details.data.canManage && <p>Protected account. Administrative changes are unavailable.</p>}
        {!account.emailConfirmed && <p>Email confirmation is required for activation and new assignments.</p>}
        {account.lockoutEndUtc && <p>Lockout end <DateLabel value={account.lockoutEndUtc} /></p>}
        <p>Roles {details.data.roles.join(", ") || "None"}</p>
        <p>Permissions {details.data.permissions.join(", ") || "None"}</p>
        {details.data.canManage && capabilities.accounts && <div className="paging">
          <button disabled={submitting || (!account.enabled && !account.emailConfirmed)} onClick={() => propose(account.enabled ? "Deactivate account" : "Activate account", "/enabled", json("PUT", { enabled: !account.enabled }))}>{account.enabled ? "Deactivate" : "Activate"}</button>
          <button disabled={submitting} onClick={() => propose("Lock account", "/lockout", json("PUT", { locked: true }))}>Lock</button>
          <button disabled={submitting} onClick={() => propose("Clear account lockout", "/lockout", json("PUT", { locked: false }))}>Unlock</button>
        </div>}
        {details.data.canManage && capabilities.roles && (roles.data ? <ul aria-label="Role assignments">
          {roles.data.map(role => {
            const assigned = details.data!.roles.includes(role.name)
            const label = (assigned ? "Revoke " : "Assign ") + role.name
            return <li key={role.name}><button disabled={submitting || (!assigned && (!account.enabled || !account.emailConfirmed))}
              onClick={() => propose(label, "/roles/" + encodeURIComponent(role.name), json(assigned ? "DELETE" : "PUT"))}>{label}</button></li>
          })}
        </ul> : <RequestState error={roles.error} retry={refresh} />)}
        {capabilities.accounts && <section><h3>Sessions</h3>
          <Directory<Session> key={user} send={send} path={userPath + "/sessions"} filters={new URLSearchParams()} revision={revision} retry={refresh}>
            {rows => <ul>{rows.map(session => <li key={session.id}>
              <strong>{session.clientId}</strong> <span>Session {session.id}</span>
              <div>Created <DateLabel value={session.createdAtUtc} /> | Last used <DateLabel value={session.lastUsedAtUtc} />
                {" | "}Expires <DateLabel value={session.expiresAtUtc} /></div>
              {session.revokedAtUtc ? <>Revoked <DateLabel value={session.revokedAtUtc} /></> :
                Date.parse(session.expiresAtUtc) <= Date.now() ? "Expired" : <>Active{" "}
                {details.data!.canManage && <button disabled={submitting} onClick={() => propose("Revoke session " + session.id + " (" + session.clientId + ")", "/sessions/" + encodeURIComponent(session.id), json("DELETE"))}>Revoke session</button>}</>}
            </li>)}</ul>}
          </Directory>
        </section>}
        {view === "resources" && <section aria-label="Resource access">
          <h3>Managed grants</h3>
          <p>Current access also depends on deployment approval and the banking resource policy.</p>
          {!grants.data ? <RequestState error={grants.error} retry={refresh} /> : grants.data.length ?
            <ul>{grants.data.map(grant => <li key={grantKey(grant)}>{grant.resource} · {grant.resourceId} · {grantMode(grant)}{" "}
              {details.data!.canManage && <button disabled={submitting} onClick={() => changeGrant(grant, false)}>Revoke {grantMode(grant)}</button>}
            </li>)}</ul> : <p>No managed grants.</p>}
          {details.data.canManage && account.enabled && account.emailConfirmed && <>
            <h3>Find approved resources</h3>
            <label>Resource type<select value={resource} onChange={event => setResource(event.target.value)}>{resources.map(kind =>
              <option key={kind}>{kind}</option>)}</select></label>
            <label>Access mode<select value={mode} onChange={event => setMode(event.target.value)}>
              <option value="">All approved modes</option><option value="false">Read</option><option value="true">Write</option>
            </select></label>
            <Directory<Grant> key={resource + mode} send={send} path={adminPath + "/resource-catalog"}
              filters={new URLSearchParams(mode ? { resource, write: mode } : { resource })} revision={revision} retry={refresh} source="The resource catalog"
              empty="No catalog entries are available for this resource type and access mode.">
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
    {view === "audit" && <AuditLog send={send} domains={["identity"]} />}
    {change && <ConfirmDialog title="Confirm administrative action" busy={submitting}
      confirm={() => void confirm()} close={() => { if (!inFlight.current) setChange(null) }}>
      <p>{change.label} for {change.subject}?</p>
      <p>{change.invalidatesSessions ? "This change invalidates the affected user's existing sessions." : "This revokes only the selected session."}</p>
    </ConfirmDialog>}
  </section>
}


const auditSources: Record<string, { label: string; entityType: string; route?: string }> = {
  identity: { label: "Identity administration", entityType: "user" },
  customers: { label: "Customers", entityType: "customer", route: "customer" },
  accounts: { label: "Accounts", entityType: "account", route: "account" },
  transactions: { label: "Transactions", entityType: "transaction", route: "transaction" },
  fraud: { label: "Fraud investigations", entityType: "fraud-case", route: "fraud-case" },
  credit: { label: "Credit assessment", entityType: "credit-application", route: "credit-application" },
  compliance: { label: "Compliance", entityType: "compliance-case", route: "compliance-case" },
  "ai-approvals": { label: "AI approvals", entityType: "approval", route: "approvals" },
  knowledge: { label: "Knowledge Base lifecycle", entityType: "knowledge-document", route: "knowledge" },
}

export function AuditLog({ send, domains, openResource, canOpen }: {
  send: Send; domains: string[]; openResource?: (view: string, id: string) => void; canOpen?: (view: string) => boolean
}) {
  const sources = domains.filter(domain => Object.hasOwn(auditSources, domain))
  const [selected, setSelected] = useState(sources[0])
  const domain = sources.includes(selected) ? selected : sources[0]
  return <section aria-label="Audit logs">
    <p>Business audit records from committed operations. Technical application logs are managed separately.</p>
    {sources.length > 1 && <label>Audit source<select value={domain} onChange={event => setSelected(event.target.value)}>{sources.map(value =>
      <option value={value} key={value}>{auditSources[value].label}</option>)}</select></label>}
    {domain ? <AuditSource key={domain} domain={domain} send={send} openResource={openResource} canOpen={canOpen} /> :
      <ForbiddenState>No audit sources are available for this session.</ForbiddenState>}
  </section>
}

function AuditSource({ send, domain, openResource, canOpen }: {
  send: Send; domain: string; openResource?: (view: string, id: string) => void; canOpen?: (view: string) => boolean
}) {
  const [filters, setFilters] = useState(new URLSearchParams())
  const [applied, setApplied] = useState(0)
  const [revision, setRevision] = useState(0)
  const [audit, setAudit] = useState<Audit | null>(null)
  const [error, setError] = useState("")
  const [copy, setCopy] = useState("")
  const refresh = () => setRevision(value => value + 1)
  const source = auditSources[domain]
  const identity = domain === "identity"
  const restricted = domain === "ai-approvals" || domain === "knowledge"
  const path = identity ? adminPath + "/audit" : domain === "knowledge" ? "/api/knowledge/audit" : "/operations/audit/" + domain

  function filter(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const values = query(event.currentTarget)
    const entity = values.get("entity")
    const actor = values.get("actor")
    if ((entity && !uuid.test(entity)) || (identity && actor && !uuid.test(actor))) {
      setError("Enter a valid UUID for the entity and for the Identity actor.")
      return
    }
    for (const name of ["from", "to"]) {
      const value = values.get(name)
      if (value) {
        const timestamp = Date.parse(value)
        if (!Number.isFinite(timestamp)) {
          setError("Enter a valid date and time.")
          return
        }
        values.set(name, new Date(timestamp).toISOString())
      }
    }
    const from = values.get("from")
    const to = values.get("to")
    if (from && to && from > to) {
      setError("The start time must be on or before the end time.")
      return
    }
    setError("")
    setFilters(values)
    setAudit(null)
    setApplied(value => value + 1)
  }

  async function copyCorrelation(value: string) {
    try {
      await navigator.clipboard.writeText(value)
      setCopy("Correlation ID copied.")
    } catch {
      setCopy("Copy is unavailable. Select the correlation ID to copy it manually.")
    }
  }

  return <>
    <h2>{source.label}</h2>
    <p>Newest first</p>
    <form className="filters" onSubmit={filter}>
      <label>Actor ID<input name="actor" maxLength={identity ? 36 : restricted ? 256 : 100} /></label>
      <label>{identity ? "User ID" : "Entity ID"}<input name="entity" maxLength={36} /></label>
      <label>Action<input name="action" maxLength={identity || restricted ? 80 : 200} /></label>
      <label>Outcome{restricted ?
        <select name="outcome"><option value="">All</option><option value="succeeded">Succeeded</option></select> :
        <input name="outcome" maxLength={20} />}</label>
      <label>From<input type="datetime-local" name="from" /></label><label>To<input type="datetime-local" name="to" /></label>
      <label>Correlation ID<input name="correlation" maxLength={128} /></label><button>Apply filters</button>
    </form>
    {error && <p role="alert">{error}</p>}
    <Directory<Audit> key={applied} send={send} path={path} filters={filters} revision={revision} retry={refresh} source={source.label}
      empty="No audit records are visible for these filters.">
      {rows => <DataTable caption="Audit records"><thead><tr>{["Actor", "Action", "Entity", "Timestamp", "Outcome", "Details"].map(column =>
        <th key={column} scope="col">{column}</th>)}</tr></thead>
        <tbody>{rows.map(row => <tr key={row.id}><td>{row.actorId}</td><td>{row.action}</td><td>{row.entityId}</td>
          <td><DateLabel value={row.occurredAtUtc} /></td><td>{row.outcome}</td><td><button onClick={() => { setAudit(row); setCopy("") }}>View details</button></td></tr>)}</tbody>
      </DataTable>}
    </Directory>
    {audit && <Drawer title="Audit details" close={() => setAudit(null)}>
      <h3>{audit.action}</h3>
      <dl>
        <dt>Authenticated actor ID</dt><dd>{audit.actorId}</dd>
        <dt>Entity ({audit.entityType ?? source.entityType})</dt><dd>{audit.entityId}</dd>
        {audit.caseId && <><dt>Investigation case ID</dt><dd>{audit.caseId}</dd></>}
        <dt>Timestamp</dt><dd><DateLabel value={audit.occurredAtUtc} /></dd>
        <dt>Outcome</dt><dd>{audit.outcome}</dd>
        <dt>Correlation ID</dt><dd>{audit.correlationId || "Unavailable"}</dd>
        <dt>Previous state</dt><dd>{audit.previousState ?? "None recorded"}</dd>
        <dt>Resulting state</dt><dd>{audit.resultingState ?? "None recorded"}</dd>
      </dl>
      {audit.correlationId && <button onClick={() => void copyCorrelation(audit.correlationId)}>Copy correlation ID</button>}
      {copy && <p role="status">{copy}</p>}
      {openResource && source.route && canOpen?.(source.route) && uuid.test(audit.entityId) &&
        <button onClick={() => openResource(source.route!, audit.entityId)}>Open related resource</button>}
      {openResource && domain === "ai-approvals" && canOpen?.("investigations") && audit.caseId && uuid.test(audit.caseId) &&
        <button onClick={() => openResource("investigations", audit.caseId!)}>Open investigation</button>}
    </Drawer>}
  </>
}
