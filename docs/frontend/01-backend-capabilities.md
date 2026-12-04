# Backend capabilities

The solution contains 57 projects across the eight Gateway-backed APIs, a monitoring worker, two protocol hosts, Gateway, Aspire, shared libraries and tests. The six banking contexts own domain data. Identity owns credentials, grants and sessions. AI uses distinct workflow/session persistence and a policy catalog with vector storage. See the [solution](../../BankSphereAI.slnx), [AppHost](../../orchestration/BankSphere.AppHost/Program.cs), [model catalog](../domain-model-catalog.md), and each service's Infrastructure/Persistence directory for migrations. CustomerSeed, AccountSeed and TransactionSeed are synthetic fixtures, unsuitable as operational metrics. The top-level workers directory has no tracked source; TransactionMonitoring lives in src/Services.

Maturity below reflects code and existing tests. A deployed workflow also needs its actual dependencies, role grants and configuration. Route, DTO and policy details are in the [catalog](02-api-contracts.md).

| Capability | Owner | Requirements | Maturity | Dependencies, rules and effects |
| --- | --- | --- | --- | --- |
| Registration and confirmation | Identity | ID-01,03,05 | Implemented | SQL and notification delivery; generic acceptance, zero roles |
| Login and token lifecycle | Identity | ID-02,04,08,11 | Implemented | Cookie, PKCE, refresh rotation, session revocation |
| Password recovery | Identity | ID-06–07 | Implemented | Notification delivery and valid reset proof |
| Profile and security settings | Identity | ID-09–12 | Partial | Password and session commands; profile is read-only |
| Role provisioning | Identity | AD-04, AD-09 | Opt-in native administration | Configured Roles duty, protected subjects, session invalidation and audit |
| Customer onboarding and retrieval | Customers | CU-01–03 | Implemented | Customer profile rules; eligibility is a separate projection |
| Contact maintenance | Customers | CU-04 | Implemented | Optimistic version; customer aggregate guards |
| Authorized customer directory | Customers | CU-05 | Implemented | Search, filters, stable ordering and totals apply to exact customer read grants |
| Fraud-risk facts | Customers | G07 | Implemented downstream | Reader and reviewer downstream; internal AI input |
| Open and read an account | Accounts | AC-01–02 | Implemented | Customer existence check, aggregate rules, independent authorized balance and history reads |
| Authorized account directory | Accounts | AC-03–04 | Implemented | Search readable accounts globally or by a readable customer's current ownership |
| Account lifecycle | Accounts | AC-05–13 / G06 | Implemented, trusted inputs required | Optimistic commands, actor history, exact grants and balance provenance |
| Reference values | Owning banking services | G06 | Implemented | Static domain values and configurable catalogs with labeled development fixtures |
| Mutation reconciliation | Banking APIs | G14 | Implemented for prioritized commands | Scoped outcomes, payload conflict detection and reconcile-only lookup |
| Transaction directory, scoped history and lookup | Transactions | TX-01–02, TX-04–05 | Implemented | Exact transaction read grants, SQL search, filters and stable paging |
| Synthetic ingestion | Transactions | TX-03 | Implemented | Simulator policy, replay handling and TransactionCreated outbox |
| Fraud transaction history | Transactions | G07 | Implemented downstream | Restricted data projection for fraud analysis |
| Production payments and transfers | Transactions | G15 | Future | Payment initiation and ledger orchestration would be separate commands |
| Suspicious transaction detection and handoff | Transactions monitoring API | G04 | Scoped Gateway reads | SQL projection of detection and case creation events |
| Fraud case opening and read | Fraud | FR-01–02 | Implemented | Transaction facts; monitored case creation also works through event consumption |
| Evidence, review, human decision | Fraud | FR-03–05 | Implemented | Versioned commands, assigned reviewer and existing evidence reference |
| Fraud investigation directory and case queue | Fraud | FR-06–07 | Implemented with SQL | Exact case grants, transaction-scoped discovery and a summary for manual and monitored cases |
| Fraud lifecycle and timeline | Fraud | G08 | Implemented | Scoped assignments, notes, audit timeline and versioned terminal operations |
| Compliance case opening, details and review | Compliance | CO-01–02, CO-05–13 | Implemented for modeled workflow | Complete case and evidence details, versioned screening, KYC, diligence, risk, decision and closure |
| Compliance case directory | Compliance | CO-03 and CO-04 | Implemented with SQL | Exact case grants, customer-scoped history and a lightweight summary |
| Credit application directory | Credit | CR-03 and CR-04 | Implemented with SQL | Exact application grants, customer-scoped history and a lightweight summary |
| Credit submission, assessment and decision | Credit | CR-01–02, CR-05–13 | Implemented for modeled workflow | Full application, configured affordability and DTI, document requests, independent human decision and audit |
| Direct banking chat and SSE | AI | AI-02–03 | Implemented with provider configuration | Stateless; no workflow telemetry |
| Saved agent sessions | AI | AI-04 through AI-09 | Available | SQL-backed owner directory, retained history, rename and deletion with revision checks |
| Workflow execution history and progress | AI | AW-12 through AW-15 | Available | Authorized execution archive and replayable Gateway SSE |
| Fraud case analysis | AI | AW-01–02 | Implemented with scoped resources | Structured result; banking evidence via protected tools |
| Multi-agent investigation and report | AI | AW-03–06 | Implemented with scoped resources | Case/version and checkpoint state; SQL or development legacy |
| Human approval queue | AI | AW-07–11 | Implemented with SQL | Explicit grants, versioning, expiration, human decision |
| Policy ingestion and known-ID status | AI/RAG | KB-01–02 | Partial | Approved file formats, catalog, embeddings and Qdrant |
| Semantic retrieval and grounded answer | AI/RAG | KB-03–04 | Implemented with configuration | Tenant, ACL and effective version restrictions |
| MCP banking tools | MCP host | G07 | Internal only | Signed service/delegated identity; brokered read tools |
| A2A compliance delegation | A2A host | AW-03 | Internal only | Server-side authenticated workflow dependency |
| Operational metrics | Multiple | G05 | Scoped Gateway reads | Service-owned dashboard sections |
| Browser administration | Identity and Gateway | G13 | Implemented for native Identity | Opt-in duties, managed exact grants and Identity audit |

The inventory includes saved conversations, retained workflow executions, progress SSE and Contextual Copilot in the AI API, managed grants and sessions in Identity, and operational audit in the owning stores. See the [API inventory](02-api-contracts.md) for access and state contracts. Banking domain collections, aggregate methods and schema tables are evidence of domain modeling. Browser exposure is defined by the allowlist and endpoint registrations. Existing tests include Banking DomainTests and EndpointContractTests, Identity SecurityTests, AI ChatTests/WorkflowTests/KnowledgeTests/SqlStateTests, Gateway forwarding tests, Persistence messaging tests, and MCP/A2A security or network fixtures. Historical verification in [docs/verification.md](../verification.md) covers different revisions and infrastructure configurations.
