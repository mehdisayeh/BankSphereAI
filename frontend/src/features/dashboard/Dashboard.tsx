import { useId, useState, type ReactNode } from "react"
import { Area, AreaChart, CartesianGrid, Pie, PieChart, ResponsiveContainer, Tooltip, XAxis, YAxis } from "recharts"
import { Activity, ArrowLeftRight, ArrowUpRight, CalendarDays, ClipboardCheck, Landmark, Users, Wallet } from "lucide-react"
import { RouteLink, type Navigate } from "../../app/Shell"
import { allows, type Profile } from "../session/auth"
import type { Send } from "../../shared/api/api"
import { useRead } from "../../shared/hooks/useRead"
import { RequestState, label } from "../../shared/shared"
import { Button, Card, DataTable, ErrorState, Input, KpiCard, Select, StatusBadge } from "../../shared/ui/components"
import { money } from "../../shared/banking/Fields"
import { RiskBadge } from "../../shared/banking/Workflow"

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
  humanDecision: "Reviewer decisions", activity: "Transaction activity", severity: "Fraud severity",
  type: "Breakdown by type", status: "Breakdown by status", risk: "Risk classification", product: "Loan products",
  latestSubmission: "Applications submitted", kycStatus: "Identity verification",
}
const dateFormat = new Intl.DateTimeFormat(undefined, { dateStyle: "medium", timeZone: "UTC" })
const timeFormat = new Intl.DateTimeFormat(undefined, { dateStyle: "medium", timeStyle: "short", timeZone: "UTC" })
const formatDate = (time: string) => dateFormat.format(new Date(time))
const formatTime = (time: string) => timeFormat.format(new Date(time))
const display = (point: Point) => point.currency ? money(point.value, point.currency) : point.value.toLocaleString()
const distributionColors = ["var(--primary)", "#567dd1", "#ad68b2", "#ac7134", "#43819b", "#8075be"]

function CashFlow({ data }: { data: Section }) {
  const [selected, select] = useState("")
  const fill = useId()
  const totals = data.period.volumeByCurrency ?? []
  const currencies = [...new Set(totals.flatMap(point => point.currency ? [point.currency] : []))]
  const currency = currencies.includes(selected) ? selected : currencies[0]
  const points = totals.filter(point => point.currency === currency && point.fromUtc)
  const direction = (source: Point[] | undefined) => new Map(source?.filter(point => point.currency === currency).map(point => [point.fromUtc, point.value]))
  const incoming = direction(data.period.incomingVolumeByCurrency)
  const outgoing = direction(data.period.outgoingVolumeByCurrency)
  const split = "incomingVolumeByCurrency" in data.period && "outgoingVolumeByCurrency" in data.period
  const chart = points.map(point => ({ date: point.fromUtc, total: point.value, incoming: incoming.get(point.fromUtc) ?? 0, outgoing: outgoing.get(point.fromUtc) ?? 0 }))
  const counts = data.period
  return <>
    <header className="overview-panel-heading"><div><h2>Transaction flows</h2><p className="muted">Gross transaction amounts by reporting period</p></div>
      {currencies.length > 1 ? <Select label="Currency" value={currency} onChange={event => select(event.target.value)}>{currencies.map(code => <option key={code}>{code}</option>)}</Select>
        : currency && <span className="overview-chip">{currency}</span>}
    </header>
    {!chart.length ? <div className="overview-empty"><Activity size={25} aria-hidden="true" /><strong>No visible transaction activity</strong>
      <p className="muted">Choose another reporting period to explore historical activity.</p></div> : <>
      <div className="overview-chart-legend">
        {split ? <><span data-series="incoming">Incoming</span><span data-series="outgoing">Outgoing</span></> : <span data-series="incoming">Gross volume</span>}
      </div>
      <div className="overview-cash-chart"><ResponsiveContainer width="100%" height="100%" minWidth={0}>
        <AreaChart data={chart} margin={{ top: 10, right: 12, bottom: 0, left: 0 }} accessibilityLayer>
          <defs><linearGradient id={fill} x1={0} x2={0} y1={0} y2={1}><stop offset="0%" stopColor="var(--primary)" stopOpacity={.26} />
            <stop offset="100%" stopColor="var(--primary)" stopOpacity={.015} /></linearGradient></defs>
          <CartesianGrid vertical={false} stroke="var(--border)" strokeDasharray="3 5" />
          <XAxis dataKey="date" tickFormatter={formatDate} minTickGap={32} axisLine={false} tickLine={false} tickMargin={10} tick={{ fill: "var(--muted)", fontSize: 11 }} />
          <YAxis width={47} axisLine={false} tickLine={false} tick={{ fill: "var(--muted)", fontSize: 11 }}
            tickFormatter={value => Intl.NumberFormat(undefined, { notation: "compact" }).format(value)} />
          <Tooltip labelFormatter={value => formatDate(String(value))} formatter={value => money(Number(value), currency)} />
          <Area type="monotone" dataKey={split ? "incoming" : "total"} name={split ? "Incoming" : "Gross volume"} stroke="var(--primary)" fill={`url(#${fill})`} strokeWidth={2} isAnimationActive={false} />
          {split && <Area type="monotone" dataKey="outgoing" name="Outgoing" stroke="var(--outflow)" fill="var(--outflow)" fillOpacity={.08} strokeWidth={2} isAnimationActive={false} />}
        </AreaChart>
      </ResponsiveContainer></div>
    </>}
    <div className="overview-flow-counts">{(["incoming", "outgoing"] as const).map(key => counts[key]?.[0] &&
      <div key={key}><strong>{counts[key][0].value.toLocaleString()}</strong><span>{key === "incoming" ? "Incoming transactions" : "Outgoing transactions"}</span></div>)}</div>
  </>
}

