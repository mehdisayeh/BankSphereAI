# Application sitemap

The route keys below serialize as `/app?view=<key>`. Use `id` for record UUIDs and retain `case` for investigation execution workspace links. Use the existing `/app/auth/callback` for P02. Gateway serves the shell on those two paths. Preserve existing Assistant default and existing `investigations`, `knowledge`, `administration` and `audit` query links while introducing the explicit dashboard route.

| Navigation group | Route keys and page IDs |
| --- | --- |
| Public session | login P01, callback P02, register P03, confirm-email P04, forgot-password P05, reset-password P06 |
| Operations | dashboard P07, monitoring P26 |
| Banking | customers P09, customer P10, accounts P11, account P12, transactions P25, transaction P13 |
| Casework | fraud P14, fraud-case P15, credit P16, credit-application P17, compliance P18, compliance-case P19 |
| AI | assistant P20, investigations P27, approvals P21, knowledge P22 |
| Administration | administration P28 with Users, Roles and permissions P29, Resource access P30, Audit logs P31 |
| User menu and fallback | profile P08 with Security tab, forbidden P23, unknown route P24 |

Use module, record and tab breadcrumbs and retain originating filters on return. Link authorized records by returned UUIDs across customer, account, transaction, alert and case pages. Open workflow context from the fraud record or execution list. Link active approvals only where the server returned the item. Route visibility follows authentication, roles and administration capabilities. Exact grant checks remain on each API request. Preserve a safe same-origin return route across sign-in, and use an accessible home link on denied and unknown routes.
