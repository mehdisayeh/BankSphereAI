import { useState, type ReactNode } from "react"
import { RouteLink, type Navigate } from "../../app/Shell"
import { allows, type Profile } from "../session/auth"
import type { Send } from "../../shared/api/api"
import { useRead } from "../../shared/hooks/useRead"
import { RequestState, label } from "../../shared/shared"
import { Button, Card, DataTable, ErrorState, Input, KpiCard, Select } from "../../shared/ui/components"
import { money } from "../../shared/banking/Fields"
import { utc } from "../../shared/banking/Directory"

type Point = { label: string; value: number; unit: string; currency: string | null; fromUtc: string | null; toUtc: string | null }
type Recent = { id: string; transactionDateUtc: string; type: string; direction: string; status: string; currency: string; amount: number }
type Section = {
  readAtUtc: string; window: { fromUtc: string; toUtc: string; interval: string }
  snapshot: Record<string, Point[]>; period: Record<string, Point[]>
  recent?: Recent[] | null; coverage?: { status: string; latestObservedAtUtc?: string } | null
}

const sections = [
  ["customers", "Customers", "customers"], ["accounts", "Accounts", "accounts"], ["transactions", "Transactions", "transactions"],
  ["monitoring", "Transaction monitoring", "monitoring"], ["fraud", "Fraud investigations", "fraud"],
  ["credit", "Credit assessments", "credit"], ["compliance", "Compliance", "compliance"], ["ai", "AI workflows", "investigations"],
] as const
const metricNames: Record<string, string> = {
  onboarded: "Customer onboarding", opened: "Opened records", amountByCurrency: "Gross amounts by currency",
  volumeByCurrency: "Transaction volume over time", detectionRule: "Observed detection rules", detections: "Observed detections",
  suspiciousTransactions: "Distinct suspicious transactions", workflowsByState: "Current workflow states",
  executionStarts: "Execution starts", requestedByCurrency: "Requested credit by currency",
}
const formatTime = (time: string) => new Date(time).toISOString().replace("T", " ").replace(".000Z", " UTC").replace(/Z$/, " UTC")
const display = (point: Point) => point.currency ? money(point.value, point.currency) : point.value.toLocaleString()

export function Metric({ name, points, period, link }: { name: string; points: Point[]; period: string; link?: (point: Point) => ReactNode }) {
  const title = metricNames[name] ?? label(name)
  if (!points.length) return <Card><h3>{title}</h3><p className="muted">No matching data.</p></Card>
  if (points.length === 1 && !points[0].currency && !points[0].fromUtc && points[0].label === name) {
    return <KpiCard label={title} value={display(points[0])} period={period} />
  }
  const groups = new Map<string, Point[]>()
  for (const point of points) {
    const key = point.currency ?? point.unit
    const group = groups.get(key)
    if (group) group.push(point)
    else groups.set(key, [point])
  }
  return <>{[...groups].map(([unit, rows]) => {
    const chartTitle = title + " (" + unit + ")"
    const max = Math.max(1, ...rows.map(point => point.value))
    return <Card key={unit} className="dashboard-chart">
      <h3>{chartTitle}</h3><p className="muted">{period}</p>
      <p>{rows.length} {rows.length === 1 ? "value" : "values"} · peak {display(rows.reduce((a, b) => a.value >= b.value ? a : b))}</p>
      {rows.every(point => point.fromUtc) ? <svg className="dashboard-trend" viewBox="0 0 300 82" aria-hidden="true">
        <line x1="5" y1="77" x2="295" y2="77" />
        <polyline points={rows.map((point, index) => (5 + 290 * index / Math.max(1, rows.length - 1)) + "," + (77 - 72 * point.value / max)).join(" ")} />
      </svg> : <div className="dashboard-bars" aria-hidden="true">
        {rows.map((point, index) => <div key={index}><span>{point.label}</span><meter min={0} max={max} value={point.value} /><span>{display(point)}</span></div>)}
      </div>}
      <details><summary>View data table</summary><DataTable caption={chartTitle + " data"}>
        <thead><tr><th scope="col">Group</th><th scope="col">Value</th><th scope="col">From UTC</th><th scope="col">To UTC (exclusive)</th></tr></thead>
        <tbody>{rows.map((point, index) => <tr key={index}><td>{link?.(point) ?? point.label}</td><td>{display(point)}</td>
          <td>{point.fromUtc ? formatTime(point.fromUtc) : "—"}</td><td>{point.toUtc ? formatTime(point.toUtc) : "—"}</td></tr>)}</tbody>
      </DataTable></details>
    </Card>
  })}</>
}

function metricFilter(section: string, metric: string, point: Point, window: URLSearchParams) {
  const keys: Record<string, Record<string, string>> = {
    fraud: { status: "status", severity: "severity" },
    credit: { status: "status", product: "loanProductId" },
    compliance: { status: "status", risk: "risk", type: "type" },
    monitoring: { detectionRule: "search" },
  }
  const key = keys[section]?.[metric]
  if (key) {
    const filters = section === "monitoring" ? new URLSearchParams(window) : new URLSearchParams()
    filters.delete("interval")
    filters.set(key, point.label)
    return filters.toString()
  }
  if (section === "monitoring" && point.fromUtc && point.toUtc)
    return new URLSearchParams({ fromUtc: new Date(point.fromUtc).toISOString(), toUtc: new Date(point.toUtc).toISOString() }).toString()
}