function Trend({ rows }: { rows: Point[] }) {
  const fill = useId()
  return <div className="dashboard-chart-wrap"><ResponsiveContainer width="100%" height="100%" minWidth={0}>
    <AreaChart data={rows} margin={{ top: 8, right: 12, bottom: 0, left: 0 }} accessibilityLayer>
      <defs><linearGradient id={fill} x1="0" x2="0" y1="0" y2="1">
        <stop offset="0%" stopColor="var(--primary)" stopOpacity={.3} />
        <stop offset="100%" stopColor="var(--primary)" stopOpacity={.025} />
      </linearGradient></defs>
      <CartesianGrid vertical={false} strokeDasharray="3 4" />
      <XAxis dataKey="fromUtc" tickFormatter={value => formatDate(value)} minTickGap={30} tick={{ fontSize: 11, fill: "var(--muted)" }} />
      <YAxis width={48} tick={{ fontSize: 11, fill: "var(--muted)" }} allowDecimals={Boolean(rows[0].currency)}
        tickFormatter={value => Intl.NumberFormat(undefined, { notation: "compact" }).format(value)} />
      <Tooltip labelFormatter={value => formatDate(String(value))}
        formatter={value => [display({ ...rows[0], value: Number(value) }), rows[0].currency ?? "Records"]} />
      <Area dataKey="value" stroke="var(--primary)" fill={`url(#${fill})`} strokeWidth={2} isAnimationActive={false} />
    </AreaChart>
  </ResponsiveContainer></div>
}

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
    const chartTitle = unit === "count" ? title : title + " (" + unit + ")"
    const max = Math.max(1, ...rows.map(point => point.value))
    const trend = rows.every(point => point.fromUtc)
    const distribution = !trend && ["type", "direction"].includes(name) && rows.some(point => point.value > 0) && unit === "count"
    const chartRows = rows.map((point, index) => ({ ...point, name: label(point.label), fill: distributionColors[index % distributionColors.length] }))
    return <Card key={unit} className={"dashboard-chart" + (trend ? " dashboard-series" : "")}>
      <h3>{chartTitle}</h3><p className="muted">{period}</p>
      {trend ? rows.some(point => point.value !== 0) ? <Trend rows={rows} /> : <p className="dashboard-note">No visible activity during this period.</p>
        : distribution ? <div className="dashboard-distribution">
          <div className="distribution-chart" aria-hidden="true"><ResponsiveContainer width="100%" height="100%">
            <PieChart accessibilityLayer={false}><Pie data={chartRows} dataKey="value" innerRadius="55%" outerRadius="88%" stroke="var(--canvas)" isAnimationActive={false} />
              <Tooltip /></PieChart>
          </ResponsiveContainer></div>
          <ul>{chartRows.map(point => <li key={point.label}>
            <span className="distribution-key" data-color={chartRows.indexOf(point) % distributionColors.length} aria-hidden="true" />
            <span>{link?.(point) ?? point.name}</span><strong>{display(point)}</strong>
          </li>)}</ul>
        </div> : <div className="dashboard-bars">
        {rows.map((point, index) => <div key={index}><span>{link?.(point) ?? label(point.label)}</span>
          <meter aria-hidden="true" min={0} max={max} value={Math.max(0, point.value)} /><span>{display(point)}</span></div>)}
      </div>}
      {trend && <details><summary>View data table</summary><DataTable caption={chartTitle + " data"}>
        <thead><tr><th scope="col">Group</th><th scope="col">Value</th><th scope="col">From UTC</th><th scope="col">To UTC (exclusive)</th></tr></thead>
        <tbody>{rows.map((point, index) => <tr key={index}><td>{link?.(point) ?? label(point.label)}</td><td>{display(point)}</td>
          <td>{point.fromUtc ? formatTime(point.fromUtc) : "—"}</td><td>{point.toUtc ? formatTime(point.toUtc) : "—"}</td></tr>)}</tbody>
      </DataTable></details>}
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

