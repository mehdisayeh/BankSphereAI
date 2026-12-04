# F06 application readiness

Assessment date 4 December 2026. **Release classification: fixture-backed demonstration candidate.** Live demonstration, staging acceptance and production release remain open.

## Application and phase status

| Phase | Implemented workspace | Evidence and remaining acceptance |
| --- | --- | --- |
| F01 | Application shell, protected navigation, Identity session and profile/security | Frontend regression covers protected entry, session loss, PKCE failure and refresh behavior. Live sign-in, session restoration and persona changes remain open. |
| F02 | Customers, Accounts and Transactions | Frontend fixtures cover discovery, details, servicing, unavailable reference data and supported mutation recovery. Live synthetic servicing remains open. |
| F03 | Transaction Monitoring, Fraud Investigations, Credit Assessment and Compliance | Frontend fixtures cover casework and role-specific controls. Live casework and the broker-to-monitoring-to-fraud chain remain open. |
| F04 | Operations Dashboard, Assistant, persistent conversations, stateless streaming, Investigation Workflows and approvals, Knowledge Base and Copilot | Frontend fixtures cover partial availability, SSE parsing and recovery, advisory evidence, and revision handling. Live streaming, provider-backed execution and document lifecycle remain open. |
| F05 | Users, roles, sessions, exact resource grants and operational audit | Frontend fixtures cover capability gating and duty-specific actions. Live verification requires separately approved native Identity configuration and duty accounts. |
| F06 | Integration and usability verification | Navigation focus corrected and covered by regression. Full Aspire, authenticated end-to-end workflows and deployment acceptance remain open. |

## Verification

| Area | Result |
| --- | --- |
| Solution build | All 57 projects built with zero warnings and errors using .NET SDK 9.0.302 and serial MSBuild. |
| Backend regressions | 261 passed across nine assemblies after serial retries. The seven non-SQL assemblies passed 205 tests. The initial concurrent run reported an A2A timeout and a Gateway xUnit out-of-memory error. The affected assemblies passed their serial reruns with 6 and 72 tests respectively. |
| SQL integration | Native SQL Express ran the test-owned fixtures serially. Persistence passed 8 tests and Identity HTTP passed 48. The results cover fixture migrations, scoped reads and writes, Identity session and grant behavior, and supported recovery. |
| EF Core | All eight existing design-time contexts reported no pending model changes. This compares the models and snapshots. |
| Frontend | 82 tests passed across 10 files. ESLint, TypeScript and the Vite production build passed. npm audit reported zero vulnerabilities. |
| Infrastructure | Starting Docker Desktop restored the missing Linux engine pipe. AppHost and the Aspire dashboard launched. SQL Server, RabbitMQ, Redis and Qdrant all initially exited with code 255. The engine did not mark them as OOM-killed. Restarting those same containers recovered SQL Server and RabbitMQ, and Redis answered with an authentication challenge. The cached Qdrant image still failed with `exec ./entrypoint.sh: exec format error` despite matching the engine's Linux AMD64 architecture. Free space fell from about 2.9 GiB at the start to about 150 MiB after the retry. Existing containers, volumes and user data were preserved. |
| Aspire readiness | The existing verification script timed out. A2A answered its readiness probe. Gateway, Identity, AI, banking APIs and the monitoring worker did not answer their readiness probes. Aspire migrations, database health and downstream service discovery remain unverified. |
| Gateway static assets | Two trusted localhost development certificates passed the .NET check. The standalone Gateway served the built React workspace at HTTPS `/app` with its existing CSP and no-store header. The Aspire Gateway endpoint at port 7143 did not respond. |
| Browser fixture verification | Edge loaded the build and callback through the standalone Gateway at 1440, 900 and 375 px. Intercepted Identity and banking responses exercised S256 callback parameters, protected entry, keyboard workspace navigation, destination focus, browser Back, layout width, theme switching and menu focus restoration. |
| Browser authentication | The native Identity harness stopped before browser launch because the synthetic reader credentials were absent. Live registration, PKCE, refresh rotation, revocation, role and grant changes, cross-user cache disposal, tenant isolation and concealed responses remain open. |
| Postman/Newman | Collection and environment JSON parsed. Newman was unavailable and the authenticated stack was unreachable. Collection requests did not run. |
| AI and messaging | RabbitMQ passed its node ping and running checks. Redis answered `NOAUTH` on its internal TCP listener. End-to-end RabbitMQ delivery, authenticated application Redis behavior, Qdrant indexing and Azure AI completion and embeddings remain unverified. The AppHost user secrets and launch environment contained no Azure AI configuration keys. Provider configuration and entitlement still need deployment evidence. |

