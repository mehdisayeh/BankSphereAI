# Design system

Use an internal operations shell with a compact sidebar (232px expanded), top bar, breadcrumb and a fluid content region. Use Inter for UI with system fallback and tabular numerals for amounts and dates. Body 14–16px, labels 13–14px, section titles 18–20px, page titles 26–30px. Use a 4px spacing base with 8, 12, 16, 24 and 32px tokens. Use a 12-column desktop grid, collapsing to one column at narrow widths. Keep read order consistent when panes stack.

At 1200px use a persistent sidebar and paired work panes. Below 1024px collapse navigation to a labelled toggle and stack detail panes as needed. Below 640px use one column, full-width forms and a scrollable table region with keyboard access. Keep sort buttons in headers with `aria-sort`, row actions reachable without hover and visible focus in both themes. Put severity, status, amount/currency and timestamps ahead of secondary metadata. Keep draft controls reachable when a drawer opens. Use polite notifications for confirmed changes and persistent inline failure with correlation ID. Include amount, unit, currency and period in chart labels, with an equivalent data table and non-color series indicators.

| Semantic token | Light | Dark |
| --- | --- | --- |
| Canvas | #F4F7FB | #0C1422 |
| Surface | #FFFFFF | #162233 |
| Text | #142238 | #EFF4FC |
| Muted text | #43556C | #B2C1D5 |
| Border | #CAD5E3 | #3D516A |
| Primary | #164DB5 | #8BB6FF |
| Positive | #17653C | #7EE1A7 |
| Attention | #804B00 | #FFD189 |
| Critical | #AB273B | #FF9BAA |

Use solid primary buttons for one key action, outline secondary controls, text actions inside tables and destructive emphasis only for revocation or similarly consequential commands. Status and severity always pair color with text. Use labelled inputs with inline errors, grouped repeated rows and field-level descriptions for dates, currency and evidence hashes. Use dialogs for confirmation, drawers for editing and contextual detail, and full pages for complex keyboard navigation. Trap focus only in modal overlays, restore it to the launcher and announce mutation outcomes and loading. Persistent errors remain inline. Loading skeletons preserve dimensions. Empty views distinguish first use, no matching records and unavailable data. Aim for WCAG 2.2 AA, including contrast checks, visible focus, keyboard order, zoom, reduced motion, accessible table captions and chart descriptions. Charts and KPI shells are reserved for approved aggregates. Light/dark preference may persist as a nonsensitive setting.

```text
Operations                 [Profile]
Navigation | Workspaces available to this user
           | [Find customer] [Find account] [Open approvals]

Accounts / Account         [Status]
Overview | Owners | Transactions
[Status] [From UTC] [To UTC] [Reset]
Timestamp     Type       Amount       Status     [Open]
[Previous]                                      [Next]

Fraud / Investigation     [Severity] [Status]
Summary | Evidence | Review | AI analysis | AI workflow
Case facts and related records         [Permitted action]
Review/evidence grid                    [Detail drawer]

Assistant                                  [Mode]
Transcript and result status
[Message input                               ] [Send/Stop]
```
