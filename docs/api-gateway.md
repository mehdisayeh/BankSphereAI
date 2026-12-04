# BankSphere API Gateway

BankSphere.Gateway is the HTTPS entry point for the banking operations
frontend. It uses YARP, Aspire service discovery and the existing BankSphere
service defaults. The Gateway validates credentials and applies a
method-and-path allowlist. The destination owns business and resource-level
authorization.

- `src/Gateway/BankSphere.Gateway/Program.cs` starts the application.
- `GatewayRoutes.cs` defines the method and path allowlist, clusters, health
  probes and route timeouts.
- `GatewayExtensions.cs` configures authentication, forwarding, rate limits,
  CORS, correlation, ProblemDetails and health endpoints.
- `tests/Integration/BankSphere.Gateway.IntegrationTests` uses controlled
  HTTP and HTTPS destinations and locally signed test JWTs.

## Routes and destinations

Each cluster uses the Aspire name shown below. Paths and queries pass through
unchanged unless the table specifies a rewrite. Each route ID parameter is a
GUID.

| Aspire destination | Method | Gateway path | Authorization |
| --- | --- | --- | --- |
| banksphere-identity-api | GET | `/.well-known/openid-configuration`, `/.well-known/jwks`, `/identity/antiforgery` | Anonymous |
| banksphere-identity-api | GET | `/connect/authorize` | Identity browser session checked downstream |
| banksphere-identity-api | POST | `/connect/token`, `/identity/register`, `/identity/login`, `/identity/confirm-email`, `/identity/forgot-password`, `/identity/reset-password` | Identity verifies protocol or request credentials |
| banksphere-identity-api | GET | `/identity/me`, `/identity/sessions/validate` | Bearer |
| banksphere-identity-api | POST | `/identity/change-password`, `/identity/revoke-sessions`, `/identity/logout` | Bearer |
| banksphere-customers-api | POST | `/customers` | banking-operator |
| banksphere-customers-api | GET | `/customers`, `/customers/{id}`, `/customers/{id}/eligibility` | banking-reader |
| banksphere-customers-api | PUT | `/customers/{id}/contact` | banking-operator |
| banksphere-accounts-api | POST | `/accounts` | banking-operator |
| banksphere-accounts-api | GET | `/accounts`, `/accounts/{id}`, `/customers/{customerId}/accounts` | banking-reader |
| banksphere-transactions-api | GET | `/transactions`, `/transactions/{id}`, `/customers/{customerId}/transactions`, `/accounts/{accountId}/transactions` | banking-reader |
| banksphere-transactions-api | POST | `/simulation/transactions` | simulator |
| banksphere-fraudinvestigation-api | POST | `/investigations`, `/investigations/{id}/evidence`, `/investigations/{id}/reviews` | banking-operator |
| banksphere-fraudinvestigation-api | GET | `/investigations/{id}` | banking-reader |
| banksphere-fraudinvestigation-api | POST | `/investigations/{id}/decisions` | fraud-reviewer |
| banksphere-compliance-api | POST | `/compliance-cases` | compliance-officer |
| banksphere-compliance-api | GET | `/compliance-cases/{id}` | compliance-officer |
| banksphere-compliance-api | GET | `/compliance-cases` | compliance-officer |
| banksphere-compliance-api | GET | `/customers/{customerId}/compliance-cases` | compliance-officer |
| banksphere-creditassessment-api | POST | `/credit-applications` | banking-operator |
| banksphere-creditassessment-api | GET | `/credit-applications/{id}/status` | banking-reader |
| banksphere-ai-api | GET | `/api/ai` rewrites to `/` | Anonymous diagnostic |
| banksphere-ai-api | POST | `/api/ai/chat`, `/api/ai/chat/stream`, `/api/ai/sessions`, `/api/ai/sessions/{id}/chat` | banking-reader |
| banksphere-ai-api | GET | `/api/ai/sessions/{id}` | banking-reader |
| banksphere-ai-api | POST | `/api/fraud-cases/{id}/analyze`, `/api/investigations/{id}/start`, `/api/investigations/{id}/decision` | banking-reader and fraud-reviewer |
| banksphere-ai-api | GET | `/api/fraud-cases/{id}/analysis`, `/api/investigations/{id}/status`, `/api/investigations/{id}/report` | banking-reader and fraud-reviewer |
| banksphere-ai-api | GET | `/api/approvals/pending`, `/api/approvals/{id}` | banking-reader and fraud-reviewer |
| banksphere-ai-api | POST | `/api/approvals/{id}/approve`, `/api/approvals/{id}/reject`, `/api/approvals/{id}/request-evidence` | banking-reader and fraud-reviewer |
| banksphere-ai-api | POST | `/api/knowledge/documents` | banking-reader and compliance-officer |
| banksphere-ai-api | GET | `/api/knowledge/documents`, `/api/knowledge/documents/{id}`, `/api/knowledge/documents/{id}/status` | banking-reader |
| banksphere-ai-api | PATCH | `/api/knowledge/documents/{id}/metadata`, `/api/knowledge/documents/{id}/lifecycle` | banking-reader and compliance-officer |
| banksphere-ai-api | POST | `/api/knowledge/documents/{id}/reindex` | banking-reader and compliance-officer |
| banksphere-ai-api | DELETE | `/api/knowledge/documents/{id}` | banking-reader and compliance-officer |
| banksphere-ai-api | POST | `/api/ai/copilot/stream` | banking-reader at Gateway, exact entity read grant and entity role in AI |
| banksphere-ai-api | POST | `/api/knowledge/search`, `/api/knowledge/ask` | banking-reader |
| Gateway | GET | `/health/live`, `/health/ready` | Anonymous, status only |
| Gateway | GET | `/openapi` | Development opt-in, banking-reader |
| Each API | GET | `/openapi/{service}.json` rewrites to `/swagger/v1/swagger.json` | Development opt-in, banking-reader |

