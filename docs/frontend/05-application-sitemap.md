# Application sitemap

- P01 `/login` — Session (public)
- P02 `/auth/callback` — Session (public)
- P03 `/register` — Session (public)
- P04 `/confirm-email` — Session (public)
- P05 `/forgot-password` — Session (public)
- P06 `/reset-password` — Session (public)
- P07 `/` — Operations (auth)
- P08 `/profile` — Session (auth)
- P09 `/customers` — Customers (R or O)
- P10 `/customers/:id` — Customers (R)
- P11 `/accounts` — Accounts (R or O)
- P12 `/accounts/:id` — Accounts (R)
- P13 `/transactions/:id` — Accounts (R)
- P14 `/investigations` — Fraud (R for queue, R and F for Entra queue, O for opening)
- P15 `/investigations/:id` — Fraud (R)
- P16 `/credit-applications` — Credit (R or O)
- P17 `/credit-applications/:id` — Credit status (R) and full application review (credit-officer)
- P18 `/compliance-cases` — Compliance (C)
- P19 `/compliance-cases/:id` — Compliance (C)
- P20 `/assistant` — AI Assistant (R)
- P21 `/approvals` — Fraud (I)
- P22 `/app?view=knowledge` ? Knowledge Base (R)
- P23 `/forbidden` — Session (auth)
- P24 `/*` — Session (public)

Sidebar order is Operations, Customers, Accounts, Fraud, Credit, Compliance, AI Assistant, Knowledge. Session pages sit in the account menu or public authentication layout. Transactions live under Accounts. Approvals sit beneath Fraud. Use module → record → tab breadcrumb hierarchy, retaining the parent module when entering from a cross-domain link. For an account transaction, include the parent account breadcrumb when known. Open customer/account/transaction links from case facts only if the user has the read policy.

Public login restores a safe same-origin return path after callback. All operational pages require authentication. A missing role on a deep link opens P23 and preserves an accessible home link. A role-less confirmed user sees profile and access-provisioning guidance on P07. A global Transactions page can use TX-04. Monitoring and analytics can use the scoped G04 and G05 APIs. Administration depends on G13.
