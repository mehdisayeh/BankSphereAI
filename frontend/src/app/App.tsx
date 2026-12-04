import { Component, lazy, Suspense, useEffect, useRef, useState, type ReactNode } from "react"
import { adminPath, type Capabilities } from "../features/administration/capabilities"
import { BrowserSession, type Profile } from "../features/session/auth"
import { ProfilePage, SessionPage } from "../features/session/SessionPages"
import { RequestState } from "../shared/shared"
import { uuid } from "../shared/api/api"
import { useRead } from "../shared/hooks/useRead"
import { Card, EmptyState, ErrorState, ForbiddenState, Skeleton } from "../shared/ui/components"
import { appPath, accessFor, isPublic, parseRoute, routeHref, routeInfo, drilldownQuery } from "./routes"
import { RouteLink, Shell, type Navigate } from "./Shell"
import { DirectoryMemory } from "../shared/banking/Directory"
import { MutationMemory } from "../shared/banking/Mutation"

const Assistant = lazy(() => import("../features/assistant/Assistant").then(module => ({ default: module.Assistant })))
const Investigations = lazy(() => import("../features/investigations/Investigations").then(module => ({ default: module.Investigations })))
const Approvals = lazy(() => import("../features/investigations/Approvals").then(module => ({ default: module.Approvals })))
const Knowledge = lazy(() => import("../features/knowledge/Knowledge").then(module => ({ default: module.Knowledge })))
const Administration = lazy(() => import("../features/administration/Administration").then(module => ({ default: module.Administration })))
const AuditLog = lazy(() => import("../features/administration/Administration").then(module => ({ default: module.AuditLog })))
const Dashboard = lazy(() => import("../features/dashboard/Dashboard").then(module => ({ default: module.Dashboard })))
const CustomerDirectory = lazy(() => import("../features/customers/Customers").then(module => ({ default: module.CustomerDirectory })))
const CustomerDetails = lazy(() => import("../features/customers/Customers").then(module => ({ default: module.CustomerDetails })))
const AccountDirectory = lazy(() => import("../features/accounts/Accounts").then(module => ({ default: module.AccountDirectory })))
const AccountDetails = lazy(() => import("../features/accounts/Accounts").then(module => ({ default: module.AccountDetails })))
const TransactionDirectory = lazy(() => import("../features/transactions/Transactions").then(module => ({ default: module.TransactionDirectory })))
const TransactionDetails = lazy(() => import("../features/transactions/Transactions").then(module => ({ default: module.TransactionDetails })))
const Monitoring = lazy(() => import("../features/monitoring/Monitoring").then(module => ({ default: module.Monitoring })))
const AlertDetails = lazy(() => import("../features/monitoring/Monitoring").then(module => ({ default: module.AlertDetails })))
const FraudDirectory = lazy(() => import("../features/fraud/Fraud").then(module => ({ default: module.FraudDirectory })))
const FraudDetails = lazy(() => import("../features/fraud/Fraud").then(module => ({ default: module.FraudDetails })))
const CreditDirectory = lazy(() => import("../features/credit/Credit").then(module => ({ default: module.CreditDirectory })))
const CreditApplication = lazy(() => import("../features/credit/Credit").then(module => ({ default: module.CreditApplication })))
const ComplianceDirectory = lazy(() => import("../features/compliance/Compliance").then(module => ({ default: module.ComplianceDirectory })))
const ComplianceDetails = lazy(() => import("../features/compliance/Compliance").then(module => ({ default: module.ComplianceDetails })))
const adminViews = ["administration", "users", "roles", "resources", "audit"]

class WorkspaceBoundary extends Component<{ children: ReactNode }, { failed: boolean }> {
  state = { failed: false }
  static getDerivedStateFromError() { return { failed: true } }
  render() {
    return this.state.failed ? <ErrorState retry={() => location.reload()}>The workspace could not be opened.</ErrorState> : this.props.children
  }
}

