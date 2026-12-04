# Operations dashboard and analytics

P07 combines the independently authorized dashboard sections with profile and task shortcuts. Link eligible investigators to pending approvals. Keep report generation and workflow-specific errors in their owning workflow views.

Load each authorized section independently from `GET /operations/dashboard/{section}` through the Gateway. All sections use the same `DashboardSection` response. Keep successful sections visible when another section returns 503 or the Gateway cannot reach it. A 403 indicates that the caller cannot open that section. A successful response with zero counts or empty groups indicates no matching authorized data. Use the same explicit `fromUtc` and `toUtc` across section requests for synchronized charts.

| Section | Current snapshot | Selected period | Owning source |
| --- | --- | --- | --- |
| `customers` | `total`, `type`, `segment`, `status`, `kycStatus` | `onboarded` by customer-since date | Customers SQL |
| `accounts` | `total`, `type`, `currency`, `status`, `frozen`, `suspended`, `restricted` | `opened` | Accounts SQL |
| `transactions` | `total` | `total`, `incoming`, `outgoing`, `direction`, `type`, `status`, `amountByCurrency`, `activity`, `volumeByCurrency`; ten recent records maximum | Transactions SQL |
| `monitoring` | Observed period only | `suspiciousTransactions` (distinct transaction IDs), `detectionRule` (observed alert counts), `detections` (observed alert events) | Transactions event projection |
| `fraud` | `total`, `severity`, `status`, `open`, `overdue`, `pendingHumanReviews`, `resolved`, `closed` | `created`, `resolved` (persisted transitions, including subsequent resolutions) | Fraud Investigation SQL |
| `credit` | `total`, `status`, `product`, `pendingReviews`, `humanDecision`, `requestedByCurrency` | `created`, `latestSubmission`, `decisions` | Credit Assessment SQL |
| `compliance` | `total`, `status`, `type`, `risk`, `decision`, `pendingReviews`, `overdue`, `completed` | `opened`, `reviewStarted`, `decisions` | Compliance SQL |
| `ai` | `workflowsByState`, `pendingApprovals` | `executionStarts` by recorded start time | AI SQL checkpoints, execution history and approvals |

Incoming transactions are persisted credits. Outgoing transactions are persisted debits. Monetary values are gross recorded amounts, grouped by ISO currency. Account restriction counts use active restrictions. Fraud open and overdue counts use active cases and the recorded review due time. Pending fraud reviews count undecided review requests on active cases. Credit decisions count persisted human approvals and rejections. Latest credit submission uses the persisted submission timestamp, which can move on resubmission. Compliance pending includes open, under-review and awaiting-evidence cases. Completed includes approved, rejected and closed cases. AI snapshots describe the current checkpoint per case and eligible, unexpired approvals of the current revision. The period series counts each authorized execution once, using its recorded start. Lease recovery uses the same ID. Legacy checkpoints with unknown start contribute to the snapshot only.

## Chart contract

For section requests, use banking-reader for Customers, Accounts and Transactions, investigator access for Monitoring, Fraud and AI, credit-officer for Credit and compliance-officer for Compliance. The service measures only records within the caller's exact collection read scope. Monitoring scopes by transaction UUID, and workflow activity retains the case visibility rules. Section access alone does not grant record detail access.

| Section | Display and destination |
| --- | --- |
| Customers | Total card, horizontal breakdown bars and onboarded activity bars. Open the customer directory with a matching supported filter. |
| Accounts | Total and restricted-state cards, status/type counts and opened activity bars. Open the accounts directory; currency is a grouping of account counts. |
| Transactions | Period count, incoming and outgoing cards, activity line, separate currency volume series and recent table. Open TX-04 or a returned transaction UUID. |
| Monitoring | Distinct suspicious transactions card, detection rule bars and detection counts over time. Open the alert list; display known activity with the coverage state. |
| Fraud | Open, overdue and pending reviews cards, severity/status bars and created/resolved lines. Open the fraud queue or applicable supported filtered view. |
| Credit | Pending review card, status/product bars, decision trend and requested amount totals by currency. Open the credit queue. |
| Compliance | Pending review, overdue and completed cards, risk/status bars and opened/decision activity. Open the compliance queue. |
| AI | Pending approvals card, workflow states and execution-start series. Open P21 or P27 under the applicable policy. |

Display snapshot values as of each section's read time, UTC window labels, a textual chart summary and an accessible data table. Apply a drill-down filter only when the target endpoint implements compatible semantics. Otherwise open its authorized directory.

`fromUtc` is inclusive and `toUtc` is exclusive. Send ISO 8601 UTC timestamps. The default window is the trailing 30 days ending at the service clock, with a 366-day maximum. The earliest accepted date is 1970-01-01 UTC and the end cannot be in the future. The service uses UTC as its business aggregation timezone. Set `interval=day|week|month`. Weeks start Monday, months start on day one, and UTC midnight defines day boundaries. Chart points report clipped bucket bounds and the calendar bucket start as their date label.

Each named metric is an array of `DashboardValue` objects with `label`, `value`, `unit`, nullable `currency`, and nullable `fromUtc` and `toUtc`. Time series contain zero-count buckets within the returned window. A currency series exists for each currency observed in the window. Keep currency series separate. Snapshot metrics reflect the serving source at read time. Period distributions describe the selected records and use their persisted attributes at read time. Trends are based on recorded dates and transitions. `readAtUtc` is a query timestamp. Monitoring also returns `coverage.status=observedEvents` and the latest authorized detection timestamp when available. Coverage starts with the new event subscription unless older events are replayed. If the broker cannot be reached, a window with observed events returns `coverage.status=sourceUnavailable` and only known activity. With no authorized events in that window, the section returns 503.

The API exposes neither authoritative account balances nor historical state snapshots. Read authorized execution history from AW-12 through AW-14. Refresh on entry and provide a per-section retry, respecting Gateway rate limits.
