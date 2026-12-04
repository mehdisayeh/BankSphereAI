import { useRef, useState } from "react"
import { RouteLink } from "../../app/Shell"
import { ApiError, json, problem, read, type Send } from "../../shared/api/api"
import { useRead } from "../../shared/hooks/useRead"
import { DateLabel, label, RequestState } from "../../shared/shared"
import { ConfirmDialog, Drawer, StatusBadge } from "../../shared/ui/components"
import { AdvisoryReport, AuthorizedEvidence } from "./ExecutionPanels"
import { executionPath, type Details } from "./contracts"

const approvalsPath = "/api/approvals"
type Approval = Details["approvals"][number] & {
  investigationId: string; workflowId: string; checkpointVersion: number; route: string
}
const decisions = { approve: "Approve advisory report", reject: "Reject advisory report", "request-evidence": "Request more evidence" }
type Decision = keyof typeof decisions

export function Approvals({ send, initialApproval }: { send: Send; initialApproval: string }) {
  const [cursors, setCursors] = useState([""])
  const [selected, select] = useState(initialApproval)
  const [revision, setRevision] = useState(0)
  const before = cursors.at(-1)!
  const pending = useRead<Approval[]>(send, approvalsPath + "/pending" + (before ? "?before=" + encodeURIComponent(before) : ""), revision)
  const refresh = () => setRevision(value => value + 1)
  const next = pending.data?.at(-1)?.id

  return <section className="panel">
    <div className="section-head"><h2>AI approval queue</h2><button onClick={refresh}>Refresh approvals</button></div>
    <p className="muted">Independent reviewers decide whether the advisory report can be accepted. The fraud case retains its own human decision.</p>
    {pending.data ? pending.data.length ? <ul className="conversation-list">{pending.data.map(item => <li key={item.id}>
      <button onClick={() => select(item.id)}>
        <strong>{label(item.recommendation)}</strong><span className="identifier">Case {item.investigationId}</span>
        <span>Deadline <DateLabel value={item.expiresAtUtc} /></span>
      </button>
    </li>)}</ul> : <p>No pending approvals on this page.</p> : <RequestState error={pending.error} retry={refresh} />}
    <div className="paging">
      <button disabled={cursors.length === 1} onClick={() => setCursors(values => values.slice(0, -1))}>Previous</button>
      <button disabled={!next || cursors.includes(next)} onClick={() => { if (next) setCursors(values => [...values, next]) }}>Next</button>
    </div>
    {selected && <ApprovalDetails key={selected} send={send} id={selected} refreshQueue={refresh}
      close={() => select("")} displayedInline={selected === initialApproval} />}
  </section>
}

function ApprovalDetails({ send, id, close, refreshQueue, displayedInline }: {
  send: Send; id: string; close: () => void; refreshQueue: () => void; displayedInline: boolean
}) {
  const [revision, setRevision] = useState(0)
  const [decision, setDecision] = useState<Decision>()
  const [busy, setBusy] = useState(false)
  const [blockedVersion, setBlockedVersion] = useState<number>()
  const [issue, setIssue] = useState("")
  const [notice, setNotice] = useState("")
  const submitting = useRef(false)
  const path = approvalsPath + "/" + encodeURIComponent(id)
  const approval = useRead<Approval>(send, path, revision)
  const item = approval.data
  const execution = useRead<Details>(send, item ? executionPath(item.investigationId, item.workflowId) : null, revision)
  const refresh = () => setRevision(value => value + 1)
  const actionable = item && item.status === "Pending" && Date.parse(item.expiresAtUtc) > Date.now() &&
    item.checkpointVersion !== blockedVersion

  async function submit(action: Decision, version: number) {
    if (submitting.current) return
    submitting.current = true
    setDecision(undefined); setBusy(true); setIssue(""); setNotice("")
    try {
      await read(send, path + "/" + action, json("POST", { checkpointVersion: version }))
      setBlockedVersion(version); setNotice("AI approval decision recorded.")
    } catch (error) {
      setIssue(error instanceof ApiError && error.status === 410 ? "This approval request has expired." : problem(error))
      if (error instanceof ApiError && [401, 403, 404, 410].includes(error.status)) setBlockedVersion(version)
    } finally {
      submitting.current = false; setBusy(false); refresh(); refreshQueue()
    }
  }

  const content = <>
    {issue && <p role="alert" className="notice">{issue}</p>}
    {notice && <p role="status">{notice}</p>}
    {!item ? <RequestState error={approval.error} retry={approval.denied ? undefined : refresh} /> : <>
      <dl className="facts">
        <div><dt>Status</dt><dd><StatusBadge>{label(item.status)}</StatusBadge></dd></div>
        <div><dt>Checkpoint version</dt><dd>{item.checkpointVersion}</dd></div>
        <div><dt>Investigation</dt><dd><RouteLink view="fraud-case" id={item.investigationId} tab="ai"><code>{item.investigationId}</code></RouteLink></dd></div>
        <div><dt>Execution</dt><dd><RouteLink view="investigations" id={item.investigationId} tab={item.workflowId}><code>{item.workflowId}</code></RouteLink></dd></div>
        <div><dt>Recommendation</dt><dd>{label(item.recommendation)}</dd></div>
        <div><dt>Route</dt><dd>{label(item.route)}</dd></div>
        <div><dt>Requested</dt><dd><DateLabel value={item.createdAtUtc} /></dd></div>
        <div><dt>Deadline</dt><dd><DateLabel value={item.expiresAtUtc} /></dd></div>
        {item.decidedAtUtc && <div><dt>Decided</dt><dd><DateLabel value={item.decidedAtUtc} />{item.decidedBy && " by " + item.decidedBy}</dd></div>}
      </dl>
      {execution.data ? <div className="detail-grid"><AdvisoryReport report={execution.data.report} />
        <AuthorizedEvidence evidence={execution.data.evidence} /></div>
        : <RequestState error={execution.error} retry={execution.denied ? undefined : refresh} />}
      {actionable && execution.data && <div className="actions">{(Object.keys(decisions) as Decision[]).map(action =>
        <button key={action} className={action === "approve" ? "primary" : undefined} disabled={busy}
          onClick={() => setDecision(action)}>{decisions[action]}</button>)}</div>}
      {busy && <p role="status">Submitting decision…</p>}
      {decision && actionable && <ConfirmDialog title={decisions[decision] + "?"} close={() => setDecision(undefined)}
        confirm={() => void submit(decision, item.checkpointVersion)}>
        <p>Review the advisory report and its supporting evidence before confirming. The Gateway checks the reviewer’s grant and independence.</p>
      </ConfirmDialog>}
    </>}
  </>
  return displayedInline ? <section className="panel detail" aria-label="Approval details">
    <div className="section-head"><h2>Approval details</h2><button onClick={close}>Close details</button></div>{content}
  </section> : <Drawer title="Approval details" close={close}>{content}</Drawer>
}
