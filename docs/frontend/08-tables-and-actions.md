# Tables and actions

| Grid / API | Default columns; optional where returned | Query and row behavior |
| --- | --- | --- |
| Customer directory and pickers / CU-05 | Customer number, display name, type, segment, lifecycle status and KYC status | Server search, sort, filter and page. Reset to page 1 when criteria change. Open records with R and keep contact terms out of shareable URLs. |
| Customer contacts/documents / CU-02 | Contact type/value/verified; document type/country/expiry/verified; issue date | Local returned collections only; edit contact with R+O; no document write |
| Account owners / AC-02 | Customer ID, ownership type, start/end UTC | Local returned collection; open customer with R |
| Account directory and customer Accounts tab / AC-03–04 | Account number, product, type, currency and status. Show the requested customer's ownership type on AC-04. | Server search, filters, sorting and pagination. Reset page when criteria change. Keep identifier search terms out of shareable URLs. |
| Account balance / AC-05 | Booked, available and pending amounts, currency, as-of UTC and source | Load by exact account ID. Show unavailable when the projection is absent. |
| Account lifecycle / AC-06 | Change, previous and new state, version, actor, timestamp and reason | Show history in server order. Show restriction events and restriction ID when returned. |
| Account transactions / TX-01 | Timestamp, type, direction, amount/currency, status; external reference | Date desc default, identifier search, shared transaction filters and server pagination. Open TX-02. |
| Transaction directories / TX-04–05 | Timestamp, type, direction, amount/currency, status, external reference, account and customer links | Use the shared query and exact-grant totals. Customer route fixes the recorded customer. |
| Compliance case directory and customer history / CO-03 and CO-04 | Case number, type, status, jurisdiction, risk, opening time, due date and assigned officer | Server-side filters and stable paging. Open case details with C and an exact case grant. |
| Credit application directory / CR-03 and CR-04 | Application number, product, amount and currency, term, status, submission time and assigned officer | Server-side filters and stable paging. Open application status or the full officer view when authorized. |
| Investigation queue / FR-06–07 | Case number, status, severity, priority, risk score, detection source, dates and assignment | Server-side filters and stable paging. Open details with a case read grant. |
| Investigation evidence / FR-02 | Type, source, collection time, description; reference and integrity hash | Local returned collection. Open evidence metadata, keep protected reference as text. No download contract |
| Investigation reviews / FR-02 | Reviewer, reason, request time, decision; decision time | Local returned collection. Decision applies to latest pending review only |
| Investigation timeline / FR-08 | Time, event type, actor, note or rationale, before/after status and relevant reference | Page newest first. Show unknown actors on historical rows where absent. |
| Credit officer details / CR-05 | Financial inputs, document metadata, assessment values and policy, recommendation, reviewer and decision history | Exact application read grant and credit-officer. Show review recommendations and final decisions in separate sections. |
| Compliance case detail / CO-02 | Screening results, KYC, diligence, evidence, risk factors and review transitions | Exact case read grant and compliance-officer. Display protected references as text. |
| Saved conversations / AI-07?09 | Title, retained message summary, last activity and expiry | Search titles, page by offset, restore, rename and delete. Use the current revision for each mutation. |
| Workflow history / AW-12?15 | Execution and case IDs, state, start and last update, route | Filter by case, state and date. Open retained execution detail and follow observed progress. |
| Pending AI approvals / AW-07 | Case, status, due time, workflow reference; checkpoint version | Server-defined order, before cursor, ≤25. Open drawer, fetch current item |
| Policy results / KB-03 | Source, version, snippet, location; effective date/classification | Server-ranked, bounded result set; no full document browsing. Open status for known document |

No grid supports bulk actions. Keep loading distinct from empty, show active filters and reset controls, and use accessible horizontally scrollable tables on narrow viewports. Display status text with a consistent badge. Format money with its own currency, timestamps with timezone, dates without implying a timezone. Use overflow menus only when rows have multiple actions. Keep GUIDs and evidence hashes copyable where authorized.

| Actions | Class | Enable and confirmation | Outcome and refresh |
| --- | --- | --- | --- |
| Module, breadcrumb, linked record, row details, lookup | Navigation/read | Destination permission and valid ID | Fetch target; retain origin filters on Back |
| Register, sign in, recovery, change password, revoke, logout | Account security | Applicable ID contract; confirm revoke | Announce outcome, clear/reload session as applicable |
| Create customer, account or fraud case, submit credit, open compliance | Create/business command | Policy, valid form and single active write; confirm credit/compliance | Use returned ID and data; refresh related detail queries |
| Activate, suspend, freeze, unfreeze, add/remove restriction or close | Business command | O for activation/suspension/closure. C for freeze/unfreeze/restrictions. Exact account write grant, current version and eligible state. Confirm the change. | Refresh authorized account detail, directory, balance and history. Reconcile ambiguous outcomes using the original key and payload. |
| Edit contact, attach evidence, request review | Update/business command | Policy, eligibility and current version | Replace projection, revalidate version-dependent actions |
| Record human fraud decision | Business command | Assigned F, pending case review, current evidence, confirm | Return to Investigating, refresh case and reviews |
| Assign investigator, add note, escalate, resolve, close or reopen | Business command | O, exact write grant, eligible state and current case version. Confirm lifecycle actions. | Refresh P15, timeline, directory and affected AI status. |
| Begin credit assessment, request documents, assess, recommend and request review | Business command | Credit-officer, exact write grant and eligible state. Assessment, recommendation and review require the assigned officer. | Refresh credit status, full application and history. |
| Attach credit documents or resubmit | Business command | O and exact application write grant while AwaitingDocuments. | Refresh application/version and history. |
| Decide credit review | Business command | Assigned credit-officer reviewer, exact write grant, pending review and attached evidence. Confirm. | Refresh and show authoritative outcome. |
| Start/resume compliance review, attach/request evidence, record screening/KYC/diligence/risk, decide and close | Business command | C and exact case write grant. Enable each action under its domain prerequisites. Confirm decision and closure. | Refresh detail, directory and review history. |
| Ask, stream, stop, start/load saved session and send turn | AI/read | R and valid message/session; stop cancels client transport | Structured answer or stream outcome; update saved revision |
| Analyze, start workflow, refresh status, view report | AI/read | I and scoped case access; prevent parallel start | Render server state and report; poll status boundedly |
| Approve, reject, request evidence | AI/business command | I, permitted human, applicable C, still pending, confirm | Refresh item, workflow and pending queue |
| Search policy, ask, read upload status, index document | AI/read/write | Tenant/ACL plus K for upload; confirm file and metadata | Show snippets/citations or server indexing receipt |

All state-changing errors preserve the user's inputs where safe. Version mismatch requires reload and an explicit new submission. Reconcile a timed-out supported command using its original key and payload. Check current record or approval state for other commands. Payments, transfers, administrator and bulk actions are outside the current workspace. See [traceability](15-requirements-traceability.md) for endpoint-level mapping.

## Monitoring alerts

Use server-side date, risk-score and rule sorting with stable ID tie-breaking. Support UUID or rule-prefix search, a transaction ID filter and a UTC date range. Show case actions only for returned case references and preserve the existing investigation permissions on drill-down. The monitoring table has no write actions.

## Administration and audit grids

P28–31 use items and nextOffset, except the role catalog and current managed grants, which are arrays. Reset offset and selected row details on filter or source change. Use source-defined ordering, limit and filters. Confirm protected actions with the target named. View audit details locally from the selected result and resolve linked record IDs through their own APIs.
