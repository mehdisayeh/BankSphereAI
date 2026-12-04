# Functional requirements

| Requirement family | Required business outcome | Acceptance boundary |
| --- | --- | --- |
| ID | Establish a session and render access from existing claims; provide registration, recovery and personal security actions | Validate PKCE state and hydrate from profile; signed-out and forbidden are distinct; registration confers no banking rights |
| CU | Search and page readable customers, create a correctly typed customer and maintain the contact record | Server-side filters and sorting, conditional person/company profile, returned ID, stale version recovery and separate eligibility |
| AC | Discover readable accounts globally or by a readable customer, open and service an account, inspect sourced balances and review lifecycle history | Separate grants govern read and write. Exact version, authenticated actor and domain prerequisites govern changes. |
| Reference data | Populate banking filters and forms with owning-service values | Distinguish domain values, configured catalogs and synthetic development fixtures |
| Reconciliation | Resolve ambiguous outcomes for supported banking writes | Use original payload and key, current authorization and a reconcile-only request |
| TX | Discover readable transactions globally, by recorded customer or by account, and inspect transaction details | SQL search, filters, stable ordering and totals apply exact read grants; financial posting excluded from operator UI |
| FR | Discover granted cases, assign investigators, inspect evidence and history, complete assigned reviews and manage the investigation lifecycle | Exact case grants scope rows and totals, and transaction lookups require a parent read grant. Version and state constrain actions. The assigned reviewer records a decision that returns the case to Investigating. |
| CO | Open and review compliance cases using screening, evidence, KYC, diligence and risk records | Exact case grants and officer role. Apply version and state checks to all review actions. Record the human decision and close after review. |
| CR | Discover and submit applications, inspect financials and evidence, assess affordability and make an independent human decision | Exact application grants scope list, status and officer details. Versioned commands govern document requests, assessment and review. Display persisted policy outputs and decision rationale. |
| AI | Ask support questions and manage opt-in saved conversations | Owner-scoped list, search and retained transcript. Rename and delete use optimistic revision checks. |
| AW | Run scoped analysis, inspect retained executions and follow observed progress | Replay persisted progress at the execution scope. Report approval and banking decisions have separate actions and records. |
| KB | Retrieve authorized policy excerpts, ask grounded questions and index approved policy material | Tenant/ACL enforced by service; citations and no-answer behavior follow response |
| G01–G15 | Close identified operational or security gaps | Enable each proposed interaction only once its API and permission checks pass acceptance |

Support known-ID lookup, direct links and role-aware shortcuts. Open each record through its authorized API, including records linked from other responses. Handle an unavailable record uniformly for missing records and failed resource checks. Keep newly created IDs available in the success state. A subsequent read or update requires its own grant. Treat all IDs and search filters as input. Share links to a record only where organizational policy permits. Show server timestamps with timezone and display currency alongside every monetary amount. The [traceability matrix](15-requirements-traceability.md) resolves each endpoint and action.

## Operations dashboard

Load only permitted sections and use a shared selected UTC window. Present snapshot metrics and period activity independently. Keep successful results visible during source failures and represent unavailable sections separately from authorized empty results. Follow the [analytics contract](11-dashboard-analytics.md).

Add top-level transactions and monitoring navigation, retained execution history, and separate Administration, Resource Access and Audit Logs views. Display exact read/write scopes separately and use only capabilities returned by the service for privileged navigation. Map every command to a documented operation and apply the owning store's state, grant, version and recovery rules.
