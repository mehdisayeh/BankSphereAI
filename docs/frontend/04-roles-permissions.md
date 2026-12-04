# Roles and permissions

Native Administration Accounts, Roles, Resources and Audit are dedicated, mutually exclusive deployment-configured subject duties. Obtain them through AD-01. Banking roles and grants still determine operational audit visibility, with separate current case/approval authorization and Knowledge Base tenant/ACL enforcement. [Administration and audit policies](02-api-contracts.md#administration-and-audit)

[BankingSecurity](../../src/BuildingBlocks/BankSphere.Security/BankingSecurity.cs) defines six independent role policies. A named role policy requires authentication, the corresponding role and permission, and banking scope. Six permission-only aliases use `permission:<name>`. The Gateway adds two AND policies. Shared security also defines an internal service identity policy. Two reference-data policies allow the relevant specialist or operator. This is 17 named policies across shared banking security and Gateway composition, excluding framework defaults and separate host-specific protocol gates.

| Role | Module and pages | Tabs and read | Buttons, forms and row actions | Restrictions |
| --- | --- | --- | --- | --- |
| banking-reader (R) | Customers, Accounts, Fraud directory, Credit directory and status, Assistant, Knowledge | Customer details/eligibility, account owners/transactions, fraud queue/summary/evidence/reviews (Entra queue also requires F), credit directory/status (Entra directory also requires credit-officer), chat and policy reads | Open detail rows, submit chat/search; saved conversations are owner-bound | Reader alone cannot create banking records, decide cases or ingest knowledge |
| banking-operator (O) | Customer, account, fraud and credit entry pages | Write responses supply created/updated records | Create customer/account/case/credit, update contact, attach fraud or credit evidence, request fraud review, assign investigators, add notes and run fraud lifecycle actions. Resubmit document-pending credit applications. | Detail pages also need R; O alone cannot open the read tabs or decide |
| fraud-reviewer (F) | Fraud | Combine R for case workspace and AI tabs or approvals | Banking decision API requires F and current assigned reviewer; the case workspace additionally needs R; AI decisions need I plus active human/session/case checks | Compliance routes may also require C; keep assigned review and AI approval distinct |
| credit-officer | Credit assessment and review | Full application, financial and evidence details, calculations, recommendations and decision history with exact application read grant | Assign at assessment start, request documents, assess, recommend, request independent review and submit assigned human decision with exact application write grant | Assessments and review requests use the assigned officer. Decisions use the separately assigned reviewer. |
| compliance-officer (C) | Compliance and optionally Knowledge/Fraud | Compliance directory, customer history and detail; R additionally required for knowledge; I also required for enhanced fraud approval | Create compliance case, run scoped case review, evidence, screening, KYC, diligence, risk, decision and closure commands. Upload policy with R and perform enhanced fraud approval with I. | Tenant, ACL and case rights still apply |
| simulator (S) | No dashboard module | Own profile | TX-03 reserved for synthetic automation | No implicit banking permissions |

Each authenticated role can open P07 and P08. Use the catalog policy predicate for **every API operation** and its associated page, tab, button, form and row action. Hide permission-denied affordances, disable authorized controls during requests or when blocked by entity state, render readable fields read-only when the write policy is absent. Bulk buttons and selection are omitted across the release because there are no bulk commands. Default home is P07 with role-specific shortcuts. Registration starts with none of the six roles. Administrative role grant is deployment-only. UI authorization complements server authorization and never expands it.

The banking APIs require an explicit resource grant in addition to the applicable policies. Use role claims to decide which entry points to show. Use the service response to decide whether a known record can be opened or changed. A customer link in the Identity profile, a relationship in a response, and an assigned reviewer field each have their own meaning and confer no general record access. See the [resource authorization rules](../resource-authorization.md).

Show the customer directory to R. Its list and selection controls contain only customers with a read grant. A customer write grant alone does not make the record discoverable. New records appear after the approved read grant is provisioned.

Show the transaction directory to R. Each row requires an exact transaction read grant. Customer and account transaction tabs also require a read grant for the named parent.

Show the account directory to R. A customer's Accounts tab requires a customer read grant and lists only current ownership links to accounts that the caller can read. A new account appears after an account read grant is provisioned.

Operational writes use `BankingResources:Subjects:{subject}:Write` with local Identity and `Authentication:Entra:WriteResources:{subject}` with Entra. Entra reads continue to use `Authentication:Entra:Resources:{subject}`. Configure the matching FraudCases, CreditApplications or ComplianceCases IDs. Entra fraud operator actions require the mapped banking-operator role. Stock Entra fraud investigator assignments supply R and F, and operators need their own delegated role and grant. Credit document intake and credit review similarly have separate role requirements. Tenant, verified human identity and route policy checks still apply.

Account balance and history require R with the exact account read grant. Activation, suspension and closure require O with the exact account write grant. Freeze, unfreeze and restriction changes require C with the exact account write grant. Keep account write buttons and read tabs gated separately. Fraud and credit reference policies accept the relevant specialist or O, with the corresponding role, permission and banking scope.

## Operations dashboard permissions

| Sections | Existing access policy | Scope |
| --- | --- | --- |
| Customers, accounts, transactions | `banking-reader` | Exact owning resource read grants |
| Fraud | `banking-reader` and `fraud-reviewer` | Exact fraud case read grants |
| Monitoring and alerts | `banking-reader` and `fraud-reviewer` | Read grants on transaction, account and customer; case linkage also requires its exact read grant |
| Credit | `credit-officer` | Exact application read grants |
| Compliance | `compliance-officer` | Exact compliance case read grants |
| AI | Interactive `banking-reader` and `fraud-reviewer` | Existing approval grants and live banking case authorization; enhanced-compliance approvals require their existing compliance policy |

The Gateway and owning API enforce role policies. Entra continues to validate the configured tenant and human identity. Write grants do not confer dashboard access.

Saved conversation creation, discovery, transcript, rename and deletion use R and the authenticated owner. Entra conversation ownership includes the validated tenant. Workflow history, execution detail and SSE require I and the exact case read grant. Enhanced compliance history requires C in addition to I. Approval history also requires the existing human and approval case grants. A report reference carries only the read access of its underlying resource and case evidence. Existing write, requester/reviewer separation and approval deadlines govern decisions.
