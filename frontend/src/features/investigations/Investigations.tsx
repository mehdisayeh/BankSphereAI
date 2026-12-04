import { useEffect, useRef, useState, type FormEvent } from "react"
import { ApiError, json, problem, read, uuid, type Page, type Send } from "../../shared/api/api"
import { executionPath, executionsPath, states, type Details, type Execution, type Progress } from "./contracts"
import { observe, type Observation } from "./observe"
import { RouteLink } from "../../app/Shell"
import { AdvisoryReport, AuthorizedEvidence, WorkflowStages } from "./ExecutionPanels"
import { ConfirmDialog, DataTable } from "../../shared/ui/components"
import { DateLabel, label, PageControls, RequestState } from "../../shared/shared"
import { useRead } from "../../shared/hooks/useRead"

const eventLabels: Record<string, string> = {
  "workflow.started": "Workflow started", "workflow.resumed": "Workflow resumed",
  "stage.started": "Stage started", "stage.completed": "Stage completed",
  "tool.started": "Tool started", "tool.completed": "Tool completed",
  "evidence.collected": "Evidence collected", "approval.required": "Human approval required",
  "workflow.completed": "Workflow completed", "workflow.rejected": "Workflow rejected",
  "workflow.evidence_requested": "More evidence requested", "workflow.failed": "Workflow failed",
  "workflow.cancelled": "Workflow cancelled"
}

type Filters = { caseId: string; state: string; from: string; to: string }
const empty: Filters = { caseId: "", state: "", from: "", to: "" }
const utc = (date: string) => new Date(date + "T00:00:00Z").toISOString()