function Workspace({ profile, auth, page, navigate, logout, busy, end }: {
  profile: Profile; auth: BrowserSession; page: ReturnType<typeof parseRoute>; navigate: Navigate;
  logout: () => void; busy: boolean; end: (message: string) => void
}) {
  const [revision, setRevision] = useState(0)
  const admin = useRead<Capabilities>(auth.send, adminPath + "/capabilities", revision)
  const access = accessFor(profile, admin.data)
  const [directoryMemory] = useState(() => new Map())
  const [mutationMemory] = useState(() => new Map())
  const { view, tab, caseId, id, filter } = page
  const initial = drilldownQuery(view, filter)
  const bankingProps = { send: auth.send, profile, navigate }
  const info = routeInfo(view)
  const home = <RouteLink view="dashboard" navigate={navigate}>Go to Overview</RouteLink>
  let content: ReactNode
  if (!info) content = <Card><p>This page could not be found.</p>{home}</Card>
  else if (adminViews.includes(view) && !access.permitted(view) && !admin.data && !admin.denied) {
    content = <RequestState error={admin.error} retry={() => setRevision(value => value + 1)} />
  } else if (!access.permitted(view)) content = <ForbiddenState>{home}</ForbiddenState>
  else if (view === "dashboard") content = <Dashboard {...bankingProps} />
  else if (view === "customers") content = <CustomerDirectory {...bankingProps} />
  else if (view === "customer") content = <CustomerDetails {...bankingProps} id={id} tab={tab} />
  else if (view === "accounts") content = <AccountDirectory {...bankingProps} />
  else if (view === "account") content = <AccountDetails {...bankingProps} id={id} tab={tab} />
  else if (view === "transactions") content = <TransactionDirectory {...bankingProps} />
  else if (view === "transaction") content = <TransactionDetails {...bankingProps} id={id} tab={tab} />
  else if (view === "monitoring-alert") content = <AlertDetails {...bankingProps} id={id} />
  else if (view === "monitoring") content = <Monitoring {...bankingProps} initial={initial} />
  else if (view === "fraud") content = <FraudDirectory {...bankingProps} initial={initial} />
  else if (view === "fraud-case") content = <FraudDetails {...bankingProps} id={id} tab={tab} />
  else if (view === "credit") content = <CreditDirectory {...bankingProps} initial={initial} />
  else if (view === "credit-application") content = <CreditApplication {...bankingProps} id={id} tab={tab} />
  else if (view === "compliance") content = <ComplianceDirectory {...bankingProps} initial={initial} />
  else if (view === "compliance-case") content = <ComplianceDetails {...bankingProps} id={id} tab={tab} />
  else if (view === "profile") content = <ProfilePage profile={profile} auth={auth} tab={tab} navigate={navigate} end={end} />
  else if (view === "assistant") content = <Assistant send={auth.send} />
  else if (view === "knowledge") content = <Knowledge send={auth.send} canWrite={access.compliance} initialDocument={id} />
  else if (view === "investigations") content = <Investigations send={auth.send} caseScope={caseId} openCase={id => navigate("investigations", id)} initialExecution={tab && uuid.test(tab) ? tab : ""} />
  else if (view === "approvals") content = <Approvals send={auth.send} initialApproval={id} />
  else if (view === "audit") content = <Card><AuditLog send={auth.send}
    domains={admin.data?.audit ? ["identity", ...access.domains] : access.domains}
    canOpen={access.permitted} openResource={navigate} /></Card>
  else if (adminViews.includes(view) && admin.data) content = <Administration send={auth.send} capabilities={admin.data}
    initialView={view === "administration" ? undefined : view} onNavigate={navigate} />
  else content = <EmptyState>This workspace is planned for a later release.</EmptyState>

  return <Shell send={auth.send} profile={profile} page={view} title={info?.title ?? "Page unavailable"} group={info?.group}
    permitted={access.permitted} navigate={navigate} logout={logout} busy={busy}>
    <DirectoryMemory.Provider value={directoryMemory}><MutationMemory.Provider value={mutationMemory}>
      <WorkspaceBoundary key={view + caseId + id + (view === "investigations" ? tab ?? "" : "") + (filter ?? "")}><Suspense fallback={<Skeleton />}>{content}</Suspense></WorkspaceBoundary>
    </MutationMemory.Provider></DirectoryMemory.Provider>
  </Shell>
}

const currentRoute = () => parseRoute(location.search)

export function App() {
  const [profile, setProfile] = useState<Profile | null>(null)
  const [page, setPage] = useState(currentRoute)
  const [busy, setBusy] = useState(() => !isPublic(currentRoute().view) || currentRoute().view === "login" || location.pathname === "/app/auth/callback")
  const [message, setMessage] = useState("")
  const ending = useRef(false)
  const returnTo = useRef<string | undefined>(undefined)
  const [auth] = useState(() => new BrowserSession(() => {
    if (!ending.current) setMessage("Your session has ended. Sign in again to continue.")
    setProfile(null)
  }))

  useEffect(() => {
    let active = true
    const navigation = () => setPage(currentRoute())
    const hide = () => auth.clear()
    const restore = (event: PageTransitionEvent) => { if (event.persisted) location.reload() }
    addEventListener("popstate", navigation)
    addEventListener("pagehide", hide)
    addEventListener("pageshow", restore)
    const view = currentRoute().view
    if (!isPublic(view) || view === "login" || location.pathname === "/app/auth/callback") {
      void auth.initialize().then(user => {
        if (active) {
          if (user && isPublic(currentRoute().view)) history.replaceState(null, "", routeHref("dashboard"))
          setProfile(user)
          navigation()
        }
      }, () => {
        if (active) {
          navigation()
          setMessage("Sign-in could not be initialized. Check the Gateway and Identity configuration.")
        }
      }).finally(() => { if (active) setBusy(false) })
    }
    return () => {
      active = false
      removeEventListener("popstate", navigation)
      removeEventListener("pagehide", hide)
      removeEventListener("pageshow", restore)
    }
  }, [auth])

  const navigate: Navigate = (view, caseId, tab, filter) => {
    if (isPublic(view) && !isPublic(page.view)) returnTo.current = location.search
    const href = view === "login" && returnTo.current !== undefined ? appPath + returnTo.current : routeHref(view, caseId, tab, filter)
    if (href !== location.pathname + location.search) history.pushState(null, "", href)
    setPage(currentRoute())
  }

  function end(status: string) {
    ending.current = true
    auth.clear()
    ending.current = false
    setMessage(status)
  }

  function logout() {
    ending.current = true
    setBusy(true)
    void auth.logout().then(() => setMessage("You have signed out."),
      () => setMessage("Sign-out could not be confirmed by Identity."))
      .finally(() => { ending.current = false; setBusy(false) })
  }

  if (!profile) {
    const view = isPublic(page.view) ? page.view : "login"
    return <SessionPage key={view} view={view} auth={auth} navigate={navigate} connecting={busy} message={message} />
  }
  return <Workspace key={profile.id} profile={profile} auth={auth} page={isPublic(page.view) ? parseRoute("?view=dashboard") : page}
    navigate={navigate} logout={logout} busy={busy} end={end} />
}
