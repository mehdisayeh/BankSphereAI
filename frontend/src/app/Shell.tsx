import { useEffect, useLayoutEffect, useRef, useState, type MouseEvent, type ReactNode } from "react"
import type { Profile } from "../features/session/auth"
import { groups, parentView, routeHref, routeInfo } from "./routes"
import { Activity, ArrowLeftRight, Bell, BookOpen, Building2, ChevronDown, CircleUserRound, ClipboardCheck, FileCheck2, Landmark, LayoutDashboard, LockKeyhole, Menu, Search, ShieldCheck, Sparkles, Users, Workflow } from "lucide-react"
import type { Send } from "../shared/api/api"
import { useRead } from "../shared/hooks/useRead"
import { label } from "../shared/shared"

export type Navigate = (view: string, caseId?: string, tab?: string, filter?: string) => void

export function RouteLink({ view, navigate, id, tab, filter, current, children }: {
  view: string; navigate?: Navigate; id?: string; tab?: string; filter?: string; current?: boolean; children: ReactNode
}) {
  function follow(event: MouseEvent<HTMLAnchorElement>) {
    if (event.defaultPrevented || event.button || event.altKey || event.ctrlKey || event.metaKey || event.shiftKey) return
    event.preventDefault()
    if (navigate) {
      if (filter) navigate(view, id, tab, filter)
      else navigate(view, id, tab)
    } else {
      const href = routeHref(view, id, tab, filter)
      if (href !== location.pathname + location.search) {
        history.pushState(null, "", href)
        dispatchEvent(new PopStateEvent("popstate"))
      }
    }
  }
  return <a href={routeHref(view, id, tab, filter)} onClick={follow} aria-current={current ? "page" : undefined}>{children}</a>
}

export function Brand() {
  return <div className="brand"><span className="mark"><Landmark size={20} aria-hidden="true" /></span><span>BankSphere <span className="brand-ai">AI</span></span></div>
}

export function ThemeControl() {
  const [theme, setTheme] = useState(() => {
    try {
      const value = localStorage.getItem("banksphere.theme")
      if (value === "dark" || value === "light") return value
    } catch { /* Preference storage is optional. */ }
    return matchMedia("(prefers-color-scheme: dark)").matches ? "dark" : "light"
  })
  useEffect(() => {
    document.documentElement.dataset.theme = theme
    try { localStorage.setItem("banksphere.theme", theme) } catch { /* Preference storage is optional. */ }
  }, [theme])
  return <button type="button" aria-pressed={theme === "dark"} onClick={() => setTheme(theme === "dark" ? "light" : "dark")}>Dark theme</button>
}

const compactQuery = "(max-width: 1023px)"
const icons = { dashboard: LayoutDashboard, customers: Users, accounts: Landmark, transactions: ArrowLeftRight,
  monitoring: Activity, fraud: ShieldCheck, credit: Building2, compliance: FileCheck2, assistant: Sparkles,
  investigations: Workflow, approvals: ClipboardCheck, knowledge: BookOpen, users: CircleUserRound, roles: LockKeyhole,
  resources: ShieldCheck, audit: BookOpen }

