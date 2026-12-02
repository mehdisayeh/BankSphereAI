# Implementation roadmap

| Phase | Scope and pages | Components and API | Dependencies and security | Automated checks and definition of done |
| --- | --- | --- | --- | --- |
| 0 Backend and deployment contract | Authentication topology, queues, scoping | G01 and G07 | Issuer, Gateway, scoped roles, sample data | Known browsers round-trip PKCE, deployed grants and tenant boundaries pass end-to-end verification, monitored cases are discoverable within an approved queue |
| 1 Foundation | P07, P23–24 | Design tokens, shell, accessibility, route guard, API transport | React stack and HTTP policy | Unit and keyboard tests, responsive shells, correlation IDs and route recovery |
| 2 Identity | P01–06, P08 | ID-01–12, secure session and forms | Approved ingress, cookie and issuer topology | Browser auth, refresh race, logout, revoke, CSRF/403/429; no persisted token |
| 3 Core banking | P09–13 | CU/AC/TX forms and tables | R/O/C exact grants, approved reference catalogs, eligibility and ledger inputs | E2E onboarding and grant provisioning, CU/AC/TX paging, customer and account transaction tabs, account open and lifecycle, retained-outcome reconciliation, stale contact recovery |
| 4 Risk and fraud | P14–15 | FR-06 and FR-07 queue, case detail, evidence and review | Approved case grants, G08 lifecycle and timeline UI, G04 monitoring if included | RabbitMQ reconciliation and review-separated permissions verified |
| 5 Compliance and credit | P16–19 | CO/CR forms, directories and customer history | C and R/O plus credit-officer, exact case/application/customer grants, G09/G10 reviewer controls | Verify real submission fixtures, version conflict recovery, role-specific controls and authoritative human decisions |
| 6 Assistant | P20 | AI-02 through AI-09 | Reader, provider and SQL state | Streaming cancellation/fragmenting, owner isolation, session revision and provider outages |
| 7 Investigation AI | P15 AI tabs, P21 | AW analysis, status, report, history, progress and approvals | Scoped MCP/A2A internally, case grants, persistent state | Role, case, expiry, conflicting approvals and separation-of-duties tests |
| 8 Knowledge | P22 | KB-01–04 | Tenant/ACL, embeddings, Qdrant and policy ingestion approval | Fixture indexing, citations, unsupported answers and cross-tenant denial |
| 9 Dashboard/admin extensions | P07 metrics; proposed admin pages | G05 aggregates and G13 if approved | Explicit scopes, retention, audit and measurement definitions | Totals reconcile with authorized server-side examples; no access expansion |
| 10 Production readiness | All delivered pages | Accessibility, telemetry, incident and recovery exercises | Aspire/ingress, secure config, staging data and operating model | Browser E2E, keyboard/contrast, timeout/rate-limit and cross-resource isolation signed off |

Release known-ID operations only with a business-approved way to obtain record IDs. Gate each module on its API and policy tests. Proposed pages with no approved backend contract remain outside the release.
