import { checked, ensure, json, type Send } from "../../shared/api/api"

export type Profile = { id: string; displayName: string; email?: string; roles: string[]; permissions: string[] }
type Tokens = { access: string; refresh: string; expiry: number }
const callback = "/app/auth/callback"
const attemptKey = "banksphere.workspace.pkce"
const base64 = (bytes: Uint8Array) => btoa(String.fromCharCode(...bytes)).replaceAll("+", "-").replaceAll("/", "_").replace(/=+$/, "")
const random = () => base64(crypto.getRandomValues(new Uint8Array(32)))

function returnQuery(search: string) {
  const input = new URLSearchParams(search)
  const output = new URLSearchParams()
  for (const key of ["view", "case", "id", "tab"]) {
    const value = input.get(key)
    if (value && /^[a-z0-9-]{1,80}$/i.test(value)) output.set(key, value)
  }
  const filter = input.get("filter")
  if (filter && filter.length <= 500) output.set("filter", filter)
  return output.size ? "?" + output : ""
}

export class BrowserSession {
  private tokens?: Tokens
  private refreshing?: Promise<void>
  private generation = 0

  constructor(private readonly ended: () => void) {}

  private request(path: string, init?: RequestInit) {
    const url = new URL(path, location.origin)
    if (url.origin !== location.origin) throw new Error("Unexpected Gateway origin")
    return fetch(url, { ...init, credentials: "same-origin", redirect: "error", cache: "no-store" })
  }

  private get clientId() {
    const id = document.querySelector<HTMLMetaElement>('meta[name="banksphere-client"]')?.content
    if (!id) throw new Error("Browser client is missing")
    return id
  }

  private async discover() {
    const data = await checked(await this.request("/.well-known/openid-configuration")).json()
    if (data.issuer !== location.origin + "/" ||
      data.authorization_endpoint !== location.origin + "/connect/authorize" ||
      data.token_endpoint !== location.origin + "/connect/token" ||
      data.jwks_uri !== location.origin + "/.well-known/jwks" ||
      !data.code_challenge_methods_supported?.includes("S256")) throw new Error("Unexpected identity provider")
    return data
  }

  private async authorize(silent: boolean, returnTo: string) {
    const metadata = await this.discover()
    const state = random()
    const verifier = random()
    const challenge = base64(new Uint8Array(await crypto.subtle.digest("SHA-256", new TextEncoder().encode(verifier))))
    const params = new URLSearchParams({ client_id: this.clientId, redirect_uri: location.origin + callback,
      response_type: "code", response_mode: "query", scope: "openid offline_access banking", state,
      code_challenge_method: "S256", code_challenge: challenge })
    if (silent) params.set("prompt", "none")
    sessionStorage.setItem(attemptKey, JSON.stringify({ state, verifier, returnTo: returnQuery(returnTo), expiry: Date.now() + 120000 }))
    location.replace(metadata.authorization_endpoint + "?" + params)
  }

  private async redeem(form: Record<string, string>): Promise<Tokens> {
    const data = await checked(await this.request("/connect/token", { method: "POST",
      body: new URLSearchParams({ ...form, client_id: this.clientId }) })).json()
    if (data.token_type?.toLowerCase() !== "bearer" || !data.access_token || !data.refresh_token ||
      !Number.isFinite(data.expires_in) || data.expires_in <= 0) throw new Error("Invalid token response")
    return { access: data.access_token, refresh: data.refresh_token, expiry: Date.now() + 1000 * data.expires_in }
  }

  async initialize(): Promise<Profile | null> {
    if (location.pathname !== callback) {
      await this.authorize(true, location.search)
      return null
    }
    const query = new URLSearchParams(location.search)
    const raw = sessionStorage.getItem(attemptKey)
    sessionStorage.removeItem(attemptKey)
    history.replaceState(null, "", "/app")
    const attempt = raw ? JSON.parse(raw) : null
    const state = query.getAll("state")
    const issuers = query.getAll("iss")
    if (!attempt || Date.now() >= attempt.expiry || state.length !== 1 || state[0] !== attempt.state ||
      issuers.length > 1 || (issuers.length === 1 && issuers[0] !== location.origin + "/")) {
      throw new Error("The sign-in response could not be verified.")
    }
    if (typeof attempt.returnTo === "string" && attempt.returnTo.startsWith("?")) {
      history.replaceState(null, "", "/app" + returnQuery(attempt.returnTo))
    }
    const codes = query.getAll("code")
    const errors = query.getAll("error")
    if (!codes.length && errors.length === 1 && errors[0] === "login_required") return null
    if (codes.length !== 1 || !codes[0] || errors.length) throw new Error("Authorization failed.")
    await this.discover()
    this.tokens = await this.redeem({ grant_type: "authorization_code", code: codes[0],
      code_verifier: attempt.verifier, redirect_uri: location.origin + callback })
    try { return await checked(await this.send("/identity/me")).json() }
    catch (error) { this.clear(); throw error }
  }

  async login(fields: FormData) {
    await this.identityCommand("login", Object.fromEntries(fields))
    await this.authorize(false, new URLSearchParams(location.search).get("view") === "login" ? "" : location.search)
  }

  async identityCommand(action: "login" | "register" | "confirm-email" | "forgot-password" | "reset-password", body: Record<string, FormDataEntryValue>) {
    const options = json("POST", body)
    if (action === "login" || action === "register") {
      const csrf = await checked(await this.request("/identity/antiforgery")).json()
      if (csrf.headerName !== "X-CSRF-TOKEN" || !csrf.requestToken) throw new Error("Invalid antiforgery response")
      const headers = new Headers(options.headers)
      headers.set(csrf.headerName, csrf.requestToken)
      options.headers = headers
    }
    await ensure(await this.request("/identity/" + action, options))
  }

  clear() {
    this.generation++
    this.tokens = undefined
    this.ended()
  }

  private async refresh() {
    if (this.refreshing) return this.refreshing
    const old = this.tokens
    if (!old) throw new Error("Session ended")
    const generation = this.generation
    this.refreshing = this.redeem({ grant_type: "refresh_token", refresh_token: old.refresh })
      .then(tokens => {
        if (generation !== this.generation || tokens.refresh === old.refresh) throw new Error("Invalid refresh")
        this.tokens = tokens
      })
      .catch(error => { if (generation === this.generation) this.clear(); throw error })
      .finally(() => { this.refreshing = undefined })
    return this.refreshing
  }

  send: Send = async (path, init = {}) => {
    if (this.refreshing) await this.refreshing
    if (!this.tokens) throw new Error("Session ended")
    if (this.tokens.expiry <= Date.now() + 5000) await this.refresh()
    const old = this.tokens
    const send = () => {
      init.signal?.throwIfAborted()
      if (!this.tokens) throw new Error("Session ended")
      const headers = new Headers(init.headers)
      headers.set("Authorization", "Bearer " + this.tokens.access)
      return this.request(path, { ...init, headers })
    }
    const response = await send()
    if (response.status !== 401) return response
    if (init.method && init.method !== "GET") { this.clear(); return response }
    await response.body?.cancel()
    if (this.tokens === old) await this.refresh()
    const retry = await send()
    if (retry.status === 401) this.clear()
    return retry
  }

  async logout() {
    try { checked(await this.send("/identity/logout", { method: "POST" })) }
    finally { this.clear() }
  }
}

export function allows(profile: Profile, role: string) {
  return profile.roles.includes(role) && profile.permissions.includes(role)
}
