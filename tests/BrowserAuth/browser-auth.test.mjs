import assert from "node:assert/strict";
import { createHash, randomBytes } from "node:crypto";
import test from "node:test";
import { chromium } from "playwright";

const origin = process.env.BANKSPHERE_BROWSER_ORIGIN ?? "https://localhost:7143";
const clientId = "banksphere-browser-harness";
const callback = origin + "/app/auth/callback";
const directories = JSON.parse(process.env.BANKSPHERE_BROWSER_DIRECTORY_GRANTS ?? "{}");
const jwt = token => JSON.parse(Buffer.from(token.split(".")[1], "base64url").toString("utf8"));
const status = (page, message) => page.locator("#status").filter({ hasText: new RegExp("^" + message + "$") }).waitFor();

function credentials(prefix) {
    const email = process.env[`BANKSPHERE_BROWSER_${prefix}_EMAIL`];
    const password = process.env[`BANKSPHERE_BROWSER_${prefix}_PASSWORD`];
    assert.ok(email && password, `Provide the ${prefix} synthetic user's credentials`);
    return { email, password };
}

async function login(page, user, expected = "Signed in") {
    await status(page, "Sign in required");
    await page.getByLabel("Email").fill(user.email);
    await page.getByLabel("Password").fill(user.password);
    const authorization = page.waitForRequest(request => new URL(request.url()).pathname === "/connect/authorize");
    await page.getByRole("button", { name: "Sign in" }).click();
    const parameters = new URL((await authorization).url()).searchParams;
    assert.equal(parameters.get("code_challenge_method"), "S256");
    assert.equal(parameters.get("redirect_uri"), callback);
    assert.match(parameters.get("state"), /^[\w-]{43}$/);
    assert.match(parameters.get("code_challenge"), /^[\w-]{43}$/);
    await status(page, expected);
    assert.equal(page.url(), origin + "/app");
}

function tokenResponse(page) {
    return page.waitForResponse(response => response.url() === origin + "/connect/token" && response.ok())
        .then(response => response.json());
}

async function api(page, path, token, options = {}) {
    const url = new URL(path, origin);
    assert.equal(url.origin, origin);
    return page.evaluate(async ({ path, token, options }) => {
        const response = await fetch(path, {
            ...options, redirect: "error", credentials: "same-origin",
            headers: { ...(token ? { Authorization: "Bearer " + token } : {}), ...options.headers }
        });
        return { status: response.status, text: await response.text() };
    }, { path: url.href, token, options });
}

const json = body => ({ method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify(body) });
const tokenPost = body => ({
    method: "POST", headers: { "Content-Type": "application/x-www-form-urlencoded" },
    body: new URLSearchParams({ client_id: clientId, ...body }).toString()
});

async function assertStorageEmpty(page) {
    assert.deepEqual(await page.evaluate(() => [localStorage.length, sessionStorage.length, document.cookie]), [0, 0, ""]);
}

function authorizeUrl(verifier, redirectUri) {
    const url = new URL("/connect/authorize", origin);
    url.search = new URLSearchParams({
        client_id: clientId, response_type: "code", redirect_uri: redirectUri, scope: "banking",
        code_challenge_method: "S256", code_challenge: createHash("sha256").update(verifier).digest("base64url")
    });
    return url.href;
}

async function authorizationResponse(context, url) {
    const page = await context.newPage();
    try {
        const response = page.waitForResponse(result => result.url() === url);
        await page.goto(url);
        const result = await response;
        return { status: result.status(), location: result.headers().location };
    } finally {
        await page.close();
    }
}