function DashboardSection({ send, name, title, destination, window, navigate }: {
  send: Send; name: string; title: string; destination: string; window: URLSearchParams; navigate: Navigate
}) {
  const [revision, setRevision] = useState(0)
  const result = useRead<Section>(send, "/operations/dashboard/" + name + "?" + window, revision)
  const data = result.data
  const monitoringWindow = name === "monitoring" ? new URLSearchParams({ fromUtc: window.get("fromUtc")!, toUtc: window.get("toUtc")! }).toString() : undefined
  return <section className="dashboard-section" aria-label={title}>
    <div className="section-head"><h2>{title}</h2><RouteLink view={destination} filter={monitoringWindow} navigate={navigate}>Open {title}</RouteLink></div>
    {!data ? <RequestState error={result.error} retry={result.denied ? undefined : () => setRevision(value => value + 1)} /> : <>
      <p className="muted">Read at {formatTime(data.readAtUtc)}</p>
      {data.coverage && <p role="status">{data.coverage.status === "sourceUnavailable"
        ? "Source unavailable. Showing observed activity only." : "Coverage includes observed events only."}
        {data.coverage.latestObservedAtUtc && " Latest authorized event " + formatTime(data.coverage.latestObservedAtUtc)}</p>}
      {(["snapshot", "period"] as const).map(kind => Object.keys(data[kind]).length > 0 && <div key={kind} className="detail">
        <h3>{kind === "snapshot" ? "Current snapshot" : "Selected period"}</h3>
        <div className="dashboard-metrics">{Object.entries(data[kind]).map(([key, points]) => <Metric key={key} name={key} points={points} link={point => {
          const filter = metricFilter(name, key, point, window)
          return filter ? <RouteLink view={destination} filter={filter} navigate={navigate}>{point.label}</RouteLink> : undefined
        }}
          period={kind === "snapshot" ? "As of " + formatTime(data.readAtUtc) : formatTime(data.window.fromUtc) + " to " + formatTime(data.window.toUtc) + " (exclusive)"} />)}</div>
      </div>)}
      {data.recent && <Card className="detail"><h3>Recent authorized transactions</h3>
        {data.recent.length ? <DataTable caption="Recent authorized transactions"><thead><tr>
          {["Transaction", "Date UTC", "Direction", "Type", "Status", "Amount"].map(column => <th scope="col" key={column}>{column}</th>)}
        </tr></thead><tbody>{data.recent.map(item => <tr key={item.id}>
          <td><RouteLink view="transaction" id={item.id} navigate={navigate}>Open transaction</RouteLink></td>
          <td>{formatTime(item.transactionDateUtc)}</td><td>{label(item.direction)}</td><td>{label(item.type)}</td><td>{label(item.status)}</td><td>{money(item.amount, item.currency)}</td>
        </tr>)}</tbody></DataTable> : <p>No matching transactions.</p>}
      </Card>}
    </>}
  </section>
}

function defaultWindow() {
  const now = new Date()
  now.setUTCSeconds(0, 0)
  return new URLSearchParams({ fromUtc: new Date(now.getTime() - 30 * 86400000).toISOString(), toUtc: now.toISOString(), interval: "day" })
}

export function Dashboard({ send, profile, navigate }: { send: Send; profile: Profile; navigate: Navigate }) {
  const [window, setWindow] = useState(defaultWindow)
  const [error, setError] = useState("")
  const reader = allows(profile, "banking-reader")
  const investigator = reader && allows(profile, "fraud-reviewer")
  const allowed = sections.filter(([section]) => section === "credit" ? allows(profile, "credit-officer")
    : section === "compliance" ? allows(profile, "compliance-officer")
      : ["fraud", "monitoring", "ai"].includes(section) ? investigator : reader)
  return <>
    {allowed.length ? <Card><form className="filters" onSubmit={event => {
      event.preventDefault()
      const fields = new FormData(event.currentTarget)
      const fromUtc = utc(String(fields.get("from")))
      const toUtc = utc(String(fields.get("to")))
      const start = Date.parse(fromUtc), end = Date.parse(toUtc)
      if (start < 0 || end > Date.now() || start >= end || end - start > 366 * 86400000) {
        setError("Choose a UTC range of up to 366 days with an end time no later than now.")
        return
      }
      setError("")
      setWindow(new URLSearchParams({ fromUtc, toUtc, interval: String(fields.get("interval")) }))
    }}>
      <Input label="From (UTC, inclusive)" type="datetime-local" name="from" required defaultValue={window.get("fromUtc")?.slice(0, 16)} />
      <Input label="To (UTC, exclusive)" type="datetime-local" name="to" required defaultValue={window.get("toUtc")?.slice(0, 16)} />
      <Select label="Aggregation" name="interval" defaultValue="day"><option value="day">Daily</option><option value="week">Weekly</option><option value="month">Monthly</option></Select>
      <Button variant="primary" type="submit">Apply date range</Button>
    </form>{error && <ErrorState>{error}</ErrorState>}</Card> : <Card><p>No dashboard sections are available for this session.</p></Card>}
    {allowed.map(([name, title, destination]) => <DashboardSection key={name} send={send} name={name} title={title}
      destination={destination} window={window} navigate={navigate} />)}
  </>
}
