# Backend gap analysis

## Final status and impact

The [F06 readiness report](18-f06-readiness.md) records the current verification evidence. The accepted scope and deployment gates below still apply.

Use the classifications below for release decisions. The detailed evidence and contract history follows.

| Gap | Classification | Frontend development | Production acceptance |
| --- | --- | --- | --- |
| G01 | Deployment acceptance pending | Implement against the fixed Gateway callback and session contract | Complete authenticated browser verification through selected issuer and ingress |
| G02 | Implemented and verified | Build the six scoped directories | Provision exact read and parent scopes |
| G03 | Implemented and verified | Use scoped fraud queue and case links | Validate live RabbitMQ delivery and monitored-case provisioning |
| G04 | Implemented with limitations | Use alert projections and coverage indicators | Accept observed-only coverage or approve and reconcile historical event replay |
| G05 | Implemented and verified | Build eight independent sections | Reconcile deployed datasets and operational coverage |
| G06 | Implemented with limitations | Build forms and explicit unavailable states | Supply authoritative ledger projections, approved eligibility evidence and business catalogs |
| G07 | Deployment acceptance pending | Use separate role and resource fixtures | Prove production resource isolation and approve operational AI evidence contracts |
| G08 | Implemented and verified | Implement version-checked fraud lifecycle | Validate reviewer assignment and separation of duties |
| G09 | Implemented with limitations | Implement modeled affordability and human review | Approve calculation policy and supporting evidence |
| G10 | Implemented with limitations | Implement manual compliance case review | Approve operating and evidence policy for manual screening |
| G11 | Implemented with limitations | Extend saved conversations, history and SSE | Prove configured live Azure AI, effective grants, ingress streaming and deadlines |
| G12 | Implemented with limitations | Extend existing KB workspace | Validate live Azure embeddings and Qdrant, retention and coordinated persistence across replicas |
| G13 | Deployment acceptance pending | Complete existing admin and audit UI with dedicated test personas | Approve native Identity administration, dedicated boundary and audit retention/storage controls |
| G14 | Implemented and verified | Wire only prioritized creates and versioned banking commands | Set outcome retention and rehearse ambiguous mutation recovery |
| G15 | Deferred | Exclude payments and ledger screens | Future payment and ledger design |

Full Aspire runtime with SQL Server, RabbitMQ, Redis and Qdrant remains a cross-cutting rollout gate. Contract-grounded frontend implementation can proceed with fixtures for unavailable deployment dependencies. Activation, closure, operational AI evidence and authoritative balances remain gated by the referenced business inputs. The accepted G14 scope and the G15 deferral remain the release boundaries.

P0 blocks essential production usage. P1 completes business workflows. P2 improves usability, scalability or recoverability. P3 covers optional modules. The proposal column defines contract scope for a later design review.