Live persona acceptance covers Banking Reader, Banking Operator, Fraud Investigator, Fraud Reviewer, Credit Analyst, Compliance Officer, Transaction Simulator and Read-Only Without Grants, using the existing exact grant provisioning. Verify administration with separately approved duty accounts.

## Usability, resilience and performance

- The shell focused the outgoing page heading before updating its text and left focus on the departing control on history navigation. It now focuses the committed destination heading when the workspace changes. A DOM regression asserts focus-event timing and history behavior.
- Existing frontend fixtures exercise interrupted responses, loading and unavailable states, conflicts, and recovery of supported commands. G14 acceptance still requires live reconciliation with the original payload and key. Unsafe commands remain outside automatic retries.
- The production entry bundle was 231.89 kB minified and 73.42 kB gzip. Workspace chunks are split by route and the Markdown response renderer is a separate 37.36 kB gzip chunk. Shared reads accept cancellation and have cleanup on unmount or replacement. Runtime network, rendering, memory and streaming performance still require measurement against a functioning stack.
- Full accessibility acceptance still requires manual screen-reader, zoom, contrast, dialog focus-trap and restoration, responsive record table and streaming announcement checks in the live application.

## Gap status

| Gap | Status and remaining acceptance |
| --- | --- |
| G01 | Same-origin authentication and callback implemented. Selected issuer and authenticated browser acceptance pending. |
| G02 | Scoped directories implemented. Provision and verify deployed exact and parent scopes. |
| G03 | Scoped fraud queues and monitored case discovery implemented. Live RabbitMQ delivery and correlation pending. |
| G04 | Observed monitoring projection implemented. Historical event replay and coverage acceptance pending. |
| G05 | Independent dashboard sections implemented. Reconcile deployed datasets and observed coverage. |
| G06 | Account servicing and reference catalogs implemented with limitations. Supply authoritative balances, approved eligibility evidence and banking catalogs. |
| G07 | Exact development grants implemented. Deployed tenant and resource isolation and approved operational AI evidence contracts pending. |
| G08 | Fraud lifecycle implemented. Verify deployed reviewer assignment and separation of duties. |
| G09 | Modeled credit workflow implemented. Approved policy, calculation inputs and supporting evidence pending. |
| G10 | Manual compliance workflow implemented. Screening and evidence operating approval pending. |
| G11 | Saved AI sessions, workflow history and SSE implemented. Validate live Azure AI, effective grants, ingress streaming and deadlines. |
| G12 | Knowledge Base lifecycle implemented. Validate live embeddings, Qdrant, retention and coordinated persistence across replicas. |
| G13 | Opt-in administration and service audit implemented. Approved Identity boundary, audit retention and storage controls pending. |
| G14 | Reconciliation implemented for the prioritized creates and versioned commands. Confirm deployed retention and rehearse recovery. |
| G15 | Payment and ledger functionality deferred. |

Production acceptance also requires telemetry redaction and approved infrastructure configuration. See the [API contracts](02-api-contracts.md), [gap analysis](14-backend-gap-analysis.md) and [local infrastructure runbook](../local-infrastructure.md).

## Files changed in F06

- Application and regression test in `frontend/src/app/Shell.tsx` and `frontend/src/tests/app.test.tsx`.
- Setup and deployment guidance in `README.md`, `frontend/README.md`, `docs/local-infrastructure.md` and `docs/api-gateway.md`.
- Readiness, contract and traceability references in `docs/frontend/README.md`, `02-api-contracts.md`, `14-backend-gap-analysis.md`, `15-requirements-traceability.md`, `16-implementation-roadmap.md` and this report.
