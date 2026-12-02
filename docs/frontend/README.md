# BankSphere AI frontend discovery

The first release can support authorized customer, account, transaction, fraud investigation, credit application and compliance case directories, authenticated known-ID banking operations, account-scoped transaction history, account lifecycle and balance projection, service-owned reference data, mutation reconciliation, fraud lifecycle and audit timeline, credit assessment and independent human review, compliance review and closure, AI support, case analysis for supported synthetic evidence, and policy retrieval. An enterprise launch depends on proving browser sign-in, approving deployed resource access, including independent exact read and write grants for operational workflows. The Gateway currently lacks portfolio aggregation and monitoring alert discovery.

| Measure | Count |
| --- | ---: |
| Gateway-backed service APIs | 8 |
| Additional execution components assessed | 3 (monitoring worker, MCP host, A2A host) |
| Solution projects | 57 |
| Normal Gateway proxy operations | 112 |
| Gateway-local health endpoints | 2 |
| Additional development-only operations | 9 |
| Functional capabilities | 37 |
| Banking roles / named banking and Gateway policies | 6 / 17 |
| Proposed workspace modules | 8, plus common session and routing pages |
| Pages / form specifications | 24 / 35 |
| Business workflows / AI capabilities | 12 / 9 |
| Open backend gaps | 1 P0, 3 P1, 3 P2, 2 P3 |

## Implemented workspace

The Gateway-hosted workspace offers saved conversations, authorized execution history, replayable workflow observation, the G12 Knowledge Base and an advisory Contextual Copilot. The Copilot accepts six entity references and displays authorized synthetic transaction evidence where available. See the [build and deployment instructions](../../frontend/README.md) and [G11 status](14-backend-gap-analysis.md).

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

## Decisions for approval

1. Approve the browser origin, app route prefix, Identity issuer, callbacks and token custody before wiring sign-in. A same-origin shell with in-memory tokens is the baseline proposal.
2. Approve deployment grant provisioning and revocation, tenant storage boundaries, discovery, reviewer and approval scopes, and permitted projections. Existing known-ID banking and AI case paths enforce explicit grants. [Resource authorization](../resource-authorization.md)
3. Agree whether credit/compliance intake, eventual monitoring and analytics ship with the first operational release. Define approved metric denominators and currency treatment before chart implementation.
4. Confirm React and TypeScript with Vite, React Router, TanStack Query/Table and React Hook Form. Confirm AI rollout eligibility for synthetic-only investigation contracts and approve source policy retention and tenancy.

## Evidence and verification

On 2 December 2026, the solution build completed with zero warnings and errors, and all 203 tests passed across nine assemblies. Coverage includes the three operational workflows through SQL-backed HTTP, their role and resource boundaries, Gateway forwarding, and signed Entra write-grant isolation. EF found no pending model changes for the three services. The operational Postman requests, body templates and scripts were checked against the Gateway catalog.

The checked-in Postman collection includes customer, account, transaction, fraud investigation, credit application and compliance case directory requests. On 30 November 2026, the solution build completed with zero warnings and errors, and `dotnet test BankSphereAI.slnx --no-build --no-restore -m:1 -v minimal` passed **191 tests across nine test assemblies**, including 35 Gateway tests. The SQL-backed fraud tests cover authorized search, filters, stable paging, and parent and case grant isolation. The synthetic dataset pipeline produced five cases and the directory returned only the explicitly selected case IDs. An Identity-backed HTTP test verified monitored-case visibility before and after provisioning its exact read grant. The credit directory test covers search, all supported filters, stable paging, and parent and application grant isolation with real Identity tokens and SQL Server. The Compliance directory SQL-backed HTTP test covers search, all supported filters, stable paging, safe summary fields, and case and parent grant isolation. Signed Entra fixture tests cover fraud, credit and compliance roles, tenant, app-only and parent grant checks. G02 is resolved at the backend level. [Historical verification](../verification.md)

On 2 December 2026 the solution built with zero warnings and errors, and all 217 tests across nine assemblies passed. SQL-backed tests covered account projections, versioned lifecycle and audit, duplicate create and command reconciliation, authorization changes, expiry and cleanup. EF reported no pending model changes for the five updated service databases. The new Postman bodies and scripts were checked locally. [G06 and G14 acceptance](14-backend-gap-analysis.md)

The full Aspire stack, Postman/Newman, deployed browser login, Azure AI and embeddings, and production ingress were not exercised together. Validation still needed includes authenticated forwarding with the selected issuer topology, large multipart uploads, real-provider latency and streaming, effective case/tenant grants, and production data isolation. [Roadmap](16-implementation-roadmap.md)

[Administration workspace and bootstrap](17-administration.md) documents the Identity administration capabilities, resource catalog and deployment approvals.