The development route index lists the method, path, cluster and Gateway
authorization policy. The raw schema documents use the cluster keys
`identity`, `customers`, `accounts`, `transactions`, `fraudinvestigation`,
`compliance`, `creditassessment` and `ai`. They preserve original downstream
schemas and can include downstream-only endpoints. The allowlist excludes
MCP, A2A, workers, direct downstream health and Swagger paths, and the
integration reads `fraud-risk`, `fraud-history`, `analysis-evidence`,
`analysis-status`, `mcp-evidence` and `mcp-summary`.

## Authentication and transport security

The Gateway reuses BankSphere.Security. In BankSphere mode it validates RS256
signatures, issuer, audience, lifetime and access token type, and verifies
that the Identity session is current. The shared Entra configuration is also
supported. Named banking policies enforce the role, permission and banking
scope. Invalid or missing credentials receive 401 and a Bearer challenge.
Authenticated principals with insufficient access receive 403. Downstream
services retain authentication and enforce resource grants, workflow rules
and ownership.

Identity receives the original Bearer token, cookie, CSRF header, form content
and query. Secure cookies, OAuth redirects, token issuance and rotation,
revocation and logout responses pass through. Other clusters receive the
Bearer token and omit the Gateway cookies. Administrative provisioning stays
with Identity's deployment tooling.

Set `Gateway:Cors:Origins:0` and subsequent values to exact HTTPS origins.
The default list is empty. CORS allows credentials for the configured origins.
Browsers also enforce Identity's SameSite cookies, so deploy the dashboard on
the same origin when it uses the Identity cookie flow. The Gateway requires
HTTPS for API traffic and enables HSTS outside Development. Configure
`AllowedHosts` for the deployed Gateway hostnames. HTTP health traffic is
supported for private probes if an HTTP listener is configured.

Configure `Gateway:TrustedProxies` only for trusted IP addresses. The Gateway
consumes the forwarded client IP and scheme from those addresses, strips
incoming forwarding and identity override headers, and lets YARP generate
fresh outbound forwarding headers. The ingress should overwrite the
forwarded client IP and scheme. Use the existing secret providers for
Identity private keys and provider credentials. The Gateway needs public
verification keys and has no direct database connections.

