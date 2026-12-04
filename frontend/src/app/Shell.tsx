import { useEffect, useLayoutEffect, useRef, useState, type MouseEvent, type ReactNode } from "react"
import type { Profile } from "../features/session/auth"
import { groups, parentView, routeHref, routeInfo } from "./routes"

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
  return <div className="brand"><span className="mark" aria-hidden="true">B</span><span>BankSphere<span className="brand-ai">AI</span></span></div>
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

export function Shell({ profile, page, title, group, permitted, navigate, logout, busy, children }: {
  profile: Profile; page: string; title: string; group?: string; permitted: (view: string) => boolean;
  navigate: Navigate; logout: () => void; busy: boolean; children: ReactNode
}) {
  const [expanded, setExpanded] = useState(() => !matchMedia(compactQuery).matches)
  const heading = useRef<HTMLHeadingElement>(null)
  const toggle = useRef<HTMLButtonElement>(null)
  const account = useRef<HTMLDetailsElement>(null)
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
    navigate(view, caseId, tab, filter)
    if (view === page) heading.current?.focus()
  }

  return <div className="shell" data-expanded={expanded}>
    <a className="skip" href="#main">Skip to content</a>
    <header className="top">
      <div className="header-start">
        <button ref={toggle} type="button" aria-controls="workspace-nav" aria-expanded={expanded} onClick={() => setExpanded(!expanded)}>Navigation</button>
        <Brand />
      </div>
      <details className="account-menu" ref={account} onKeyDown={event => {
        if (event.key === "Escape") {
          event.currentTarget.open = false
          event.currentTarget.querySelector("summary")?.focus()
        }
      }}>
        <summary>{profile.displayName}</summary>
        <div className="menu-panel">
          <RouteLink view="profile" navigate={navigateFromShell}>Profile and security</RouteLink>
          <ThemeControl />
          <button type="button" disabled={busy} onClick={logout}>Sign out</button>
        </div>
      </details>
    </header>
    <nav id="workspace-nav" className="sidebar" aria-label="Workspaces" hidden={!expanded} onKeyDown={event => {
      if (event.key === "Escape" && matchMedia(compactQuery).matches) {
        setExpanded(false)
        toggle.current?.focus()
      }
    }}>
      {groups.map(({ title, entries }) => {
        const links = entries.filter(([view]) => permitted(view))
        return links.length ? <section key={title} aria-label={title}>
          <h2>{title}</h2>
          {links.map(([view, label]) => <RouteLink key={view} view={view} navigate={navigateFromShell}
            current={parentView(page) === view}>{label}</RouteLink>)}
        </section> : null
      })}
    </nav>
    <main id="main" tabIndex={-1}>
      <nav className="breadcrumbs" aria-label="Breadcrumb">
        <ol>
          {page !== "dashboard" && <li><RouteLink view="dashboard" navigate={navigateFromShell}>Overview</RouteLink></li>}
          {group && group !== "Overview" && <li>{group}</li>}
          {parentView(page) !== page && <li><RouteLink view={parentView(page)} navigate={navigateFromShell}>{routeInfo(parentView(page))?.title}</RouteLink></li>}
          <li aria-current="location">{title}</li>
        </ol>
      </nav>
      <h1 ref={heading} tabIndex={-1}>{title}</h1>
      {children}
    </main>
  </div>
}
