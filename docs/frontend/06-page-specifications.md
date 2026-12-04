# Page specifications

The paths in the original page matrix identify logical screens. Use the [canonical Gateway URLs](05-application-sitemap.md) for links and reloads. Forms, tables and actions join through the contract IDs. Display a KPI only where P07 provides a corresponding API metric.

| Page and route | Module / access | API | Layout, primary interaction and entry |
| --- | --- | --- | --- |
| P01 `/login` | Session / public | ID-01, ID-04, ID-02, ID-08 | Email, password, optional authenticator code; resume validated return route |
| P02 `/auth/callback` | Session / public | ID-08, ID-12 | Validate state and finish PKCE; show sign-in failure and restart |
| P03 `/register` | Session / public | ID-01, ID-03 | Display name, email, password; generic confirmation instruction |
| P04 `/confirm-email` | Session / public | ID-05 | Confirm email and token; return to login |
| P05 `/forgot-password` | Session / public | ID-06 | Email input and generic acceptance |
| P06 `/reset-password` | Session / public | ID-07 | Email, token and new password; return to login |
| P07 `/` | Operations / auth | ID-12 and eight dashboard GETs | Role-filtered shortcuts and permitted record lookups |
| P08 `/profile` | Session / auth | ID-09–12 | Profile and Security tabs; change password, revoke sessions, sign out |
| P09 `/customers` | Customers / R or O | CU-01–02, CU-05 | Search, filter and page readable customers with R. Open the create drawer with O. |
| P10 `/customers/:id` | Customers / R | CU-02–04, AC-04, TX-05, CR-04, CO-04 | Overview, Contact, Documents, Eligibility and readable cross-domain history. Show compliance history with C and the required grants. Edit contact with O. |
| P11 `/accounts` | Accounts / R or O | AC-01–03 | Search, filter and page readable accounts with R. Open the account drawer with O. |
| P12 `/accounts/:id` | Accounts / R | AC-02, AC-05–13, TX-01 | Overview, Owners, Transactions; link owner and transaction by ID |
| P13 `/transactions/:id` | Accounts / R | TX-02, FR-07 | Transaction facts and linked account, customer and fraud cases where authorized |
| P14 `/investigations` | Fraud / R or O | FR-01–02, FR-06–07 | Filter and page through granted manual and monitored cases, including pending reviews. Open a case with O. Entra queue access requires R and F |
| P15 `/investigations/:id` | Fraud / R | FR-02–05, FR-08–14, AW-01–06 | Summary, Evidence, Review, Timeline and conditional AI tabs. Link customer, account and transaction. |
| P16 `/credit-applications` | Credit / R or O | CR-01 through CR-04 | Page through readable applications, filter by status and product, open status details or the submission drawer |
| P17 `/credit-applications/:id` | Credit / R or credit-officer | CR-02 and operational credit routes | Status, terms and officer. With credit-officer and exact application read access, show Financial profile, Evidence, Assessments and History. |
| P18 `/compliance-cases` | Compliance / C | CO-01–04 | Browse and filter readable compliance cases, open case details or open a case |
| P19 `/compliance-cases/:id` | Compliance / C | CO-02 and operational compliance routes | Overview, Screening, KYC and diligence, Evidence, Risk and Review history. Link customer with R and an exact customer read grant. |
| P20 `/assistant` | AI Assistant / R | AI-02 through AI-09 | One-shot, streaming or saved conversation with owner-scoped directory, search, rename and delete |
| P21 `/approvals` | Fraud / I | AW-07–11 | Pending approvals, cursor paging, detail drawer and review actions |
| P22 `/app?view=knowledge` | Knowledge Base / R | KB-01 through KB-10 | Filter and page authorized documents, inspect versions, manage lifecycle, search and ask |
| P23 `/forbidden` | Session / auth | - | Explain access was denied and provide navigation to permitted workspace |
| P24 `/*` | Session / public | - | Unknown application route with home or sign-in link |

