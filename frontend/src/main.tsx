import { useEffect, useState, type FormEvent } from "react"
import { createRoot } from "react-dom/client"
import { Administration, AuditLog, adminPath, type Capabilities } from "./Administration"
import { useRead, RequestState } from "./shared"
import { Assistant } from "./Assistant"
import { allows, BrowserSession, type Profile } from "./auth"
import { uuid } from "./api"
import { Knowledge } from "./Knowledge"
import { Investigations } from "./Investigations"
import "./style.css"

function route() {
  const params = new URLSearchParams(location.search)
  const id = params.get("case") ?? ""
  const view = params.get("view")
  return { view: view === "investigations" || view === "knowledge" || view === "administration" || view === "audit" ? view : "assistant", caseId: uuid.test(id) ? id : "" }
}

function App() {
  const [profile, setProfile] = useState<Profile | null>(null)
  const [busy, setBusy] = useState(true)
  const [error, setError] = useState("")
  const [auth] = useState(() => new BrowserSession(() => setProfile(null)))
  const [page, setPage] = useState(route)
  useEffect(() => {
    let active = true
    const navigation = () => setPage(route())
    const hide = () => auth.clear()
    const restore = (event: PageTransitionEvent) => { if (event.persisted) location.reload() }
    addEventListener("popstate", navigation)
    addEventListener("pagehide", hide)
    addEventListener("pageshow", restore)
    void auth.initialize().then(user => {
      if (active) { setProfile(user); navigation() }
    }, () => {
      if (active) setError("Sign-in could not be initialized. Check the Gateway and Identity configuration.")
    }).finally(() => { if (active) setBusy(false) })
    return () => {
      active = false
      removeEventListener("popstate", navigation)
      removeEventListener("pagehide", hide)
      removeEventListener("pageshow", restore)
    }
  }, [auth])

  function navigate(view: string, caseId = "") {
    const params = new URLSearchParams()
    if (view !== "assistant") params.set("view", view)
    if (view === "investigations" && caseId) params.set("case", caseId)
    history.pushState(null, "", "/app" + (params.size ? "?" + params : ""))
    setPage(route())
  }

  async function login(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const fields = new FormData(event.currentTarget)
    event.currentTarget.reset()
    setBusy(true)
    setError("")
    try { await auth.login(fields) }
    catch { setError("Sign-in failed. Check your credentials and authenticator code."); setBusy(false) }
  }

  const [adminRevision, setAdminRevision] = useState(0)
  const admin = useRead<Capabilities>(auth.send, profile ? adminPath + "/capabilities" : null, adminRevision)
  const canAdminister = admin.data && Object.values(admin.data).some(Boolean)
  const reader = profile && allows(profile, "banking-reader")
  const investigator = profile && reader && allows(profile, "fraud-reviewer")
  const domains = reader ? ["customers", "accounts", "fraud"] : []
  if (investigator) domains.push("ai-approvals")
  if (reader && allows(profile, "credit-officer")) domains.push("credit")
  if (profile && allows(profile, "compliance-officer")) domains.push("compliance")
  return <>
    <a className="skip" href="#main">Skip to content</a>
    <header className="top"><div className="brand"><span className="mark" aria-hidden="true">B</span>BankSphere <span className="brand-ai">AI</span></div>
      {profile && <div className="identity"><span>{profile.displayName}</span><button disabled={busy} onClick={() => {
        setBusy(true); setError("")
        void auth.logout().catch(() => setError("Sign-out could not be confirmed by Identity."))
          .finally(() => setBusy(false))
      }}>Sign out</button></div>}</header>
    {profile && <nav aria-label="Workspaces">
      {reader && <button aria-current={page.view === "assistant" ? "page" : undefined} onClick={() => navigate("assistant")}>AI Assistant</button>}
      {reader && <button aria-current={page.view === "knowledge" ? "page" : undefined} onClick={() => navigate("knowledge")}>Knowledge Base</button>}
      {investigator && <button aria-current={page.view === "investigations" ? "page" : undefined} onClick={() => navigate("investigations")}>Investigations</button>}
      {domains.length > 0 && <button aria-current={page.view === "audit" ? "page" : undefined} onClick={() => navigate("audit")}>Audit logs</button>}
      {canAdminister && <button aria-current={page.view === "administration" ? "page" : undefined} onClick={() => navigate("administration")}>Administration</button>}
    </nav>}
    <main id="main">
      {error && <p role="alert" className="notice">{error}</p>}
      {!profile ? <section className="panel sign-in"><h1>Sign in</h1>
        {busy ? <p role="status">Connecting to Identity...</p> : <form onSubmit={login}>
          <label>Email<input name="email" type="email" autoComplete="username" required /></label>
          <label>Password<input name="password" type="password" autoComplete="current-password" required /></label>
          <label>Authenticator code<input name="authenticatorCode" autoComplete="one-time-code" inputMode="numeric" /></label>
          <button className="primary">Sign in</button>
        </form>}
      </section> : <div key={profile.id}>
        <h1>{page.view === "audit" ? "Audit logs" : page.view === "administration" ? "Administration" : page.view === "investigations" ? "Investigation workspace" : page.view === "knowledge" ? "Knowledge Base" : "AI Assistant"}</h1>
        {page.view === "audit" ? domains.length > 0 ?
          <section className="panel"><AuditLog send={auth.send} domains={domains}
            openCase={investigator ? id => navigate("investigations", id) : undefined} /></section> :
          <p role="alert" className="notice">Access denied.</p> :
          page.view === "administration" ? canAdminister && admin.data ?
          <Administration send={auth.send} capabilities={admin.data} /> : admin.data || admin.denied ?
          <p role="alert" className="notice">Access denied.</p> :
          <RequestState error={admin.error} retry={() => setAdminRevision(value => value + 1)} /> :
          page.view === "investigations" ? investigator ?
          <Investigations key={page.caseId} send={auth.send} caseScope={page.caseId} openCase={id => navigate("investigations", id)} /> :
          <p role="alert" className="notice">Access denied.</p> : reader ? page.view === "knowledge" ?
          <Knowledge send={auth.send} canWrite={allows(profile, "compliance-officer")} /> : <Assistant send={auth.send} /> :
          <p role="alert" className="notice">Access denied.</p>}
      </div>}
    </main>
  </>
}

createRoot(document.getElementById("root")!).render(<App />)