function useDashboardSection(send: Send, name: string, window: URLSearchParams, allowed: boolean) {
  const [revision, setRevision] = useState(0)
  const result = useRead<Section>(send, allowed ? "/operations/dashboard/" + name + "?" + window : null, revision)
  return { ...result, retry: result.denied ? undefined : () => setRevision(value => value + 1) }
}

const featured: Record<string, readonly string[]> = {
  customers: ["onboarded"], accounts: ["type"], transactions: ["type"],
  fraud: ["severity"], credit: ["status"], compliance: ["risk"], monitoring: ["detections"], ai: ["workflowsByState"],
}

function DashboardSection({ name, title, destination, window, navigate, result, children }: {
  name: string; title: string; destination: string; window: URLSearchParams; navigate: Navigate
  result: ReturnType<typeof useDashboardSection>; children?: ReactNode
}) {
  const data = result.data
  const monitoringWindow = name === "monitoring" ? new URLSearchParams({ fromUtc: window.get("fromUtc")!, toUtc: window.get("toUtc")! }).toString() : undefined
  const metrics = data ? (["snapshot", "period"] as const).flatMap(kind => Object.entries(data[kind]).map(([key, points]) => ({ kind, key, points }))) : []
  const primary = (featured[name] ?? []).flatMap(feature => metrics.filter(({ key, points }) => key === feature && points.length > 0))
  const renderMetric = ({ kind, key, points }: typeof metrics[number]) => <Metric key={kind + key} name={key} points={points} link={point => {
    const filter = metricFilter(name, key, point, window)
    return filter ? <RouteLink view={destination} filter={filter} navigate={navigate}>{label(point.label)}</RouteLink> : undefined
  }} period={kind === "snapshot" ? "Current records" : "Selected period"} />
  return <Card className="dashboard-section" aria-label={title} data-domain={name}>
    <div className="section-head"><h2>{title}</h2><RouteLink view={destination} filter={monitoringWindow} navigate={navigate}>Open {title}</RouteLink></div>
    {!data ? <RequestState error={result.error} retry={result.retry} /> : <>
      {data.coverage && <p className="muted dashboard-note" role="status">{data.coverage.status === "sourceUnavailable"
        ? "Source unavailable. Showing observed activity only." : "Coverage includes observed events only."}
        {data.coverage.latestObservedAtUtc && " Latest authorized event " + formatTime(data.coverage.latestObservedAtUtc)}</p>}
      {name !== "transactions" && primary.length > 0 && <div className="overview-mini-chart">{primary.map(renderMetric)}</div>}
      {data.recent && <div className="detail"><h3>Recent transactions</h3>
        {data.recent.length ? <DataTable caption="Recent transactions"><thead><tr>
          {["Transaction", "Date UTC", "Direction", "Type", "Status", "Amount"].map(column => <th scope="col" key={column}>{column}</th>)}
        </tr></thead><tbody>{data.recent.slice(0, 5).map(item => <tr key={item.id}>
          <td><RouteLink view="transaction" id={item.id} navigate={navigate}><span className="overview-row-link">View <ArrowUpRight size={13} aria-hidden="true" /></span></RouteLink></td>
          <td>{formatTime(item.transactionDateUtc)}</td><td>{item.direction === "Credit" ? "Incoming" : item.direction === "Debit" ? "Outgoing" : label(item.direction)}</td><td>{label(item.type)}</td><td><StatusBadge tone={item.status === "Booked" ? "positive" : item.status === "Declined" ? "critical" : "neutral"}>{label(item.status)}</StatusBadge></td><td>{money(item.amount, item.currency)}</td>
        </tr>)}</tbody></DataTable> : <p>No matching transactions.</p>}
      </div>}
      {name === "transactions" && primary.length > 0 && <details className="dashboard-metric-details"><summary>Transaction mix</summary>
        <div className="overview-mini-chart">{primary.map(renderMetric)}</div>
      </details>}
    </>}
    {children}
  </Card>
}

