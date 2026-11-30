# Functional requirements

| Requirement family | Required business outcome | Acceptance boundary |
| --- | --- | --- |
| ID | Establish a session and render access from existing claims; provide registration, recovery and personal security actions | Validate PKCE state and hydrate from profile; signed-out and forbidden are distinct; registration confers no banking rights |
| CU | Search and page readable customers, create a correctly typed customer and maintain the contact record | Server-side filters and sorting, conditional person/company profile, returned ID, stale version recovery and separate eligibility |
| AC | Discover readable accounts globally or by a readable customer, open an account and inspect its details | Server search, filters and paging, returned account ID and scoped ownership type |
| TX | Discover readable transactions globally, by recorded customer or by account, and inspect transaction details | SQL search, filters, stable ordering and totals apply exact read grants; financial posting excluded from operator UI |
| FR | Discover granted cases, start investigations, inspect evidence and complete assigned reviews | Exact case grants scope rows and totals, and transaction lookups require a parent read grant. Version and state constrain actions. The assigned reviewer records a decision that returns the case to Investigating. |
| CO | Open and inspect a compliance case | Case creation and read only; status is returned by service |
| CR | Discover granted applications globally or for a granted customer, submit credit facts and inspect status | SQL applies exact application read grants to rows and totals. Scoring and authoritative decisions stay on the server |
| AI | Ask support questions or explicitly opt into persisted history | Distinct stateless stream and saved conversation contracts |
| AW | Run scoped analysis and collect a human disposition on an AI report | Report approval and banking decision use separate actions and records |
| KB | Retrieve authorized policy excerpts, ask grounded questions and index approved policy material | Tenant/ACL enforced by service; citations and no-answer behavior follow response |
| G01–G15 | Close identified operational or security gaps | Enable each proposed interaction only once its API and permission checks pass acceptance |

Support known-ID lookup, direct links and role-aware shortcuts. Open each record through its authorized API, including records linked from other responses. Handle an unavailable record uniformly for missing records and failed resource checks. Keep newly created IDs available in the success state. A subsequent read or update requires its own grant. Treat all IDs and search filters as input. Share links to a record only where organizational policy permits. Show server timestamps with timezone and display currency alongside every monetary amount. The [traceability matrix](15-requirements-traceability.md) resolves each endpoint and action.
