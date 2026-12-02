const clientId = "banksphere-browser-harness";
const callbackPath = "/app/auth/callback";
const redirectUri = location.origin + callbackPath;
const attemptKey = "banksphere.oauth.attempt";
const form = document.querySelector("#login");
const status = document.querySelector("#status");
const session = document.querySelector("#session");
const profile = document.querySelector("#profile");
const refreshButton = document.querySelector("#refresh");
const logoutButton = document.querySelector("#logout");
const directory = document.querySelector("#directory");
const directoryPage = document.querySelector("#directory-page");
const directoryButton = document.querySelector("#directory-read");
const directoryResult = document.querySelector("#directory-result");
let metadata;
let tokens;
let refreshInFlight;
let leaving = false;

function show(message, canSignIn = false) {
    status.textContent = message;
    form.hidden = !canSignIn;
    session.hidden = !tokens;
    if (!tokens) {
        profile.textContent = "";
        directoryResult.textContent = "";
    }
}

function base64Url(bytes) {
    return btoa(String.fromCharCode(...bytes)).replaceAll("+", "-").replaceAll("/", "_").replace(/=+$/, "");
}

function random() {
    return base64Url(crypto.getRandomValues(new Uint8Array(32)));
}

async function request(path, options = {}) {
    const url = new URL(path, location.origin);
    if (url.origin !== location.origin) throw new Error("Unexpected request origin");
    return fetch(url, { ...options, credentials: "same-origin", redirect: "error", cache: "no-store" });
}

async function discover() {
    const response = await request("/.well-known/openid-configuration");
    if (!response.ok) throw new Error("Discovery failed");
    const data = await response.json();
    if (data.issuer !== location.origin + "/" ||
        data.authorization_endpoint !== location.origin + "/connect/authorize" ||
        data.token_endpoint !== location.origin + "/connect/token" ||
        data.jwks_uri !== location.origin + "/.well-known/jwks" ||
        !data.code_challenge_methods_supported?.includes("S256")) {
        throw new Error("Unexpected provider configuration");
    }
    return data;
}

async function authorize(silent) {
    const state = random();
    const verifier = random();
    const challenge = base64Url(new Uint8Array(await crypto.subtle.digest("SHA-256", new TextEncoder().encode(verifier))));
    const url = new URL(metadata.authorization_endpoint);
    url.search = new URLSearchParams({
        client_id: clientId, redirect_uri: redirectUri, response_type: "code", response_mode: "query",
        scope: "openid offline_access banking", state, code_challenge: challenge, code_challenge_method: "S256",
        ...(silent ? { prompt: "none" } : {})
    });
    sessionStorage.setItem(attemptKey, JSON.stringify({ state, verifier, expiresAt: Date.now() + 120_000 }));
    location.replace(url);
}

async function redeem(parameters) {
    const response = await request(metadata.token_endpoint, {
        method: "POST",
        body: new URLSearchParams({ client_id: clientId, ...parameters })
    });
    if (!response.ok) throw new Error("Token exchange failed");
    const data = await response.json();
    if (data.token_type?.toLowerCase() !== "bearer" || !data.access_token || !data.refresh_token ||
        !Number.isFinite(data.expires_in) || data.expires_in <= 0) throw new Error("Unexpected token response");
    return { access: data.access_token, refresh: data.refresh_token, expiresAt: Date.now() + 1000 * data.expires_in };
}

function refresh() {
    if (!tokens) return Promise.reject(new Error("No session"));
    if (refreshInFlight) return refreshInFlight;
    const previous = tokens;
    refreshInFlight = redeem({ grant_type: "refresh_token", refresh_token: previous.refresh })
        .then(next => {
            if (next.refresh === previous.refresh || tokens !== previous) throw new Error("Invalid refresh");
            tokens = next;
        })
        .catch(error => {
            tokens = undefined;
            show("Session ended. Sign in again.", true);
            throw error;
        })
        .finally(() => { refreshInFlight = undefined; });
    return refreshInFlight;
}

async function authenticated(path, method = "GET") {
    if (refreshInFlight) await refreshInFlight;
    if (!tokens) throw new Error("No session");
    if (tokens.expiresAt <= Date.now() + 5000) await refresh();
    const used = tokens;
    const send = () => request(path, { method, headers: { Authorization: "Bearer " + tokens.access } });
    const response = await send();
    if (response.status !== 401 || method !== "GET") return response;
    if (tokens === used) await refresh();
    return send();
}