export function Investigations({ send, caseScope, openCase, initialExecution = "", allowStart = Boolean(caseScope) }: {
  send: Send; caseScope: string; openCase: (id: string) => void; initialExecution?: string; allowStart?: boolean
}) {
  const [filters, setFilters] = useState(empty)
  const [offset, setOffset] = useState(0)
  const [version, setVersion] = useState(0)
  const [selected, select] = useState<{ executionId: string; caseId: string } | null>(
    initialExecution && caseScope ? { executionId: initialExecution, caseId: caseScope } : null)
  const [search, setSearch] = useState("")
  const [confirmStart, setConfirmStart] = useState(false)
  const [starting, setStarting] = useState(false)
  const [startIssue, setStartIssue] = useState("")
  const [startNotice, setStartNotice] = useState("")
  const startPending = useRef(false)
  const [error, setError] = useState("")
  const query = new URLSearchParams({ offset: String(offset) })
  if (!caseScope && filters.caseId) query.set("caseId", filters.caseId)
  if (filters.state) query.set("state", filters.state)
  if (filters.from) query.set("fromUtc", utc(filters.from))
  if (filters.to) query.set("toUtc", utc(filters.to))
  const list = useRead<Page<Execution>>(send, (caseScope ? executionsPath(caseScope) : "/api/ai/workflow-executions") + "?" + query, version)

  const visible = list.data?.items.filter(item => item.status.executionId.toLowerCase().includes(search.trim().toLowerCase()))
  async function start() {
    if (!caseScope || !allowStart || startPending.current) return
    startPending.current = true
    setConfirmStart(false); setStarting(true); setStartNotice(""); setStartIssue("")
    try {
      const status = await read<Execution["status"]>(send, "/api/investigations/" + encodeURIComponent(caseScope) + "/start", json("POST"))
      if (uuid.test(status.executionId)) select({ executionId: status.executionId, caseId: caseScope })
      setStartNotice(status.state ? "Workflow status · " + label(status.state) : "Gateway returned a workflow status.")
    } catch (error) {
      setStartIssue(problem(error))
    } finally {
      startPending.current = false; setStarting(false); setVersion(value => value + 1)
    }
  }

  function filter(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const fields = new FormData(event.currentTarget)
    const next = Object.fromEntries(Object.keys(empty).map(key => [key, String(fields.get(key) ?? "").trim()])) as Filters
    if ((!caseScope && next.caseId && !uuid.test(next.caseId)) || (next.from && next.to && next.from >= next.to)) {
      setError("Enter a valid case ID and an end date later than the start date.")
      return
    }
    setError(""); setFilters(next); setOffset(0); select(null)
  }

  return <>
    <section className="panel history">
      <div className="section-head"><div><h2>{caseScope ? "Case execution history" : "Execution history"}</h2>
        {caseScope && <p className="identifier">{caseScope}</p>}</div>
        <div className="actions">
          <RouteLink view="approvals">Pending approvals</RouteLink>
          {caseScope && <RouteLink view="fraud-case" id={caseScope} tab="ai">Open fraud case</RouteLink>}
          {allowStart && caseScope && <button className="primary" disabled={starting} onClick={() => setConfirmStart(true)}>Start AI investigation</button>}
          <button onClick={() => setVersion(value => value + 1)}>Refresh history</button>
          {caseScope && <button onClick={() => openCase("")}>All executions</button>}
        </div></div>
      {confirmStart && <ConfirmDialog title="Start AI investigation?" confirm={() => void start()} close={() => setConfirmStart(false)}>
        <p>This workflow produces an advisory report for case <code>{caseScope}</code>. Gateway checks case write access and evidence eligibility.</p>
      </ConfirmDialog>}
      {starting && <p role="status">Starting workflow. Refresh history to find the running execution.</p>}
      {startNotice && <p role="status">{startNotice}</p>}
      {startIssue && <p role="alert" className="notice">{startIssue}</p>}
      <form className="filters" onSubmit={filter}>
        {!caseScope && <label>Case ID<input name="caseId" placeholder="All authorized cases" /></label>}
        <label>State<select name="state"><option value="">All states</option>{states.map(state => <option key={state} value={state}>{label(state)}</option>)}</select></label>
        <label>From (UTC)<input type="date" name="from" min="0001-01-01" max="9999-12-31" /></label>
        <label>Before (UTC)<input type="date" name="to" min="0001-01-01" max="9999-12-31" /></label>
        <button className="primary">Apply filters</button>
      </form>
      {error && <p role="alert" className="notice">{error}</p>}
      <label className="field ai-execution-search">Find execution ID on this page<input type="search" value={search}
        onChange={event => setSearch(event.target.value)} /></label>
      {list.data ? visible?.length ? <DataTable caption="Investigation executions">
        <thead><tr><th>Execution</th><th>Case</th><th>State</th><th>Started</th><th>Updated</th></tr></thead>
        <tbody>{visible.map(item => <tr key={item.status.executionId}>
          <td><button className="link identifier" aria-current={selected?.executionId === item.status.executionId ? "true" : undefined}
            onClick={() => select(item.status)}>{item.status.executionId}</button></td>
          <td>{caseScope ? <span className="identifier">{item.status.caseId}</span> :
            <button className="link identifier" title="Open case history" onClick={() => openCase(item.status.caseId)}>{item.status.caseId}</button>}</td>
          <td><span className="state">{label(item.status.state)}</span></td><td><DateLabel value={item.startedAtUtc} /></td>
          <td><DateLabel value={item.status.updatedAtUtc} /></td>
        </tr>)}</tbody>
      </DataTable> : <p className="muted">{search ? "No execution IDs match on this page." : "No executions match the selected filters."}</p>
        : <RequestState error={list.error} retry={() => setVersion(value => value + 1)} />}
      <PageControls offset={offset} next={list.data?.nextOffset} move={next => { select(null); setOffset(next) }} />
    </section>
    {selected && !list.denied && <ExecutionDetail key={selected.executionId} send={send} caseId={selected.caseId} id={selected.executionId} close={() => select(null)} />}
  </>
}