function reportingWindow(days = 30) {
  const now = new Date()
  now.setUTCSeconds(0, 0)
  return new URLSearchParams({ fromUtc: new Date(now.getTime() - days * 86400000).toISOString(), toUtc: now.toISOString(), interval: days > 30 ? "week" : "day" })
}

function RecentInvestigations({ send, navigate }: { send: Send; navigate: Navigate }) {
  const [open, setOpen] = useState(false)
  const [revision, retry] = useState(0)
  const cases = useRead<{ items: { id: string; caseNumber: string; severity: string; status: string; createdAtUtc: string }[] }>(send,
    open ? "/investigations?pageNumber=1&pageSize=5&sort=date&descending=true" : null, revision)
  return <details className="dashboard-metric-details" onToggle={event => setOpen(event.currentTarget.open)}>
    <summary>Recent fraud investigations</summary>
    {open && <div className="dashboard-note">
      {cases.data ? cases.data.items.length ? <DataTable caption="Recent fraud investigations">
        <thead><tr>{["Case", "Severity", "Status", "Opened (UTC)"].map(column => <th scope="col" key={column}>{column}</th>)}</tr></thead>
        <tbody>{cases.data.items.map(item => <tr key={item.id}>
          <td><RouteLink view="fraud-case" id={item.id} navigate={navigate}>{item.caseNumber}</RouteLink></td>
          <td><RiskBadge value={item.severity} /></td><td><StatusBadge>{label(item.status)}</StatusBadge></td>
          <td>{formatTime(item.createdAtUtc)}</td>
        </tr>)}</tbody>
      </DataTable> : <p>No visible investigations.</p> : <RequestState error={cases.error} retry={cases.denied ? undefined : () => retry(value => value + 1)} />}
    </div>}
  </details>
}