| ID | Priority | Page/workflow impact | Evidence | Affected owners | Proposed contract and security | Delivery impact |
| --- | --- | --- | --- | --- | --- | --- |
| G01 | P0 | Browser login and session restoration | Same-origin Gateway topology and a development-only browser harness are implemented. The deployed ingress and authorization configuration require approval and browser verification. | Identity, Gateway, ingress | Validate discovery, PKCE, callback, cookie scope, expiry and role refresh with real browsers. Protect tokens and require an exact callback allowlist. | Open. [Browser authentication](browser-authentication.md) |
| G02 | P1 (resolved at backend) | Operational record discovery | CU-05, AC-03–04, TX-01 and TX-04–05, FR-06–07, CR-03–04 and CO-03–04 cover all six banking services. | Banking APIs and Gateway | Paginated directories enforce exact read grants. Scoped routes also check their parent customer, account or transaction grant. | Backend acceptance met. G01 and G07 remain launch gates. |
| G03 | P0 (resolved) | Investigator case queue and monitored case discovery | FR-06 and FR-07 expose scoped, paginated case summaries via Gateway | Fraud | SQL-backed tests cover case and parent grants, search, filters, stable paging, and synthetic cases created by the monitoring workflow. Gateway and Entra route tests verify access. | Backend acceptance met. Deployment grant provisioning and tenant proof remain under G07. |
| G04 | P1 | Monitoring console | Scoped alerts, observed event outcomes and detection history | Transactions, Fraud | Backend implemented; prior events require replay for historical coverage | Monitoring UI can use approved read APIs |
| G05 | P1 | Operations KPIs and historical analytics | Eight scoped service sections with independent availability | Multiple | Backend implemented for persisted snapshots and activity; see metric coverage | Charts and KPI cards can load per section |
| G06 | P2 (deployment inputs outstanding) | Account lifecycle and reference data | AC-05–13 and six service-owned catalogs are implemented. | Accounts, other banking APIs, deployment | Verify approved product, branch and category catalogs and provision current eligibility evidence and authoritative ledger snapshots. | Backend contract available. Production activation, balances, closure and catalog-driven selection depend on trusted inputs. |
| G07 | P1 | Resource authorization and AI access proof | Exact development grants, separate local write grants, and case-specific development AI approval grants can be provisioned and revoked through the local CLI. Existing downstream scope checks remain in force. | Identity, banking APIs, AI, deployment | Approve production grant administration, discovery and projections, validate deployed tenant and downstream isolation, and approve AI evidence eligibility | Development provisioning and opt-in native Identity managed grants implemented. Production access approval and deployed resource isolation remain launch gates. [Development grants](../resource-authorization.md#development-personas-and-exact-grants) |
| G08 | P1 (resolved at backend) | Fraud lifecycle and history | Scoped timeline and versioned assignment, note, escalation, resolution, closure and reopen commands | Fraud | Exact case grants, operator writes, existing assigned reviewer for human decisions, transition audit | Wire P15 actions and timeline. Timeline pages are computed from the loaded case history. |
| G09 | P1 (resolved for modeled workflow) | Credit details and human review | Full officer detail, configured affordability and DTI, versioned review and decision history | Credit | Separate assessor and assigned reviewer, exact application read/write grants; operator handles document intake and resubmission | Wire P17 controls. Production calculation policy configuration is required. Credit scoring has no modeled result or policy. |
| G10 | P1 (resolved for modeled workflow) | Compliance screening and review | Complete details, manual screenings, KYC/diligence, evidence, risk, review, decision and closure | Compliance | Exact case grants and officer policy. Beginning or resuming review assigns the acting officer. | Wire P19 controls. Standalone reassignment, escalation and external screening are outside the current model. |
| G11 | P2 (backend and frontend implemented) | Conversation management, workflow history and progress | AI-04 through AI-09 and AW-12 through AW-15 expose owner-scoped sessions, retained case executions and replayable SSE | AI, Gateway | SQL retention and exact grants apply. Saved turns commit atomically. Legacy current checkpoints have limited historical coverage. | The Gateway-hosted Assistant and Investigation workspace consume these contracts. Deployment sign-in and tenant validation remain G01 and G07. |
| G12 | P2 (catalog workflow implemented) | Policy catalog management | KB-01 through KB-10 and Knowledge Base workspace | AI/RAG | Tenant- and ACL-scoped paging, revision-checked lifecycle, recoverable indexing and retention-gated deletion | Local catalog workflow available. Production retention and coordinated persistence for horizontally scaled deployments remain rollout work. |
| G13 | P3 | User and role administration | Opt-in user, role, resource and session administration and service-owned operational audit | Identity, banking APIs, AI/RAG, Gateway | Approve the dedicated deployment boundary, bootstrap duties, resource catalog, audit retention and deployed isolation. | [Administration workspace](17-administration.md) |
| G14 | P2 (resolved for prioritized operations) | Mutation reconciliation | Scoped transactional outcomes for the five prioritized creates and versioned account, fraud, credit and compliance workflows. | Banking APIs | Reconcile-only lookup, current grants, payload binding, configured retention and existing optimistic versions. | Covered commands can reconcile committed outcomes. Simulator, AI approval and customer contact retain their existing contracts. |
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

Contextual Copilot supports six context references with exact read grants. Approved banking facts are limited to synthetic transaction evidence, including matching fraud investigation transactions. Secure operational evidence for all banking entities remains part of G07 deployment approval.
