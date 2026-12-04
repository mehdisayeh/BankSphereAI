# BankSphereAI backend readiness and frontend specification

**Baseline:** dfca1de, assessed 2 December 2026 in the local workspace. The backend is ready for contract-based frontend development. Production rollout remains pending the runtime, security and business acceptance below. The existing React app has the Assistant, AI investigations, Knowledge Base, Copilot and a first administration/audit workspace. Build the dashboard and banking operations in that application.

## Documentation

- [Backend capabilities](01-backend-capabilities.md)
- [Browser authentication and local verification](browser-authentication.md)
- [API contracts](02-api-contracts.md)
- [Functional requirements](03-functional-requirements.md)
- [Roles and permissions](04-roles-permissions.md)
- [Application sitemap](05-application-sitemap.md)
- [Page specifications](06-page-specifications.md)
- [Forms and validation](07-forms-and-validation.md)
- [Tables and actions](08-tables-and-actions.md)
- [Business workflows](09-business-workflows.md)
- [AI user experience](10-ai-user-experience.md)
- [Dashboard analytics](11-dashboard-analytics.md)
- [UI UX design system](12-ui-ux-design-system.md)
- [Frontend architecture](13-frontend-architecture.md)
- [Backend gap analysis](14-backend-gap-analysis.md)
- [Requirements traceability](15-requirements-traceability.md)
- [Implementation roadmap](16-implementation-roadmap.md)
- [Administration workspace and bootstrap](17-administration.md)

## Verification

| Evidence | Result |
| --- | --- |
| Complete solution build | 57 projects. dotnet build BankSphereAI.slnx --no-restore -m:1 completed with zero warnings and errors. |
| Complete backend regression | **261 passed across nine assemblies**, zero failed or skipped, in two complementary runs. The seven non-SQL assemblies passed 205 tests. Identity HTTP passed 48 and Persistence passed eight against local SQL Express, with solution and xUnit collection execution serialized for the SQL pass. |
| EF Core models | Eight design-time checks found no pending changes. Identity, Customers, Accounts, Transactions, FraudInvestigation, CreditAssessment, Compliance and TransactionMonitoring. SQL fixtures apply service migrations in their isolated test databases. Production migration and backup acceptance are pending. |
| Gateway and Identity | Gateway fixtures verify explicit ingress routes, policy, downstream forwarding, error distinction, stream flush and disconnect. Identity SQL-backed HTTP verifies discovery/issuer configuration, PKCE, managed exact grants and session invalidation. The deployed browser and issuer chain remain unverified. |
| Banking, audit and reconciliation | Real SQL and synthetic fixture inputs verify scoped directories, committed audit, optimistic version handling and replay/recovery in the tested scenarios. Read and write scopes remain independent. |
| Monitoring and dashboards | SQL fixtures cover duplicate and out-of-order event projection, case visibility, scoped aggregates and unavailable data. Messaging uses synthetic event fixtures. Live RabbitMQ delivery, replay and deployed data reconciliation remain pending. |
| AI and Knowledge Base | Unit and fixture coverage includes saved conversations, workflow state/history, approval decisions, progress parsing, interruption, indexing, catalog authorization and audit. Gateway fixtures verify incremental forwarding and cancellation. Live provider/vector and production ingress behavior remain pending. |
| Existing frontend | 17 Vitest tests across five files passed, TypeScript reported no errors, ESLint passed and a Vite production build succeeded. The build used an external temporary output directory and tests disabled repository cache writes. |
| Postman/Newman | Collection and environment JSON parsed. Newman was not installed and an authenticated stack was unavailable, so requests were not executed. |
| Local Aspire and browser | Health verification stopped because AppHost was absent. Docker health and container listing did not respond, its Windows service was stopped, and C: had about 127 MiB available initially. The full container stack and authenticated browser flow could not be exercised. No existing databases, containers, volumes or user files were deleted. |

The two test passes used the same build and complementary FullyQualifiedName filters on the solution. The SQL pass additionally set xUnit.ParallelizeTestCollections=false. The fixture databases are owned and cleaned up by their test fixtures. Historical runs are retained in [verification history](../verification.md).

## Production acceptance

- Run full Aspire with SQL Server, RabbitMQ, Redis and Qdrant. Verify outbox and inbox delivery, detection and case projection, Redis behavior, dashboard reconciliation and the accepted monitoring replay window.
- Verify live configured Azure AI completion and embeddings, Qdrant search, provider outage recovery, SSE flush and disconnect through deployed ingress, and KB persistence/retention across replicas.
- Complete authenticated browser sign-in, callback, restoration, role and scope changes, logout and session revocation with the selected issuer and Gateway. Execute the Postman collection with scoped credentials.
- Approve and prove production tenant/resource isolation, separate reviewer and administrator identities, native Identity administration, audit retention and storage controls.
- Supply approved eligibility and catalogs, authoritative ledger balance projections and operational AI evidence contracts before enabling dependent functions. G15 money movement and ledger functionality remain deferred.

The [G01–G15 analysis](14-backend-gap-analysis.md) assigns each blocker to its affected capability. The [six implementation prompts](16-implementation-roadmap.md) use the existing application and tested contracts. This review changed documentation only. No files under frontend/ or backend source were modified.
