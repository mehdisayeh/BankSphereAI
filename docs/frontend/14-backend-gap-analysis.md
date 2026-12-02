# Backend gap analysis

P0 blocks essential production usage. P1 completes business workflows. P2 improves usability, scalability or recoverability. P3 covers optional modules. The proposal column defines contract scope for a later design review.

| ID | Priority | Page/workflow impact | Evidence | Affected owners | Proposed contract and security | Delivery impact |
| --- | --- | --- | --- | --- | --- | --- |
| G01 | P0 | Browser login and session restoration | Same-origin Gateway topology and a development-only browser harness are implemented. The deployed ingress and authorization configuration require approval and browser verification. | Identity, Gateway, ingress | Validate discovery, PKCE, callback, cookie scope, expiry and role refresh with real browsers. Protect tokens and require an exact callback allowlist. | Open. [Browser authentication](browser-authentication.md) |
| G02 | P1 (resolved at backend) | Operational record discovery | CU-05, AC-03–04, TX-01 and TX-04–05, FR-06–07, CR-03–04 and CO-03–04 cover all six banking services. | Banking APIs and Gateway | Paginated directories enforce exact read grants. Scoped routes also check their parent customer, account or transaction grant. | Backend acceptance met. G01 and G07 remain launch gates. |
| G03 | P0 (resolved) | Investigator case queue and monitored case discovery | FR-06 and FR-07 expose scoped, paginated case summaries via Gateway | Fraud | SQL-backed tests cover case and parent grants, search, filters, stable paging, and synthetic cases created by the monitoring workflow. Gateway and Entra route tests verify access. | Backend acceptance met. Deployment grant provisioning and tenant proof remain under G07. |
| G04 | P1 | Monitoring console and recovery visibility | MonitorTransactions produces events and own SQL inbox/outbox but exposes health only | Monitoring, Fraud | Add alert read model with status, cursor, event time and case linkage; no direct broker/worker access | Blocks monitoring module |
| G05 | P1 | Operations KPIs | TX-01 total is account/filter scoped; no aggregate API | Multiple | Add per-role aggregated metrics with time windows, watermark, currencies and unavailable reasons | Blocks charts and KPI cards |
| G06 | P2 | Account lifecycle and reference data | BankAccount aggregate and input strings; no lifecycle routes or product/branch directory | Accounts | Add approved reference catalogs, authorized balance projection with provenance, and separately versioned lifecycle commands if business scope warrants | Blocks only those actions |
| G07 | P1 | Resource authorization and AI access proof | Exact development grants, separate local write grants, and case-specific development AI approval grants can be provisioned and revoked through the local CLI. Existing downstream scope checks remain in force. | Identity, banking APIs, AI, deployment | Approve production grant administration, discovery and projections, validate deployed tenant and downstream isolation, and approve AI evidence eligibility | Development provisioning implemented. Production access approval remains a launch gate. [Development grants](../resource-authorization.md#development-personas-and-exact-grants) |
| G08 | P1 (resolved at backend) | Fraud lifecycle and history | Scoped timeline and versioned assignment, note, escalation, resolution, closure and reopen commands | Fraud | Exact case grants, operator writes, existing assigned reviewer for human decisions, transition audit | Wire P15 actions and timeline. Timeline pages are computed from the loaded case history. |
| G09 | P1 (resolved for modeled workflow) | Credit details and human review | Full officer detail, configured affordability and DTI, versioned review and decision history | Credit | Separate assessor and assigned reviewer, exact application read/write grants; operator handles document intake and resubmission | Wire P17 controls. Production calculation policy configuration is required. Credit scoring has no modeled result or policy. |
| G10 | P1 (resolved for modeled workflow) | Compliance screening and review | Complete details, manual screenings, KYC/diligence, evidence, risk, review, decision and closure | Compliance | Exact case grants and officer policy. Beginning or resuming review assigns the acting officer. | Wire P19 controls. Standalone reassignment, escalation and external screening are outside the current model. |
| G11 | P2 | Conversation management and workflow history | Known-ID session operations, one latest case workflow and pending approvals | AI | Owner-scoped session list/delete and scoped workflow history with retention; existing SSE remains stateless | Blocks historical views |
| G12 | P2 | Policy catalog management | File-backed pointer and known-ID status, no inventory or delete | AI/RAG | Add tenant/ACL-scoped list and catalog lifecycle, coordinated persistent metadata before scaling writers | Blocks catalog admin |
| G13 | P3 | User and role administration | GrantRole CLI only; current profile and session revocation | Identity | If approved, add separately authorized management/audit and session enumeration; no new role assumed | Blocks proposed administration only |
| G14 | P2 | Mutation reconciliation | Many creates lack replay keys; simulator and approval implement special handling | Banking APIs | Standardize scoped idempotency and outcomes for command retries; preserve optimistic versions | Blocks unattended retries |
| G15 | P3 | Production money movement | TX-03 synthetic ingestion and transaction records only | Transactions, Accounts | Separate payment design with ledger, approvals, idempotency and reconciliation | Blocks future payment module |

G02 backend acceptance covers these directory and cross-domain discovery routes. SQL-backed HTTP tests exercise authorized paging and record isolation. Gateway forwarding and signed Entra fixtures cover route and access rules.

| Banking service | Directory | Scoped discovery |
| --- | --- | --- |
| Customers | CU-05 customer discovery | Customer detail and eligibility by granted ID |
| Accounts | AC-03 account discovery | AC-04 current accounts by customer |
| Transactions | TX-04 transaction discovery | TX-01 history by account and TX-05 history by customer |
| FraudInvestigation | FR-06 investigation discovery | FR-07 investigations by transaction |
| CreditAssessment | CR-03 application discovery | CR-04 applications by customer |
| Compliance | CO-03 case discovery | CO-04 cases by customer |

G01 browser sign-in and G07 deployed resource-scope approval remain enterprise launch gates. G03 backend acceptance is complete with fixture-based evidence.
