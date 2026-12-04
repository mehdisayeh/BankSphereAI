import { useState, type FormEvent } from "react"
import { Eye, EyeOff, Landmark, ShieldCheck } from "lucide-react"
import { Brand, RouteLink, ThemeControl, type Navigate } from "../../app/Shell"
import type { PublicView } from "../../app/routes"
import { ApiError, json, problem, read } from "../../shared/api/api"
import { Button, Card, ConfirmDialog, ErrorState, Input, Notification, Skeleton, Tabs } from "../../shared/ui/components"
import type { BrowserSession, Profile } from "./auth"

const pages = {
  login: { title: "Sign in", command: "Sign in", complete: "" },
  register: { title: "Create an account", command: "Register", complete: "Check your email for confirmation instructions." },
  "confirm-email": { title: "Confirm your email", command: "Confirm email", complete: "Your email is confirmed. You can now sign in." },
  "forgot-password": { title: "Recover your password", command: "Request reset", complete: "If an account exists for this address, password reset instructions will be sent." },
  "reset-password": { title: "Reset your password", command: "Reset password", complete: "Your password was reset. Sign in with your new password." },
}

export function SessionPage({ view, auth, navigate, connecting, message }: {
  view: PublicView; auth: BrowserSession; navigate: Navigate; connecting: boolean; message: string
}) {
  const [busy, setBusy] = useState(false)
  const [complete, setComplete] = useState(false)
  const [error, setError] = useState("")
  const [fieldErrors, setFieldErrors] = useState<Record<string, string>>({})
  const [visible, setVisible] = useState(false)
  const page = pages[view]
  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (busy) return
    const form = event.currentTarget
    const fields = new FormData(form)
    if (view === "login") form.reset()
    setBusy(true); setError(""); setFieldErrors({})
    try {
      if (view === "login") {
        await auth.login(fields)
        return
      }
      await auth.identityCommand(view, Object.fromEntries(fields))
      form.reset()
      setComplete(true)
    } catch (failure) {
      if (failure instanceof ApiError) setFieldErrors(Object.fromEntries(
        Object.entries(failure.validationErrors).map(([field, messages]) => [field.toLowerCase(), messages.join(" ")]),
      ))
      setError(view === "login" && failure instanceof ApiError && [400, 401, 403].includes(failure.status)
        ? "Sign-in failed. Check your credentials and authenticator code." : problem(failure))
      setBusy(false)
    }
  }

  return <div className="session-shell">
    <a className="skip" href="#main">Skip to content</a>
    <header className="top"><Brand /><ThemeControl /></header>
    <main id="main" className="session-layout" tabIndex={-1}>
      <aside className="session-intro">
        <Landmark size={38} aria-hidden="true" />
        <h2>Banking operations</h2>
        <p>Manage customers, monitor transactions, and review risk across your authorized workspaces.</p>
        <span><ShieldCheck size={18} aria-hidden="true" /> Secure workspace access</span>
      </aside>
      <Card className="sign-in">
        <h1>{page.title}</h1>
        {message && <Notification>{message}</Notification>}
        {error && <ErrorState>{error}</ErrorState>}
        {connecting ? <Skeleton label="Connecting to Identity..." /> : complete ? <Notification>{page.complete}</Notification> :
          <form onSubmit={submit}>
            {view === "register" && <Input label="Display name" name="displayName" autoComplete="name" required error={fieldErrors.displayname} />}
            <Input label="Email" name="email" type="email" autoComplete="username" required error={fieldErrors.email} />
            {(view === "login" || view === "register" || view === "reset-password") && <div className="password-field">
              <Input label={view === "reset-password" ? "New password" : "Password"} name={view === "reset-password" ? "newPassword" : "password"}
                type={visible ? "text" : "password"} autoComplete={view === "login" ? "current-password" : "new-password"} required
                error={view === "reset-password" ? fieldErrors.newpassword : fieldErrors.password} />
              <button type="button" className="icon-button" aria-label={visible ? "Hide password" : "Show password"} onClick={() => setVisible(!visible)}>
                {visible ? <EyeOff size={17} aria-hidden="true" /> : <Eye size={17} aria-hidden="true" />}
              </button>
            </div>}
            {view === "login" && <div>
              <Input label="Authenticator code" name="authenticatorCode" autoComplete="one-time-code" inputMode="numeric" aria-describedby="mfa-help" />
              <small id="mfa-help" className="muted">Required if your account uses an authenticator app.</small>
            </div>}
            {(view === "confirm-email" || view === "reset-password") && <Input label="Email token" name="token" autoComplete="off" required error={fieldErrors.token} />}
            <Button type="submit" variant="primary" disabled={busy}>{busy ? "Submitting..." : page.command}</Button>
          </form>}
        {!connecting && <div className="session-links">
          {view !== "login" ? <RouteLink view="login" navigate={navigate}>Return to sign in</RouteLink> : <>
            <RouteLink view="forgot-password" navigate={navigate}>Forgot password?</RouteLink>
            <RouteLink view="register" navigate={navigate}>Create an account</RouteLink>
            <RouteLink view="confirm-email" navigate={navigate}>Confirm email</RouteLink>
          </>}
          {view === "forgot-password" && <RouteLink view="reset-password" navigate={navigate}>I have a reset token</RouteLink>}
        </div>}
      </Card>
    </main>
  </div>
}