async function loadProfile() {
    const response = await authenticated("/identity/me");
    if (!response.ok) throw new Error("Profile could not be loaded");
    const user = await response.json();
    if (leaving || !tokens) return;
    profile.textContent = JSON.stringify({ id: user.id, roles: user.roles, permissions: user.permissions }, null, 2);
    show("Signed in");
}

async function completeCallback() {
    const parameters = new URLSearchParams(location.search);
    const saved = sessionStorage.getItem(attemptKey);
    sessionStorage.removeItem(attemptKey);
    history.replaceState(null, "", "/app");
    const attempt = saved ? JSON.parse(saved) : null;
    const states = parameters.getAll("state");
    if (!attempt || Date.now() >= attempt.expiresAt || states.length !== 1 || states[0] !== attempt.state ||
        parameters.getAll("iss").length > 1 || (parameters.has("iss") && parameters.get("iss") !== metadata.issuer)) {
        show("Invalid authorization callback", true);
        return;
    }
    const codes = parameters.getAll("code");
    const errors = parameters.getAll("error");
    if (codes.length === 0 && errors.length === 1 && errors[0] === "login_required") {
        show("Sign in required", true);
        return;
    }
    if (codes.length !== 1 || !codes[0] || errors.length !== 0) {
        show("Authorization failed", true);
        return;
    }
    tokens = await redeem({
        grant_type: "authorization_code", code: codes[0], code_verifier: attempt.verifier, redirect_uri: redirectUri
    });
    await loadProfile();
}

form.addEventListener("submit", async event => {
    event.preventDefault();
    const fields = new FormData(form);
    form.reset();
    show("Signing in");
    try {
        const csrf = await request("/identity/antiforgery");
        if (!csrf.ok) throw new Error("Antiforgery request failed");
        const { requestToken, headerName } = await csrf.json();
        if (headerName !== "X-CSRF-TOKEN" || !requestToken) throw new Error("Unexpected antiforgery response");
        const login = await request("/identity/login", {
            method: "POST",
            headers: { "Content-Type": "application/json", [headerName]: requestToken },
            body: JSON.stringify(Object.fromEntries(fields))
        });
        if (login.status !== 204) throw new Error("Login failed");
        await authorize(false);
    } catch {
        show("Sign-in failed", true);
    }
});

refreshButton.addEventListener("click", async () => {
    if (leaving) return;
    show("Refreshing session");
    try {
        await refresh();
        await loadProfile();
    } catch {
        tokens = undefined;
        show("Session ended. Sign in again.", true);
    }
});

directoryButton.addEventListener("click", async () => {
    if (leaving || !tokens || !directoryPage.reportValidity()) return;
    directoryButton.disabled = true;
    directoryResult.textContent = "Reading directory";
    try {
        const query = new URLSearchParams({ pageNumber: directoryPage.value });
        const response = await authenticated(directory.value + "?" + query);
        const page = response.ok ? await response.json() : null;
        if (leaving || !tokens) return;
        directoryResult.textContent = page
            ? JSON.stringify({ totalCount: page.totalCount, ids: page.items.map(row => row.id) }, null, 2)
            : `Directory request returned ${response.status}`;
    } catch {
        if (tokens && !leaving) directoryResult.textContent = "Directory could not be loaded";
    } finally {
        directoryButton.disabled = false;
    }
});

logoutButton.addEventListener("click", async () => {
    if (leaving) return;
    leaving = true;
    try {
        const response = await authenticated("/identity/logout", "POST");
        if (response.status !== 204) throw new Error("Logout failed");
        tokens = undefined;
        show("Signed out", true);
    } catch {
        tokens = undefined;
        show("Sign-out could not be confirmed. Sign in again to retry.", true);
    } finally {
        leaving = false;
        sessionStorage.removeItem(attemptKey);
    }
});

addEventListener("pagehide", () => { tokens = undefined; });
addEventListener("pageshow", event => { if (event.persisted) location.reload(); });

try {
    metadata = await discover();
    if (location.pathname === callbackPath) await completeCallback();
    else await authorize(true);
} catch {
    tokens = undefined;
    sessionStorage.removeItem(attemptKey);
    if (location.pathname === callbackPath) history.replaceState(null, "", "/app");
    show("Session initialization failed. Reload to retry.");
}