## Shared interaction contract

Use the module breadcrumb, record title, returned status and a context action bar on each record page. Read the route UUID before rendering dependent fields. Show an initial skeleton, a field-level message for invalid input, a not-found view for absent or concealed records, a retry panel with correlation ID for load failures, a sign-in flow for expired authentication, and P23 for policy denials. Never reuse a cached record from a previous signed-in user. Detail pages display returned fields with meaningful labels and retain independent loading/error states for eligibility, transactions, AI analysis and policy sources. Preserve unsaved inputs on validation and version conflicts. Keep financial and fraud commands pending until confirmed by the API. On success announce completion, use the returned version or record, and invalidate touched reads. Visibility and read-only rules are in [permissions](04-roles-permissions.md).

## Record layouts

- **P09–10.** Open from sidebar, a returned create result, an account owner or a fraud case. Summary shows customer number, type, segment, status and KYC. Contact, Documents and Eligibility display their authorized projections. The Accounts tab uses AC-04 and shows the current ownership type for this customer. A Transactions tab can use TX-05 to page readable transactions recorded for this customer. Credit history uses CR-04 and requires customer and application read grants. Risk and contextual chat require approved resource and data-projection rules under G07.
- **P11–13.** Account record shows product/type, status, currency, limits and ownership. Load the balance separately via AC-05. Show booked, available and pending amounts with the currency, source and as-of UTC. If the projection is missing, show “Balance unavailable.” Use the Lifecycle tab for AC-06 and display active and historical restrictions from account detail. Display actor, timestamp, reason and state change in the history. Enable lifecycle actions only with the applicable policy, write access and eligible state. Refresh detail, history and balance after a confirmed command. Owners lists returned ownership links and periods. Transactions maintains filter state in the account route, paginates from TX-01 and opens P13. In P13 show amount/currency, direction, type, status, reference and date from TX-02. Use a detail panel for returned metadata. Keep stale account data visible when the transaction tab fails, with timestamp and retry.
- **P14–15.** Queue supports case number or UUID search, transaction lookup and pending reviewer filtering. Manual opening is available with the operator policy. Overview shows case number, related record IDs, severity, priority/risk and due date where returned. Evidence lists immutable evidence references. Review lists reviewer, reason and disposition. AI tabs gate on I and resource authorization and have their own analysis/report loading and error states. Attach/request/decide buttons appear only for authorized operators/reviewers with eligible case state. Show current investigator and team, resolution code and summary, and closure time. Use FR-08 for the newest-first timeline. Refresh details, timeline and related queue or AI status after mutations.
- **P16–17.** The credit directory shows product, requested amount and currency, term, status, submission time and officer when present. Status view shows application number, requested product, purpose, amount/currency, term, submitted and reviewed dates and officer when present. Open by application ID. The officer view shows declared financials, income, debts, obligations, collateral and protected document references. Show stored DTI, disposable monthly income, policy version, risk factors and assessor, plus separate recommendation, review and decision histories. O-only users get the submission result and use independently authorized document and resubmission actions.
- **P18–19.** Case type, case number, status, jurisdiction, related customer, risk, reason, due date, decision and rationale where returned. Open from create result or lookup. Preserve screening source on the creation form and show it on the case. Show screening source and disposition, KYC findings and next review date, diligence level and findings, risk rationale, protected references, responsible officers and review transitions. Use the persisted decision and rationale after closure.
- **P20.** Composer, current transcript, mode control and Stop for a live stream. List saved conversations with title search and pagination. Open an item to restore its retained transcript. Rename and delete with the displayed revision, refresh on conflict and remove expired items. Preserve visible partial output when interrupted and label it accordingly. Show provider failure and retry with user initiation. Keep input and answers out of shared browser caches.
- **P21.** The approval drawer presents server disposition, revision, case context, deadline and decision controls. The pending list uses the server cursor and refreshes after a successful decision.
- **P22.** The document directory filters and pages on the server. Select a document to inspect current metadata, the index state and accessible history. Compliance officers with ACL access can upload or replace, edit metadata, change lifecycle, retry indexing and delete after configured retention. Search renders source excerpts and Ask renders validated policy citations. The upload form shows request progress while awaiting a server result.
- **P07–08.** Home presents permitted workspace links, with optional explicit known-ID lookups. Profile derives identity from ID-12 and exposes security commands. Revocation or password change that invalidates this session clears local state and returns to login.