function Security({ auth, end }: { auth: BrowserSession; end: (message: string) => void }) {
  const [confirmation, setConfirmation] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState("")
  async function command(action: "change-password" | "revoke-sessions", body: object, message: string) {
    if (busy) return
    setConfirmation(false); setBusy(true); setError("")
    try {
      await read<void>(auth.send, "/identity/" + action, json("POST", body))
      end(message)
    } catch (failure) { setError(problem(failure)) }
    finally { setBusy(false) }
  }
  return <div className="profile-content">
    {error && <ErrorState>{error}</ErrorState>}
    <form className="policy-form" onSubmit={event => {
      event.preventDefault()
      const fields = Object.fromEntries(new FormData(event.currentTarget))
      event.currentTarget.reset()
      void command("change-password", fields, "Password changed. Sign in with your new password.")
    }}>
      <h2>Change password</h2>
      <Input label="Current password" name="currentPassword" type="password" autoComplete="current-password" required />
      <Input label="New password" name="newPassword" type="password" autoComplete="new-password" required />
      <Button type="submit" variant="primary" disabled={busy}>Change password</Button>
    </form>
    <section className="detail">
      <h2>Active sessions</h2>
      <p>Revoke all sessions for this account, including this one.</p>
      <Button variant="danger" disabled={busy} onClick={() => setConfirmation(true)}>Revoke all sessions</Button>
    </section>
    {confirmation && <ConfirmDialog title="Revoke all sessions?" close={() => setConfirmation(false)}
      confirm={() => void command("revoke-sessions", { sessionId: null }, "Sessions revoked. Sign in to continue.")}>
      <p>You will need to sign in again on each device.</p>
    </ConfirmDialog>}
  </div>
}

export function ProfilePage({ profile, auth, tab, navigate, end }: {
  profile: Profile; auth: BrowserSession; tab: string | null; navigate: Navigate; end: (message: string) => void
}) {
  return <Card><Tabs label="Profile and security" selected={tab === "security" ? tab : "profile"}
    select={key => navigate("profile", "", key === "security" ? key : undefined)} items={[
      { key: "profile", label: "Profile", content: <dl className="facts">
        <div><dt>Display name</dt><dd>{profile.displayName}</dd></div>
        {profile.email && <div><dt>Email</dt><dd>{profile.email}</dd></div>}
        <div><dt>Roles</dt><dd>{profile.roles.join(", ") || "None assigned"}</dd></div>
        <div><dt>Permissions</dt><dd>{profile.permissions.join(", ") || "None assigned"}</dd></div>
      </dl> },
      { key: "security", label: "Security", content: <Security auth={auth} end={end} /> },
    ]} /></Card>
}