Ordinary Development runs retain the issuer at `https://localhost:7100/`.
The opt-in browser harness uses the Gateway at `https://localhost:7143/`
as issuer and serves its authentication test pages under `/app`.
For a production issuer hosted
on the Gateway, set `Authentication:Authority` to its canonical HTTPS origin
in Identity and the validators. Configure `Authentication:SessionCheckOrigin`
on the validators to point directly to private HTTPS Identity and avoid a
recursive session check. AppHost injects that private endpoint. [Browser authentication](frontend/browser-authentication.md)

## Rate limiting and resilience

| Policy | Permits per 60 seconds | Partition |
| --- | ---: | --- |
| authentication | 30 | Trusted client IP |
| banking | 120 | Authenticated subject or trusted client IP |
| writes | 30 | Authenticated subject or trusted client IP |
| ai | 20 | Authenticated subject or trusted client IP |

Set `Gateway:RateLimits:{policy}:PermitLimit` and `WindowSeconds` to override
the fixed windows. Rejected requests receive 429 with `Retry-After`.
Enforcement is instance-local. A replica-wide quota requires a shared edge
limit or distributed atomic counter. Identity and the APIs can also enforce
their own limits.

Request limits default to 32 KiB for Identity, 64 KiB for other routes and
2 MiB plus 64 KiB for the knowledge upload. Override at
`Gateway:BodyLimits:{service}` or `Gateway:BodyLimits:knowledge-upload`.
Downstream limits still apply.

AppHost references all eight APIs and waits for readiness before starting
the Gateway. It marks only the Gateway HTTPS endpoint external. Use private
network placement and firewall rules for the other resources in production.
Service discovery uses HTTPS for Identity and HTTP for the other local
clusters. For private TLS endpoints, register those endpoints in deployment
and set `Gateway:DownstreamSchemes:{service}` to `https`.

YARP pools connections and actively probes `/health/ready`. Gateway
readiness requires a healthy destination in each cluster. Liveness checks
the Gateway process. Connection failures can produce 502, missing
destinations 503 and timeouts 504. Gateway errors use ProblemDetails before
the response starts. Downstream status, content type and body pass through,
including validation and business errors. The proxy adds no application
retries or automatic redirect following.

## Streaming and telemetry

`POST /api/ai/chat/stream` uses the existing SSE event format. The proxy
disables response buffering. The AI cluster has a two-minute idle timeout
and the stream route has a ten-minute overall deadline. Selected long AI
operations have a two-minute deadline and ordinary requests have 30 seconds.
Client disconnects propagate cancellation. Configure the deployment ingress
to allow the same stream budget and incremental flushing. The repository
currently exposes SSE on the AI API, with no separate AG-UI or WebSocket
route.

ServiceDefaults wires JSON logging, HTTP server and client OpenTelemetry
instrumentation, and OTLP export to the Aspire Dashboard. The Gateway
validates or generates a GUID `X-Correlation-ID` and forwards it. W3C trace
context flows through HTTP, and existing RabbitMQ instrumentation continues
the trace for supported workflows. HTTP metrics use route templates and
status codes. Keep request bodies, cookies and access tokens out of Gateway
and ingress logs.

## Local startup and verification

1. Start Docker and trust the development certificate with
   `dotnet dev-certs https --trust`. Run `.\scripts\Start-LocalStack.ps1`.
2. Run `.scriptsVerify-LocalStack.ps1` to check Gateway readiness, public
   forwarding and banking challenges. Copy the Gateway HTTPS URL from the
   Aspire dashboard or `.local/stack-health.json`.
3. Import the Postman collection and environment, set `gatewayBaseUrl`, and
   leave `apiRoutingMode=gateway`. Follow the
   [Postman setup](../postman/README.md) for a client, test user and role
   grants. Set `apiRoutingMode=direct` and individual service URLs for
   service-level diagnostics.