export function Dashboard({ send, profile, navigate }: { send: Send; profile: Profile; navigate: Navigate }) {
  const [window, setWindow] = useState(() => reportingWindow())
  const [error, setError] = useState("")
  const reader = allows(profile, "banking-reader")
  const investigator = reader && allows(profile, "fraud-reviewer")
  const allowed = sections.filter(([section]) => section === "credit" ? allows(profile, "credit-officer")
    : section === "compliance" ? allows(profile, "compliance-officer")
      : ["fraud", "monitoring", "ai"].includes(section) ? investigator : reader)
  const results = {
    customers: useDashboardSection(send, "customers", window, reader),
    accounts: useDashboardSection(send, "accounts", window, reader),
    transactions: useDashboardSection(send, "transactions", window, reader),
    monitoring: useDashboardSection(send, "monitoring", window, investigator),
    fraud: useDashboardSection(send, "fraud", window, investigator),
    credit: useDashboardSection(send, "credit", window, allows(profile, "credit-officer")),
    compliance: useDashboardSection(send, "compliance", window, allows(profile, "compliance-officer")),
    ai: useDashboardSection(send, "ai", window, investigator),
  }
  const accountStatuses = results.accounts.data?.snapshot.status
  const monitoring = results.monitoring.data
  const detections = monitoring?.period.detections
  const volumes = results.transactions.data?.period.amountByCurrency ?? []
  const queues = [
    { title: "Overdue compliance reviews", view: "compliance", count: results.compliance.data?.snapshot.overdue?.[0]?.value, tone: "critical" },
    { title: "Fraud cases awaiting review", view: "fraud", count: results.fraud.data?.snapshot.pendingHumanReviews?.[0]?.value, tone: "attention" },
    { title: "Pending compliance reviews", view: "compliance", count: results.compliance.data?.snapshot.pendingReviews?.[0]?.value, tone: "attention" },
    { title: "Credit applications awaiting review", view: "credit", count: results.credit.data?.snapshot.pendingReviews?.[0]?.value, tone: "attention" },
    { title: "Active fraud investigations", view: "fraud", count: results.fraud.data?.snapshot.open?.[0]?.value, tone: "neutral" },
    { title: "Observed transaction alerts", view: "monitoring", count: detections?.length && monitoring?.coverage?.status !== "sourceUnavailable"
      ? detections.reduce((total, point) => total + point.value, 0) : undefined, tone: "neutral" },
  ] as const
  const visibleQueues = queues.filter(queue => queue.count !== undefined)
  const review = visibleQueues.find(queue => queue.count && queue.tone === "attention") ?? visibleQueues.find(queue => queue.tone === "attention")
  const kpis = [
    { title: "Total customers", value: results.customers.data?.snapshot.total?.[0]?.value, period: "Visible customers", Icon: Users, tone: "indigo" },
    { title: "Active accounts", value: accountStatuses?.find(point => point.label.toLowerCase() === "active")?.value ?? (accountStatuses ? 0 : undefined), period: "Current account status", Icon: Landmark, tone: "blue" },
    { title: "Total transactions", value: results.transactions.data?.snapshot.total?.[0]?.value, period: "All recorded activity", Icon: ArrowLeftRight, tone: "teal" },
    { title: review?.title ?? "Pending reviews", value: review?.count, period: "Current review queue", Icon: ClipboardCheck, tone: "amber" },
  ]
  const transaction = results.transactions.data
  const freshness = transaction?.readAtUtc ?? Object.values(results).find(result => result.data?.readAtUtc)?.data?.readAtUtc
  const order: (typeof sections)[number][] = [sections[1], sections[0], sections[4], sections[5], sections[6]]
  if (monitoring?.coverage?.status === "sourceUnavailable" || results.monitoring.error) order.push(sections[3])
  return <div className="overview">
    {allowed.length ? <div className="overview-toolbar">
      <div><p>Banking activity, risk exposure and reviews across your workspaces.</p>
        {freshness && <p className="overview-freshness"><span /> Data as of {formatTime(freshness)} UTC</p>}
      </div>
      <details className="overview-dates"><summary><CalendarDays size={16} aria-hidden="true" /><span>{formatDate(window.get("fromUtc")!)} – {formatDate(window.get("toUtc")!)}</span><span className="visually-hidden">Change date range</span></summary>
      <div className="overview-date-panel"><div className="overview-date-presets">{[7, 30, 90].map(days =>
        <Button key={days} onClick={event => {
          setWindow(reportingWindow(days))
          setError("")
          const disclosure = event.currentTarget.closest("details")
          disclosure?.removeAttribute("open")
          disclosure?.querySelector("summary")?.focus()
        }}>{days} days</Button>)}</div><form key={window.toString()} className="filters" onSubmit={event => {
      event.preventDefault()
      const fields = new FormData(event.currentTarget)
      const start = Date.parse(String(fields.get("from")) + "Z")
      const end = Date.parse(String(fields.get("to")) + "Z")
      if (!Number.isFinite(start) || !Number.isFinite(end) || start < 0 || end > Date.now() || start >= end || end - start > 366 * 86400000) {
        setError("Choose a UTC range of up to 366 days with an end time no later than now.")
        return
      }
      setError("")
      setWindow(new URLSearchParams({ fromUtc: new Date(start).toISOString(), toUtc: new Date(end).toISOString(), interval: String(fields.get("interval")) }))
      const disclosure = event.currentTarget.closest("details")
      disclosure?.removeAttribute("open")
      disclosure?.querySelector("summary")?.focus()
    }}>
      <Input label="From (UTC, inclusive)" type="datetime-local" name="from" required defaultValue={window.get("fromUtc")?.slice(0, 16)} />
      <Input label="To (UTC, exclusive)" type="datetime-local" name="to" required defaultValue={window.get("toUtc")?.slice(0, 16)} />
      <Select label="Aggregation" name="interval" defaultValue={window.get("interval") ?? "day"}><option value="day">Daily</option><option value="week">Weekly</option><option value="month">Monthly</option></Select>
      <Button variant="primary" type="submit">Apply date range</Button>
    </form>{error && <ErrorState>{error}</ErrorState>}</div></details></div> : <Card><p>No dashboard sections are available for this session.</p></Card>}
    <div className="overview-kpis">{kpis.map(({ title, value, period, Icon, tone }) => value !== undefined &&
      <Card key={title} className="overview-kpi"><span className="overview-kpi-icon" data-color={tone}><Icon size={17} aria-hidden="true" /></span>
        <h2>{title}</h2><strong>{value.toLocaleString()}</strong><p>{period}</p></Card>)}
      {reader && <Card className="overview-kpi"><span className="overview-kpi-icon" data-color="teal"><Wallet size={17} aria-hidden="true" /></span>
        <h2>Transaction volume</h2>{volumes.length ? volumes.map(point => <div key={point.currency} className="overview-money"><span className="visually-hidden">Gross amounts by currency ({point.currency})</span>
          <strong>{point.value.toLocaleString(undefined, { maximumFractionDigits: 2, minimumFractionDigits: 2 })}</strong><span>{point.currency}</span></div>) : <strong>—</strong>}
        <p>Gross volume · selected period</p></Card>}
    </div>
    <div className="overview-grid">
      {reader && <Card className="overview-financial">{transaction ? <CashFlow data={transaction} /> : <RequestState error={results.transactions.error} retry={results.transactions.retry} />}</Card>}
      {allowed.length > 0 && <Card className="overview-review"><header className="overview-panel-heading"><div><h2>Operations watchlist</h2><p className="muted">Reviews and risk activity</p></div><span className="overview-kpi-icon" data-color="amber"><Activity size={17} aria-hidden="true" /></span></header>
        {visibleQueues.length > 0 ? <ul>{visibleQueues.map(queue => <li key={queue.title}><RouteLink view={queue.view} navigate={navigate}>
          <span>{queue.title}</span><StatusBadge tone={queue.count ? queue.tone : "neutral"}>{queue.count}</StatusBadge><ArrowUpRight size={14} aria-hidden="true" />
        </RouteLink></li>)}</ul> : <p className="muted overview-queue-empty">No review metrics available for this session.</p>}
        {investigator && <RouteLink view="approvals" navigate={navigate}>Open the approval queue <ArrowUpRight size={14} aria-hidden="true" /></RouteLink>}
      </Card>}
      {reader && <div className="overview-activity"><DashboardSection name="transactions" title="Recent activity" destination="transactions"
        result={results.transactions} window={window} navigate={navigate} /></div>}
      {order.filter(entry => allowed.includes(entry)).map(([name, title, destination]) => <DashboardSection key={name}
      result={results[name]} name={name} title={title} destination={destination} window={window} navigate={navigate}>
      {name === "fraud" && <RecentInvestigations send={send} navigate={navigate} />}
    </DashboardSection>)}</div>
  </div>
}