test("Gateway browser authentication and session lifecycle", { timeout: 120_000 }, async () => {
    const reader = credentials("READER");
    const ungranted = credentials("UNGRANTED");
    const unprivileged = credentials("UNPRIVILEGED");
    assert.ok(Object.values(directories).some(ids => Array.isArray(ids) && ids.length > 0),
        "Configure directory routes and at least one exact permitted record ID");
    const browser = await chromium.launch({ channel: process.env.BANKSPHERE_BROWSER_CHANNEL || undefined });
    try {
        const context = await browser.newContext();
        const page = await context.newPage();
        const refreshRequests = [];
        page.on("request", request => {
            if (request.url() === origin + "/connect/token" &&
                new URLSearchParams(request.postData()).get("grant_type") === "refresh_token") refreshRequests.push(request);
        });
        await page.goto(origin + "/app");
        await status(page, "Sign in required");
        const discovery = await api(page, "/.well-known/openid-configuration");
        assert.equal(discovery.status, 200);
        const metadata = JSON.parse(discovery.text);
        assert.equal(metadata.issuer, origin + "/");
        assert.deepEqual(metadata.code_challenge_methods_supported, ["S256"]);
        assert.equal(metadata.jwks_uri, origin + "/.well-known/jwks");
        assert.ok(JSON.parse((await api(page, metadata.jwks_uri)).text).keys.length > 0);
        const foreign = await context.newPage();
        await foreign.route("https://foreign.invalid/", route => route.fulfill({ contentType: "text/html", body: "<title>Foreign origin</title>" }));
        await foreign.goto("https://foreign.invalid/");
        assert.equal(await foreign.evaluate(async url => {
            try { await fetch(url, { credentials: "include" }); return true; }
            catch { return false; }
        }, origin + "/identity/antiforgery"), false);
        await foreign.close();
        assert.equal((await api(page, "/identity/me")).status, 401);
        assert.equal((await api(page, "/identity/me", "invalid")).status, 401);
        assert.equal((await api(page, "/identity/login", null, json(reader))).status, 400);
        const invalidCsrf = json(reader);
        invalidCsrf.headers["X-CSRF-TOKEN"] = "invalid";
        assert.equal((await api(page, "/identity/login", null, invalidCsrf)).status, 400);

        const verifier = randomBytes(32).toString("base64url");
        const rejected = await authorizationResponse(context, authorizeUrl(verifier, callback + "/other"));
        assert.equal(rejected.status, 400);
        assert.equal(rejected.location, undefined);
        await page.goto(origin + "/app/auth/callback?state=bad&code=unsolicited");
        await status(page, "Invalid authorization callback");
        await assertStorageEmpty(page);
        await page.evaluate(() => sessionStorage.setItem("banksphere.oauth.attempt", JSON.stringify({
            state: "expired", verifier: "unused", expiresAt: Date.now() - 1
        })));
        await page.goto(origin + "/app/auth/callback?state=expired&code=unused");
        await status(page, "Invalid authorization callback");
        await assertStorageEmpty(page);

        await page.goto(origin + "/app");
        const initialToken = tokenResponse(page);
        await login(page, reader);
        const first = await initialToken;
        const identity = jwt(first.access_token);
        assert.match(identity.scope, /\bbanking\b/);
        assert.ok(identity.exp > identity.iat && identity.exp - identity.iat <= 300);
        assert.ok([identity.role].flat().includes("banking-reader"));
        assert.ok([identity.permission].flat().includes("banking-reader"));
        const profile = JSON.parse(await page.locator("#profile").textContent());
        assert.equal(profile.id, identity.sub);
        assert.deepEqual(profile.roles.sort(), [identity.role].flat().sort());
        assert.deepEqual(profile.permissions.sort(), [identity.permission].flat().sort());
        await assertStorageEmpty(page);
        for (const [name, sameSite] of [["Identity", "Lax"], ["Csrf", "Strict"]]) {
            const cookie = (await context.cookies()).find(value => value.name === "__Host-BankSphere." + name);
            assert.ok(cookie?.secure && cookie.httpOnly);
            assert.equal(cookie.path, "/");
            assert.equal(cookie.sameSite, sameSite);
        }
        for (const [route, ids] of Object.entries(directories)) {
            const result = await api(page, route, first.access_token);
            assert.equal(result.status, 200, route);
            assert.deepEqual(JSON.parse(result.text).items.map(row => row.id).sort(), [...ids].sort(), route);
        }
        if (directories["/customers"]) {
            await page.getByLabel("Directory", { exact: true }).selectOption("/customers");
            await page.getByRole("button", { name: "Read directory" }).click();
            const result = page.locator("#directory-result").filter({ hasText: "totalCount" });
            await result.waitFor();
            const shown = JSON.parse(await result.textContent());
            assert.deepEqual(shown.ids.sort(), [...directories["/customers"]].sort());
        }
        assert.equal((await api(page, "/api/approvals/pending", first.access_token)).status, 403);

        const issuedCode = await authorizationResponse(context, authorizeUrl(verifier, callback));
        assert.equal(issuedCode.status, 302);
        const code = new URL(issuedCode.location).searchParams.get("code");
        assert.ok(code);
        const wrongExchange = await api(page, "/connect/token", null, tokenPost({
            grant_type: "authorization_code", redirect_uri: callback, code, code_verifier: randomBytes(32).toString("base64url")
        }));
        assert.equal(wrongExchange.status, 400);

        const tampered = await (await browser.newContext()).newPage();
        let tokenRequests = 0;
        tampered.on("request", request => { if (request.url() === origin + "/connect/token") tokenRequests++; });
        await tampered.addInitScript(() => {
            const url = new URL(location.href);
            if (url.pathname === "/app/auth/callback" && url.searchParams.has("code")) {
                url.searchParams.set("state", "changed");
                history.replaceState(null, "", url);
            }
        });
        await tampered.goto(origin + "/app");
        await login(tampered, reader, "Invalid authorization callback");
        assert.equal(tokenRequests, 0);
        await tampered.context().close();

        const rotation = tokenResponse(page);
        await page.evaluate(() => {
            const button = document.querySelector("#refresh");
            button.click();
            button.click();
        });
        const rotated = await rotation;
        await status(page, "Signed in");
        assert.equal(refreshRequests.length, 1);
        assert.ok(rotated.refresh_token && rotated.refresh_token !== first.refresh_token, "Refresh credential did not rotate");
        const replay = await api(page, "/connect/token", null, tokenPost({
            grant_type: "refresh_token", refresh_token: first.refresh_token
        }));
        assert.equal(replay.status, 400);
        assert.equal(JSON.parse(replay.text).error, "invalid_grant");
        assert.equal((await api(page, "/identity/me", rotated.access_token)).status, 401);

        const restoration = tokenResponse(page);
        await page.reload();
        await status(page, "Signed in");
        const restored = await restoration;
        assert.equal(jwt(restored.access_token).sub, identity.sub);
        assert.notEqual(jwt(restored.access_token).sid, identity.sid);
        await assertStorageEmpty(page);

        for (const [user, expectedStatus] of [[ungranted, 200], [unprivileged, 403]]) {
            const other = await (await browser.newContext()).newPage();
            await other.goto(origin + "/app");
            const otherSession = tokenResponse(other);
            await login(other, user);
            const otherToken = (await otherSession).access_token;
            assert.notEqual(jwt(otherToken).sub, identity.sub);
            for (const path of Object.keys(directories)) {
                const directory = await api(other, path, otherToken);
                assert.equal(directory.status, expectedStatus, path);
                if (expectedStatus === 200) assert.deepEqual(JSON.parse(directory.text).items, [], path);
            }
            if (expectedStatus === 200 && directories["/customers"]?.[0]) {
                const detail = await api(other, "/customers/" + directories["/customers"][0], otherToken);
                assert.equal(detail.status, 404);
            }
            const revoke = await api(other, "/identity/revoke-sessions", otherToken,
                json({ sessionId: jwt(restored.access_token).sid }));
            assert.equal(revoke.status, 404);
            assert.equal((await api(other, "/identity/revoke-sessions", otherToken, json({}))).status, 204);
            await other.reload();
            await status(other, "Sign in required");
            await other.context().close();
        }

        await page.getByRole("button", { name: "Sign out" }).click();
        await status(page, "Signed out");
        assert.equal((await api(page, "/identity/me", restored.access_token)).status, 401);
        assert.equal((await context.cookies()).some(cookie => cookie.name === "__Host-BankSphere.Identity"), false);
        await page.reload();
        await status(page, "Sign in required");
        await assertStorageEmpty(page);
    } finally {
        await browser.close();
    }
});