4. Obtain a token through the Identity workflow and enable the AI provider.
   Send **Banking chat SSE**. To observe flush timing, make the same POST
   with a streaming client such as `curl.exe --no-buffer` and a private
   Authorization header. A `delta` should arrive before `done`.
5. Run `dotnet test BankSphereAI.slnx`. The Gateway integration suite
   verifies streaming and cancellation with controlled test destinations.

Set `Gateway:EnableApiDescriptions=true` in AppHost configuration to enable
the centralized API index and schemas in Development. They require a
banking-reader token.

The Copilot route forwards structured SSE over POST. The AI API checks the exact entity read grant before flushing the first status frame. The stream can send evidence and policy citations before its terminal result. Use `fetch` with `Accept: text/event-stream` and an abort signal. Gateway forwards the disconnect downstream. Policy catalog endpoints apply tenant and ACL checks in the AI API, including when narrowing a page or viewing a revision. The catalog write routes use the write rate limit. See [policy persistence and retention](policy-knowledge.md) and [frontend API contracts](frontend/02-api-contracts.md).

## Native Identity administration

The explicit allowlist includes the following Bearer routes in native Identity mode. Identity independently checks the live session and administration duty. Requests from an authenticated subject without the required duty receive 403.

| Method | Route under /identity/administration |
| --- | --- |
| GET | /capabilities |
| GET | /users, /users/{id}, /roles |
| GET | /users/{id}/sessions |
| PUT | /users/{id}/enabled, /users/{id}/lockout |
| DELETE | /users/{id}/sessions/{session} |
| PUT, DELETE | /users/{id}/roles/{role} |
| GET | /resource-catalog, /users/{id}/grants, /users/{id}/grant-history |
| PUT, DELETE | /users/{id}/grants/{resource}/{resourceId}/{mode} |
| GET | /audit |

The managed-resource scope request header is removed from inbound proxy requests. Downstream services request the scope directly from their trusted HTTPS Identity session endpoint. See [administration workspace and bootstrap](frontend/17-administration.md).

## Operational audit

The explicit GET allowlist exposes service-owned queries. Each service applies its own policy and current exact read grants before filtering and pagination. Identity administration audit uses its separate Audit duty. The policy catalog applies its existing tenant and document ACL checks.

| Route | Authorization |
| --- | --- |
| `/operations/audit/customers`, `/operations/audit/accounts`, `/operations/audit/transactions`, `/operations/audit/fraud` | Banking reader and exact read grant |
| `/operations/audit/credit` | Banking reader, credit officer and exact application read grant |
| `/operations/audit/compliance` | Compliance officer and exact case read grant |
| `/operations/audit/ai-approvals` | Human banking reader and fraud reviewer, exact case and approval read scope, downstream case access, and compliance officer for enhanced-compliance decisions |
| `/api/knowledge/audit` | Banking reader and compliance officer in the resolved catalog tenant, with document ACL access |
| `/identity/administration/audit` | Native Identity Audit duty |

Operational audit accepts `actor`, `domain`, `action`, `entityType`, `entity`, inclusive ISO-8601 `from` and `to`, `outcome`, `correlation`, `offset` and `limit` (1?100, default 25). It returns `items` and `nextOffset`. Queries sort newest first with a stable ID tie-breaker. For AI approvals, filter `entity` by approval ID. The response includes the associated fraud `caseId`. Audit routes are outside the existing Entra allowlist pending separate approval.

Banking writes record the authenticated actor, route operation, resource ID, correlation ID and bounded before/after status and version in the business transaction. Transaction audit covers simulator ingestion. Existing approved idempotent replays do not create a second audit entry. AI approval audit reads the committed, retained decisions from AI-owned state. Knowledge Base audit is committed with the catalog revision and uses a minimal ACL-protected record after document deletion. The API returns committed business changes. Denied requests and technical failures remain in the separate security and observability records. Historical records absent from the source stores are outside query coverage.