export function Shell({ send, profile, page, title, group, permitted, navigate, logout, busy, children }: {
  send: Send;
  profile: Profile; page: string; title: string; group?: string; permitted: (view: string) => boolean;
  navigate: Navigate; logout: () => void; busy: boolean; children: ReactNode
}) {
  const [expanded, setExpanded] = useState(() => !matchMedia(compactQuery).matches)
  const heading = useRef<HTMLHeadingElement>(null)
  const toggle = useRef<HTMLButtonElement>(null)
  const account = useRef<HTMLDetailsElement>(null)
  const search = useRef<HTMLDetailsElement>(null)
  const notifications = useRef<HTMLDetailsElement>(null)
  const [query, setQuery] = useState("")
  const [searchOpen, setSearchOpen] = useState(false)
  const [notificationsOpen, setNotificationsOpen] = useState(false)
  const matches = groups.flatMap(group => [...group.entries]).filter(([view, title]) =>
    permitted(view) && title.toLowerCase().includes(query.trim().toLowerCase()))
  const previousPage = useRef(page)
  useLayoutEffect(() => {
    if (previousPage.current === page) return
    previousPage.current = page
    heading.current?.focus()
  }, [page])
  useEffect(() => {
    const media = matchMedia(compactQuery)
    const update = () => setExpanded(!media.matches)
    media.addEventListener("change", update)
    return () => media.removeEventListener("change", update)
  }, [])
  const navigateFromShell: Navigate = (view, caseId, tab, filter) => {
    if (matchMedia(compactQuery).matches) setExpanded(false)
    if (account.current) account.current.open = false
    if (search.current) search.current.open = false
    if (notifications.current) notifications.current.open = false
    setQuery("")
    navigate(view, caseId, tab, filter)
    if (view === page) heading.current?.focus()
  }

  return <div className="shell" data-expanded={expanded} data-view={page}>
    <a className="skip" href="#main">Skip to content</a>
    <header className="top">
      <div className="header-start">
        <button className="icon-button" ref={toggle} type="button" aria-label="Navigation" aria-controls="workspace-nav" aria-expanded={expanded} onClick={() => setExpanded(!expanded)}><Menu size={19} aria-hidden="true" /></button>
        <Brand />
        {page === "dashboard" && <nav className="overview-header-path" aria-label="Breadcrumb"><span>BankSphere</span><span aria-hidden="true">/</span><span aria-current="location">Overview</span></nav>}
      </div>
      <div className="header-tools">
      <details className="account-menu workspace-search" ref={search} onKeyDown={closeMenu} onToggle={event => setSearchOpen(event.currentTarget.open)}>
        <summary aria-label="Find a workspace"><Search size={17} aria-hidden="true" /><span>Find a workspace</span></summary>
        {searchOpen && <div className="menu-panel">
          <input type="search" aria-label="Filter workspaces" placeholder="Search workspaces" value={query} onChange={event => setQuery(event.target.value)} />
          {matches.length ? matches.map(([view, label]) => <RouteLink key={view} view={view} navigate={navigateFromShell}>{label}</RouteLink>)
            : <p className="muted" role="status">No matching workspaces.</p>}
        </div>}
      </details>
      {(permitted("monitoring") || permitted("approvals")) && <details className="account-menu" ref={notifications} onKeyDown={closeMenu}
        onToggle={event => setNotificationsOpen(event.currentTarget.open)}>
        <summary aria-label="Operational queues"><Bell size={18} aria-hidden="true" /></summary>
        {notificationsOpen && <OperationalQueues send={send} permitted={permitted} navigate={navigateFromShell} />}
      </details>}
      <details className="account-menu" ref={account} onKeyDown={closeMenu}>
        <summary><span className="avatar" aria-hidden="true">{profile.displayName.trim().split(/\s+/).slice(0, 2).map(part => part[0]).join("").toUpperCase() || "?"}</span><span className="profile-name">{profile.displayName}</span><ChevronDown size={14} aria-hidden="true" /></summary>
        <div className="menu-panel">
          <RouteLink view="profile" navigate={navigateFromShell}>Profile and security</RouteLink>
          <ThemeControl />
          <button type="button" disabled={busy} onClick={logout}>Sign out</button>
        </div>
      </details>
      </div>
    </header>
    <nav id="workspace-nav" className="sidebar" aria-label="Workspaces" hidden={!expanded} onKeyDown={event => {
      if (event.key === "Escape" && matchMedia(compactQuery).matches) {
        setExpanded(false)
        toggle.current?.focus()
      }
    }}>
      <div className="sidebar-brand"><Brand /></div>
      {groups.map(({ title, entries }) => {
        const links = entries.filter(([view]) => permitted(view))
        return links.length ? <section key={title} aria-label={title}>
          <h2>{title}</h2>
          {links.map(([view, label]) => {
            const Icon = icons[view]
            return <RouteLink key={view} view={view} navigate={navigateFromShell}
              current={parentView(page) === view}><Icon size={17} aria-hidden="true" />{label}</RouteLink>
          })}
        </section> : null
      })}
    </nav>
    <main id="main" tabIndex={-1}>
      {page !== "dashboard" && <nav className="breadcrumbs" aria-label="Breadcrumb">
        <ol>
          {page !== "dashboard" && <li><RouteLink view="dashboard" navigate={navigateFromShell}>Overview</RouteLink></li>}
          {group && group !== "Overview" && <li>{group}</li>}
          {parentView(page) !== page && <li><RouteLink view={parentView(page)} navigate={navigateFromShell}>{routeInfo(parentView(page))?.title}</RouteLink></li>}
          <li aria-current="location">{title}</li>
        </ol>
      </nav>}
      <h1 ref={heading} tabIndex={-1}>{title}</h1>
      {children}
    </main>
  </div>
}

function closeMenu(event: React.KeyboardEvent<HTMLDetailsElement>) {
  if (event.key !== "Escape") return
  event.currentTarget.open = false
  event.currentTarget.querySelector("summary")?.focus()
}

function OperationalQueues({ send, permitted, navigate }: {
  send: Send; permitted: (view: string) => boolean; navigate: Navigate
}) {
  const alerts = useRead<{ items: { id: string; rule: string; riskScore: number }[] }>(send,
    permitted("monitoring") ? "/monitoring/alerts?pageNumber=1&pageSize=3" : null, 0)
  const approvals = useRead<{ id: string; recommendation: string }[]>(send,
    permitted("approvals") ? "/api/approvals/pending" : null, 0)
  return <div className="menu-panel operational-queues">
    {permitted("monitoring") && <section>
      <h2><RouteLink view="monitoring" navigate={navigate}>Transaction detections</RouteLink></h2>
      {alerts.data?.items.length ? alerts.data.items.map(alert => <RouteLink key={alert.id} view="monitoring-alert" id={alert.id} navigate={navigate}>
        {label(alert.rule)} · risk {alert.riskScore}
      </RouteLink>) : <p className="muted">{alerts.error ?? (alerts.data ? "No visible detections." : "Loading detections…")}</p>}
    </section>}
    {permitted("approvals") && <section>
      <h2><RouteLink view="approvals" navigate={navigate}>Pending approvals</RouteLink></h2>
      {approvals.data?.length ? approvals.data.slice(0, 3).map(approval => <RouteLink key={approval.id} view="approvals" id={approval.id} navigate={navigate}>
        {label(approval.recommendation)}
      </RouteLink>) : <p className="muted">{approvals.error ?? (approvals.data ? "No pending approvals." : "Loading approvals…")}</p>}
    </section>}
  </div>
}
