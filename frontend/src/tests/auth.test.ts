// @vitest-environment jsdom
import { afterEach, describe, expect, it, vi } from "vitest"
import { BrowserSession, allows } from "../features/session/auth"

const profile = { id: "reader", displayName: "Reader", roles: ["banking-reader", "fraud-reviewer"], permissions: ["banking-reader"] }
const origin = location.origin
const callback = "/app/auth/callback"
const token = (suffix: string) => Response.json({
  token_type: "Bearer", access_token: "at-" + suffix, refresh_token: "rt-" + suffix, expires_in: 300
})
afterEach(() => {
  vi.unstubAllGlobals()
  sessionStorage.clear()
  history.replaceState(null, "", "/")
})

function attempt(state = "expected") {
  document.head.innerHTML = '<meta name="banksphere-client" content="banksphere-workspace">'
  sessionStorage.setItem("banksphere.workspace.pkce", JSON.stringify({
    state, verifier: "verifier", expiry: Date.now() + 60_000, returnTo: "?view=investigations"
  }))
  history.replaceState(null, "", callback + "?state=expected&code=code")
}

describe("Gateway session", () => {
  it("rejects mismatched callbacks before sending credentials", async () => {
    attempt("different")
    const fetch = vi.fn()
    vi.stubGlobal("fetch", fetch)
    await expect(new BrowserSession(vi.fn()).initialize()).rejects.toThrow("could not be verified")
    expect(fetch).not.toHaveBeenCalled()
    expect(location.search).toBe("")
    expect(sessionStorage.length).toBe(0)
  })

  it("refreshes safe reads only, keeps tokens in memory, and preserves Gateway denials", async () => {
    attempt()
    const seen: string[] = []
    const fetch = vi.fn(async (url: URL, init: RequestInit) => {
      expect(url.origin).toBe(origin)
      const authorization = new Headers(init.headers).get("Authorization")
      if (url.pathname === "/.well-known/openid-configuration") return Response.json({
        issuer: origin + "/", authorization_endpoint: origin + "/connect/authorize",
        token_endpoint: origin + "/connect/token", jwks_uri: origin + "/.well-known/jwks",
        code_challenge_methods_supported: ["S256"]
      })
      if (url.pathname === "/connect/token") {
        const form = init.body as URLSearchParams
        if (form.get("grant_type") === "authorization_code") {
          expect(form.get("code_verifier")).toBe("verifier")
          return token("first")
        }
        expect(form.get("refresh_token")).toBe("rt-first")
        return token("second")
      }
      if (url.pathname === "/identity/me") {
        expect(authorization).toBe("Bearer at-first")
        return Response.json(profile)
      }
      seen.push(String(authorization))
      if (init.method === "DELETE") return new Response(null, { status: 401 })
      return new Response(null, { status: authorization === "Bearer at-first" ? 401 : 403 })
    })
    vi.stubGlobal("fetch", fetch)
    const ended = vi.fn()
    const session = new BrowserSession(ended)
    expect(await session.initialize()).toEqual(profile)
    expect(allows(profile, "banking-reader")).toBe(true)
    expect(allows(profile, "fraud-reviewer")).toBe(false)
    expect(location.search).toBe("?view=investigations")
    expect(sessionStorage.length).toBe(0)
    expect(localStorage.length).toBe(0)
    await expect(session.send("https://outside.example/")).rejects.toThrow("Unexpected Gateway origin")
    expect((await session.send("/api/ai/sessions")).status).toBe(403)
    expect(seen).toEqual(["Bearer at-first", "Bearer at-second"])
    expect((await session.send("/api/ai/sessions/id?revision=2", { method: "DELETE" })).status).toBe(401)
    expect(seen).toEqual(["Bearer at-first", "Bearer at-second", "Bearer at-second"])
    expect(ended).toHaveBeenCalledOnce()
  })
})

it("coalesces concurrent refreshes and ends the session when rotation fails", async () => {
  attempt()
  let refreshes = 0
  let rejectRefresh: (reason: Error) => void = () => {}
  const rotation = new Promise<Response>((_, reject) => { rejectRefresh = reject })
  vi.stubGlobal("fetch", vi.fn(async (url: URL, init: RequestInit) => {
    if (url.pathname === "/.well-known/openid-configuration") return Response.json({
      issuer: origin + "/", authorization_endpoint: origin + "/connect/authorize",
      token_endpoint: origin + "/connect/token", jwks_uri: origin + "/.well-known/jwks",
      code_challenge_methods_supported: ["S256"],
    })
    if (url.pathname === "/connect/token") {
      if ((init.body as URLSearchParams).get("grant_type") === "authorization_code") return token("first")
      refreshes++
      return rotation
    }
    if (url.pathname === "/identity/me") return Response.json(profile)
    return new Response(null, { status: 401 })
  }))
  const ended = vi.fn()
  const session = new BrowserSession(ended)
  await session.initialize()
  const pending = Promise.allSettled([session.send("/api/first"), session.send("/api/second")])
  await vi.waitFor(() => expect(refreshes).toBe(1))
  rejectRefresh(new Error("Rotation rejected"))
  expect((await pending).map(result => result.status)).toEqual(["rejected", "rejected"])
  expect(refreshes).toBe(1)
  expect(ended).toHaveBeenCalledOnce()
  await expect(session.send("/api/third")).rejects.toThrow("Session ended")
})
