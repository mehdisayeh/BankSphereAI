# Operations dashboard and analytics

P07 is a permission-filtered launch page with profile and task shortcuts. For I, link to pending approvals. For R, surface account transactions through a known account, including the server count for the active query only. Report generation and failed dependencies remain local to their workflow views.

| Metric or chart | Meaning and source | Current availability | Required proposed aggregation |
| --- | --- | --- | --- |
| Customer count | Customer records in scope | No count/list | Customer read model with status and as-of |
| Account status breakdown | Accounts by returned lifecycle state | AC-03 provides read-scoped totals per filter | Approved aggregate counts grouped by status and currency where applicable |
| Transaction count | TX-01 and TX-04–05 totalCount for active filters | Exact transaction grant scope, R, refresh with active grid | Portfolio aggregation and time-series metrics |
| Volume and trends | Aggregate transaction amounts by currency and date | No volume or series | Count and amount grouped by date/currency/status; no cross-currency sum |
| Suspicious activity | Detection rule matches | Event only | Monitoring read model with event time, rule and dedupe key |
| Open fraud and severity | Active cases by severity | FR-06 provides exact case-grant totals for the active filters | Approved aggregate counts grouped by severity, with an as-of timestamp |
| Credit activity | Applications by submission date/status | CR-03 provides exact application-grant totals for active filters | Approved aggregate counts over time |
| Compliance activity | Case count by case type and state | Filtered count of readable cases via CO-03 and CO-04 | Aggregate breakdowns by type and status |
| AI workflow activity | Runs by status and time | Known workflow and bounded approval page | Authorized execution activity aggregation |

G05 proposes authorized server aggregates with explicit time-zone and inclusive/exclusive boundaries, selected date range, timestamp/watermark, unavailable-source flags and stable scope dimensions. Use on-entry refresh and user refresh by default, polling only where justified and respecting 429. Metric permissions must reflect source data permissions and resource scope. Use consistent UTC windows for server date ranges, declared business timezone for labels, and explain omissions on partial aggregates. Require calibrated thresholds and reconciliation against an authorized known dataset before exposing cards.