function ExecutionDetail({ send, caseId, id, close }: { send: Send; caseId: string; id: string; close: () => void }) {
  const [refresh, setRefresh] = useState(0)
  const loaded = useRead<Details>(send, executionPath(caseId, id), refresh)
  const [snapshot, setSnapshot] = useState<Details>()
  const [events, setEvents] = useState<Progress[]>([])
  const [status, setStatus] = useState<Observation | "Stopped" | "Not watching">("Not watching")
  const [watching, setWatching] = useState(false)
  const [error, setError] = useState("")
  const [denied, setDenied] = useState(false)
  const cursor = useRef(0)
  useEffect(() => {
    if (!watching) return
    const controller = new AbortController()
    void observe(send, caseId, id, cursor.current, controller.signal, {
      status: setStatus,
      event: item => {
        if (controller.signal.aborted) return
        cursor.current = item.sequence
        setEvents(items => [...items.slice(-499), item])
      },
      details: setSnapshot
    }).then(() => { if (!controller.signal.aborted) setWatching(false) }, failure => {
      if (controller.signal.aborted) return
      setError(problem(failure)); setStatus("Not watching")
      setWatching(false)
      if (failure instanceof ApiError && [401, 403, 404].includes(failure.status)) {
        setSnapshot(undefined); setEvents([]); cursor.current = 0; setDenied(true)
      }
    })
    return () => controller.abort()
  }, [send, caseId, id, watching])
  const details = loaded.error || denied ? undefined : snapshot ?? loaded.data
  const last = events.at(-1)
  const liveState = details && (last && Date.parse(last.occurredAtUtc) >= Date.parse(details.execution.status.updatedAtUtc)
    ? last.state : details.execution.status.state)

  return <section className="panel detail" aria-label="Execution detail">
    <div className="section-head"><div><h2>Execution details</h2><p className="identifier">{id}</p></div>
      <button onClick={close}>Close details</button></div>
    {!details || !liveState ? (denied ? <p role="alert" className="notice">{error}</p> :
      <RequestState error={loaded.error} retry={() => { setSnapshot(undefined); setRefresh(value => value + 1) }} />) : <>
      <dl className="facts">
        <div><dt>State</dt><dd>{label(liveState)}</dd></div>
        <div><dt>Started</dt><dd><DateLabel value={details.execution.startedAtUtc} /></dd></div>
        <div><dt>Updated</dt><dd><DateLabel value={details.execution.status.updatedAtUtc} /></dd></div>
        <div><dt>Case version</dt><dd>{details.execution.caseVersion}</dd></div>
        {details.execution.correlationId && <div><dt>Correlation ID</dt><dd className="identifier">{details.execution.correlationId}</dd></div>}
      </dl>
      {details.execution.status.failure && <p className="notice">Execution outcome <code>{details.execution.status.failure}</code></p>}
      <div className="detail-grid">
        <WorkflowStages stages={details.stages} evidence={details.evidence} events={events} state={liveState} />
        <AuthorizedEvidence evidence={details.evidence} />
        <section><h3>Approval history</h3>{details.approvals.length ? <ul className="records">{details.approvals.map(item => <li key={item.id}>
          <strong>{label(item.status)}</strong><span>{label(item.recommendation)}</span>
          <RouteLink view="approvals" id={item.id}>{item.status === "Pending" ? "Open approval request" : "View approval decision"}</RouteLink>
          <span>Requested <DateLabel value={item.createdAtUtc} /></span><span>Deadline <DateLabel value={item.expiresAtUtc} /></span>
          {item.decidedAtUtc && <span>Decided <DateLabel value={item.decidedAtUtc} />{item.decidedBy && " by " + item.decidedBy}</span>}
        </li>)}</ul> : <p className="muted">No approval records available.</p>}</section>
        <AdvisoryReport report={details.report} />
      </div>
      <section className="progress">
        <div className="section-head"><h3>Workflow progress</h3>
          <button onClick={() => {
            if (watching) { setWatching(false); setStatus("Stopped") }
            else { setError(""); setStatus("Connecting"); setWatching(true) }
          }}>{watching ? "Stop watching" : "Watch progress"}</button></div>
        <p role="status" className="muted">{status === "Stopped" ? "Observation stopped. The last observed state is shown." : status}</p>
        {error && <p className="notice" role="alert">{error}</p>}
        {events.length ? <ol className="timeline">{events.map(event => <li key={event.sequence}>
          <DateLabel value={event.occurredAtUtc} /><strong>{eventLabels[event.type]}</strong>
          {(event.stage || event.tool) && <span>{[event.stage, event.tool].filter(Boolean).map(value => label(value!)).join(" / ")}</span>}
        </li>)}</ol> : <p className="muted">No progress events received.</p>}
      </section>
    </>}
  </section>
}
