# Browser authentication through the Gateway

The browser uses one HTTPS origin. The application shell owns `/app` and the callback is `/app/auth/callback`. The Gateway owns `/.well-known/openid-configuration`, `/.well-known/jwks`, `/connect/*` and the existing Identity and banking routes. Keep the public issuer at the HTTPS root, including its trailing slash. The harness uses BankSphere Identity. An Entra browser sign-in requires an approved Entra application and tenant deployment.

| Setting | Local browser harness | Deployment contract |
| --- | --- | --- |
| Browser and Gateway origin | `https://localhost:7143` | Approved canonical HTTPS origin |
| Public issuer | `https://localhost:7143/` | Same origin with trailing slash in Identity, Gateway and BankSphere JWT validators |
| Internal session validation | Aspire private HTTPS Identity endpoint | Set `Authentication__SessionCheckOrigin` to private HTTPS Identity on each validator |
| Public client | `banksphere-browser-harness` | Dedicated public client with its approved identifier |
| Exact redirect URI | `https://localhost:7143/app/auth/callback` | Approved origin followed by `/app/auth/callback` |
| Identity upstream | `https://localhost:7100` | Private, certificate-validated HTTPS |

Register the deployment's client in `Identity__Clients__0__ClientId` and its callback in `Identity__Clients__0__RedirectUris__0`. Use a separate client for direct-service tooling. Configure `AllowedHosts` and serve frontend assets and the callback under the same exact HTTPS origin. Keep CORS origins empty for same-origin use. When another client requires CORS, register only its exact approved HTTPS origin. Configure explicit proxy IPs at each hop and have ingress overwrite forwarded IP and scheme. Identity's HTTPS upstream can leave `Identity:TrustedProxies` unset. Keep public discovery and JWKS URLs reachable from JWT validators. Verify that ingress and telemetry omit OAuth query strings, credentials, cookies and authorization headers from logs.

## Sequence

1. Load same-origin discovery and verify the exact issuer, authorization endpoint, token endpoint and JWKS URL. The harness requires S256.
2. Try a top-level authorization request with `prompt=none` on opening or reloading `/app`. Generate a random state and PKCE verifier and place them in tab-scoped session storage with a two-minute expiry. Submit the SHA-256 challenge. Identity validates the client, exact callback, PKCE method and Identity cookie. A missing or invalid cookie yields a redirect with `login_required`.
3. If prompted to sign in, fetch `GET /identity/antiforgery` and send its request token in `X-CSRF-TOKEN` on `POST /identity/login` with the same-origin CSRF cookie. Identity validates credentials and MFA when configured, issues the Identity cookie, and returns 204. Start a fresh PKCE authorization request.
4. On callback, consume the pending attempt once, remove the callback query from browser history, and reject missing, expired, duplicate or mismatched state. Reject a conflicting issuer or a mixed code and error response. Exchange a valid code at `POST /connect/token` with the original verifier, client ID and redirect URI.
5. Hold access and refresh tokens in memory. Forward the access token explicitly as a Bearer credential. Load `GET /identity/me` for current profile roles and permissions. Banking access additionally requires the token's banking scope and downstream exact resource grants. Directory results reflect effective read grants. Downstream mutations independently enforce write grants.
6. Use a single in-flight refresh per tab, replace the rotated credential as a pair, and clear session state on failure. Retry a safe read at most once after successful refresh. Each new authorization attempt gets its own token family. Reload restores through the Identity cookie with a fresh code exchange while the cookie is valid.
7. Send the Bearer token and same-origin cookie to `POST /identity/logout`. A 204 revokes that token family and deletes the browser cookie. Clear in-memory data. `POST /identity/revoke-sessions` with an empty JSON object revokes all of the current user's families and invalidates outstanding login cookies via the security stamp. A replayed refresh token revokes only its own family.

Both cookies are host-only, Secure, HttpOnly and scoped to `/`. The antiforgery cookie uses SameSite Strict. The Identity cookie uses SameSite Lax and has a non-sliding 10-minute ticket. Authorization codes last two minutes. Access JWTs last five minutes and are checked against the session store. The refresh family has a 30-day absolute expiry. Rotated refresh credentials are single-use. The SQL-backed lock serializes redemption across Identity instances. Keep tokens, profile data and passwords out of durable browser storage. The harness discards the ID token and derives application access from the validated access token and backend responses.

## Running the harness

Set `Gateway__EnableBrowserAuthHarness=true` before running `scripts/Start-LocalStack.ps1` in Development. Aspire assigns the Gateway port 7143 and injects the matching issuer and callback. If that port is in use, set `Gateway__BrowserAuthHarnessPort` and update browser and Postman URLs. The ordinary Aspire launch retains its direct Identity issuer. The Gateway serves the harness only in Development with explicit opt-in.

For a disposable local browser-test run, set `Gateway__RateLimits__authentication__PermitLimit=120` and `Identity__RateLimit__PermitLimit=120` before launch. The runner sends several users' requests through the same local IP in quick succession.

Use three confirmed synthetic users. Give two the `banking-reader` role. Configure exact directory read grants for one with `BankingResources__Subjects__<subject-guid>__Read__Customers__0` and corresponding settings for any other directory under test. Leave the second reader without resource grants and the third user without banking roles. [Identity provisioning](../identity.md) · [Resource authorization](04-roles-permissions.md)

The harness's **Read directory** probe displays the authorized record IDs and total count for the selected directory and page. Use the local development CLI to assign exact grants before opening a browser session. [Development resource provisioning](../resource-authorization.md#development-personas-and-exact-grants)

In `tests/BrowserAuth`, use Node.js 24 and run `npm ci` and `npx playwright install chromium`, or set `BANKSPHERE_BROWSER_CHANNEL=chrome` or `msedge` to use an installed Chromium browser. Trust the HTTPS development certificate in the browser. Provide the test user's email and password with the `BANKSPHERE_BROWSER_READER_EMAIL` and `BANKSPHERE_BROWSER_READER_PASSWORD` environment variables, and repeat for `UNGRANTED` and `UNPRIVILEGED`. Set `BANKSPHERE_BROWSER_DIRECTORY_GRANTS` to a JSON object mapping directory URL paths to arrays of exact expected record IDs. Set `BANKSPHERE_BROWSER_ORIGIN` for a custom origin. Run `npm test` with disposable Identity data because the runner revokes synthetic user sessions.

## Verification

On 2 December 2026, Playwright passed in Chrome against the real Gateway, Identity, Customers, Accounts and Transactions services running on Kestrel with disposable SQL Server databases. It verified public discovery and JWKS, PKCE and state rejection, the cookie attributes, CSRF, effective profile claims and exact directory grants, refresh rotation and replay, reload, logout and cross-user revocation boundaries.

Newman passed discovery, JWKS and the authentication and role-based authorization workflow in both Gateway and direct routing modes.

The full Aspire launch was interrupted when the local Docker engine failed during startup. Staging acceptance still requires approved ingress and resource grants, browser verification after the Identity ticket expires, browser behavior after a role change, and the deployed Entra tenant allowlist. G01 stays open.

## Final baseline evidence

Gateway and Identity automated checks passed. The full authenticated browser round trip and ingress acceptance were unavailable in this run because the Aspire host and its container dependencies were unavailable. See the [readiness results](README.md#verification).
