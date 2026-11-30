# Roles and permissions

[BankingSecurity](../../src/BuildingBlocks/BankSphere.Security/BankingSecurity.cs) defines six independent role policies. A named role policy requires authentication, the corresponding role and permission, and banking scope. Six permission-only aliases use `permission:<name>`. The Gateway adds two AND policies. Shared security also defines an internal service identity policy. This is 15 named policies across shared banking security and Gateway composition, excluding framework defaults and separate host-specific protocol gates.

| Role | Module and pages | Tabs and read | Buttons, forms and row actions | Restrictions |
| --- | --- | --- | --- | --- |
| banking-reader (R) | Customers, Accounts, Fraud directory, Credit directory and status, Assistant, Knowledge | Customer details/eligibility, account owners/transactions, fraud queue/summary/evidence/reviews (Entra queue also requires F), credit directory/status (Entra directory also requires credit-officer), chat and policy reads | Open detail rows, submit chat/search; saved conversations are owner-bound | Reader alone cannot create banking records, decide cases or ingest knowledge |
| banking-operator (O) | Customer, account, fraud and credit entry pages | Write responses supply created/updated records | Create customer/account/case/credit, update contact, attach evidence, request review | Detail pages also need R; O alone cannot open the read tabs or decide |
| fraud-reviewer (F) | Fraud | Combine R for case workspace and AI tabs or approvals | Banking decision API requires F and current assigned reviewer; the case workspace additionally needs R; AI decisions need I plus active human/session/case checks | Compliance routes may also require C; keep assigned review and AI approval distinct |
| credit-officer | Profile; credit capability requires additional role | Entra credit directory and internal credit MCP summary under combined reader and officer checks | No dedicated client credit decision command | No implied banking-reader |
| compliance-officer (C) | Compliance and optionally Knowledge/Fraud | Compliance directory, customer history and detail; R additionally required for knowledge; I also required for enhanced fraud approval | Create compliance case, upload policy with R, enhanced approval with I | Tenant, ACL and case rights still apply |
| simulator (S) | No dashboard module | Own profile | TX-03 reserved for synthetic automation | No implicit banking permissions |

Each authenticated role can open P07 and P08. Use the catalog policy predicate for **every API operation** and its associated page, tab, button, form and row action. Hide permission-denied affordances, disable authorized controls during requests or when blocked by entity state, render readable fields read-only when the write policy is absent. Bulk buttons and selection are omitted across the release because there are no bulk commands. Default home is P07 with role-specific shortcuts. Registration starts with none of the six roles. Administrative role grant is deployment-only. UI authorization complements server authorization and never expands it.

The banking APIs require an explicit resource grant in addition to the applicable policies. Use role claims to decide which entry points to show. Use the service response to decide whether a known record can be opened or changed. A customer link in the Identity profile, a relationship in a response, and an assigned reviewer field each have their own meaning and confer no general record access. See the [resource authorization rules](../resource-authorization.md).

Show the customer directory to R. Its list and selection controls contain only customers with a read grant. A customer write grant alone does not make the record discoverable. New records appear after the approved read grant is provisioned.

Show the transaction directory to R. Each row requires an exact transaction read grant. Customer and account transaction tabs also require a read grant for the named parent.

Show the account directory to R. A customer's Accounts tab requires a customer read grant and lists only current ownership links to accounts that the caller can read. A new account appears after an account read grant is provisioned.
