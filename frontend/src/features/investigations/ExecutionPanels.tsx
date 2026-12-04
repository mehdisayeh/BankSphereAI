import { RouteLink } from "../../app/Shell"
import { uuid } from "../../shared/api/api"
import { DateLabel, label } from "../../shared/shared"
import { StatusBadge } from "../../shared/ui/components"
import type { Details, Progress, State } from "./contracts"

export function AuthorizedEvidence({ evidence }: { evidence: Details["evidence"] }) {
  return <section><h3>Authorized evidence</h3>{evidence.length ? <ul className="records">{evidence.map(item => {
    const view = ["Transaction", "HistoricalTransaction"].includes(item.kind) ? "transaction"
      : item.kind === "Customer" ? "customer" : undefined
    return <li key={item.kind + item.id}><strong>{label(item.kind)}</strong>
      {view && uuid.test(item.id) ? <RouteLink view={view} id={item.id}><code>{item.id}</code></RouteLink> : <code>{item.id}</code>}
    </li>
  })}</ul> : <p className="muted">No evidence references available.</p>}</section>
}

export function AdvisoryReport({ report }: { report: Details["report"] }) {
  return <section><h3>Advisory report</h3>{report ? <div className="records">
    <strong>{label(report.route)}</strong><span>{label(report.nextStep)}</span>
    <span>Policy version {report.policyVersion}</span><DateLabel value={report.draftedAtUtc} />
    {report.policyAssessment && <>
      <span>Risk {label(report.policyAssessment.riskLevel)}</span>
      <span>Recommendation {label(report.policyAssessment.recommendation)}</span>
      <ul>{report.policyAssessment.findings.map(item => <li key={item}>{label(item)}</li>)}</ul>
    </>}
    {report.unavailableSources.length > 0 && <span>Unavailable sources {report.unavailableSources.map(label).join(", ")}</span>}
    <p className="muted">The authoritative fraud decision is recorded separately in the fraud case.</p>
  </div> : <p className="muted">No advisory report available.</p>}</section>
}

type Timing = { start?: string; end?: string }

export function WorkflowStages({ stages, evidence, events, state }: {
  stages: Details["stages"]; evidence: Details["evidence"]; events: Progress[]; state: State
}) {
  const results = new Map(stages.map(stage => [stage.stage, stage]))
  const observed = new Map<string, Timing>()
  for (const event of events) {
    if (!event.stage) continue
    if (event.type === "stage.started") observed.set(event.stage, { start: event.occurredAtUtc })
    if (event.type === "stage.completed") observed.set(event.stage, { ...observed.get(event.stage), end: event.occurredAtUtc })
  }
  const names = new Set([...observed.keys(), ...results.keys()])
  const allowedEvidence = new Set(evidence.map(item => item.id))
  return <section><h3>Stages</h3>{names.size ? <ol className="workflow-stages" aria-label="Workflow stages">
    {[...names].map(name => {
      const result = results.get(name)
      const timing = observed.get(name)
      const complete = Boolean(result || timing?.end)
      const active = !complete && state === "Running" && Boolean(timing?.start)
      const seconds = timing?.end && timing.start ? (Date.parse(timing.end) - Date.parse(timing.start)) / 1000 : NaN
      return <li key={name}>
        <div className="actions"><strong>{label(name)}</strong>
          <StatusBadge tone={complete ? "positive" : active ? "attention" : "neutral"}>
            {complete ? "Completed" : active ? "Active" : "Completion unrecorded"}
          </StatusBadge>
        </div>
        {timing?.start && <span>Started <DateLabel value={timing.start} /></span>}
        {timing?.end && <span>Completed <DateLabel value={timing.end} /></span>}
        {Number.isFinite(seconds) && seconds >= 0 && <span>Duration {new Intl.NumberFormat(undefined, { maximumFractionDigits: 2 }).format(seconds)} s</span>}
        {result && <>
          <span>Conclusion {label(result.conclusion)}</span><span>Model version {result.modelVersion}</span>
          {result.evidenceIds.filter(id => allowedEvidence.has(id)).map(id => <code key={id}>{id}</code>)}
        </>}
      </li>
    })}
  </ol> : <p className="muted">No validated stages recorded.</p>}</section>
}