Use [tables and actions](08-tables-and-actions.md) for paging and action outcomes and [forms](07-forms-and-validation.md) for all editors. P23 and P24 require no domain data. Registration, confirmation and recovery preserve generic outcomes where the service does so.

## Transaction monitoring

Use the alert directory and detail endpoints for fraud reviewers. Show the UTC detection time, rule, score and observed processing status. Link to investigation details only when the API returns a case reference. Filter by transaction ID to show its detection history. A case may appear after the detection due to asynchronous delivery. Show an unavailable state if the source cannot be read. See [the API contract](02-api-contracts.md).

## Investigation execution view

In P15, keep the current case status and the execution history together. Show a pageable case execution list with filters for state and start time. Open a retained execution by its execution ID. Show timestamps, current state for that execution, validated stages, authorized evidence links, approval history and the advisory report when available. Start the existing workflow action independently of the SSE subscription. Show observed stage and tool events in sequence and reconnect from the last processed ID. Use the retained execution detail to recover after disconnect and render terminal outcomes from the server. Keep stop watching separate from cancellation of an initiating request.

## Additional routes and components

| Page | Header, data and primary interaction |
| --- | --- |
| P07 Operations | Window and interval controls above independently loading section cards. Render [the eight dashboard sections](11-dashboard-analytics.md) with coverage, read time, section retry and authorized drill-down. |
| P25 Transactions | R and exact transaction read grants. TX-04 directory columns date, direction, type, status, amount/currency and reference. Apply only TX-04 filters and sort, reset paging on change and open P13 from a row. Scoped customer and account histories keep their own parent checks. |
| P26 Monitoring | Investigator policy and exact transaction read grants. Alert directory columns detection time, rule, risk score, status and visible case reference. Use server search, filters, sort and paging. Detail separate from list. Link case only from an authorized reference. Show coverage and per-request unavailable state. |
| P27 AI investigation executions | Investigator policy and exact fraud case read access. AW-12 directory, AW-13 case history, AW-14 execution detail and AW-15 stream. Display case/execution IDs, start, status and report availability. Reuse approval drawer and show authorized evidence links. |
| P28 Users | Accounts, Roles or Resources duty. Directory columns display name, email, enabled, confirmed and lockout. Detail tabs show effective roles and, for Accounts, sessions with client, last use, expiry and revocation. Confirm commands against named user and refresh server state. |
| P29 Roles and permissions | Roles duty. Read catalog, display role and associated permissions, assign/revoke role from manageable user detail. Preserve separate confirmation and eligibility checks. |
| P30 Resource access | Resources duty. Show selected user, catalog filters for resource and mode, current managed grants and pageable grant history. Display UUID and mode on each action. Confirm and refresh grants and history after a response. |
| P31 Audit logs | Choose from independently entitled sources. Table columns actor, action, entity, UTC time and outcome. Drawer shows correlation and bounded before/after state. Use [source-specific query parameters](02-api-contracts.md#administration-and-audit) and grant-checked links; reset filter/paging/detail on source change. |

Use contextual Copilot on P10, P12, P13, P15, P17 and P19 only with a supported resource reference and the CP authorization contract. Offer a separate advisory drawer, explicit send and stop, and a visible evidence-availability state. Preserve the underlying record and its form when opening or closing the drawer. For administrative ambiguous outcomes refresh the affected state and ask the user to confirm any further command. The G14 protocol applies to the banking commands enumerated in its contract.
