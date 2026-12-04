# BankSphere AI workspace

This frontend hosts the Assistant, Investigation Workflows, Pending Approvals and Knowledge Base. The application uses the existing BankSphere Identity authorization-code flow and same-origin Gateway API contracts.

The Assistant offers saved, revision-checked conversations and stateless Quick questions. Quick questions stream from `POST /api/ai/chat/stream` and Stop preserves any received text. Saved replies appear after the complete exchange is committed. Scoped policy sources and evidence are displayed when the corresponding Knowledge Base, Copilot or investigation contract returns them.

## Source layout

- `src/app` owns the authenticated layout, query routes, navigation policies and workspace boundaries.
- `src/features` owns Identity session pages, Assistant, Investigations, Knowledge Base, Copilot, Administration and Audit. Investigation contracts and the SSE reader live with the investigation workspace.
- `src/shared` owns the Gateway response helpers, cancellable query hook and UI primitives. The theme preference is stored locally. Access and refresh tokens stay in memory.
- `src/tests` covers the session, routing and UI, shared transport and existing workspaces.

The Operations Dashboard at `/app?view=dashboard` loads each authorized section independently. It uses server-provided UTC activity buckets, current snapshots, observed monitoring coverage, and separate monetary series by currency. The original `/app` entry opens the Assistant.

## Core banking routes

| Routes under `/app?view=` | Gateway integration |
| --- | --- |
| `customers`, `customer&id=<uuid>` | Customer directory, details and eligibility, contact updates and creation, and customer-scoped account, transaction, credit and compliance reads. |
| `accounts`, `account&id=<uuid>` | Account directory, opening, detail, balance projection, lifecycle history, restrictions and versioned lifecycle actions. |
| `transactions`, `transaction&id=<uuid>` | Global and parent-scoped transaction discovery, transaction detail, related fraud cases and authorized detection history. |

Record tabs use `tab` in the URL. Directory searches, filters and page numbers are retained in memory within the signed-in workspace. Related record links use the target service's policy and resource checks on open. Account and customer creation receipts do not imply a subsequent read grant. An ambiguous supported command can be checked with the original idempotency key and payload through the reconcile-only request; write commands are not retried automatically.

The transaction simulator remains an automation endpoint. Account opening needs a configured or development product and branch catalog. Activation uses server-provisioned eligibility, and closure depends on a recent authoritative zero-balance projection.


## Risk and investigation routes

| Routes under `/app?view=` | Gateway integration |
| --- | --- |
| `monitoring`, `monitoring-alert&id=<uuid>` | Observed alerts, related banking records and authorized fraud references. Transaction tabs use the same directory with a fixed transaction scope. |
| `fraud`, `fraud-case&id=<uuid>` | Fraud directory and transaction-scoped discovery, manual intake, assignments, evidence, notes, escalation, independent review, human decisions, case lifecycle and timeline. The AI tab reuses the case execution workspace and its advisory reports. |
| `credit`, `credit-application&id=<uuid>` | Application queue, status and officer detail, operator intake and document resubmission, assigned officer assessment and recommendation, independent review and decision. |
| `compliance`, `compliance-case&id=<uuid>` | Compliance queue and case detail, manual screening, KYC, due diligence, protected references, risk factors, human decisions and closure. |

The customer and transaction detail tabs share the scoped risk directories. Supported dashboard breakdowns link to filtered queues. The Gateway applies role, tenant, actor and exact grant checks. Case editors submit versioned commands and keep uncertain requests available for explicit reconciliation within the signed-in workspace.


## Build and checks

The [F06 readiness report](../docs/frontend/18-f06-readiness.md) records frontend regression results, Gateway verification and outstanding browser acceptance.

Use Node.js 24 and run from this directory.

```powershell
npm ci
npm run build
npm run lint
npm test
npm audit
```

## Run with the local Aspire stack

From the repository root, build the workspace first. Configure the development Gateway origin and Identity registration using the existing browser authentication topology.

```powershell
$env:Gateway__EnableBrowserAuthHarness = 'true'
$env:Gateway__WorkspaceDirectory = (Resolve-Path frontend/dist).Path
./scripts/Start-LocalStack.ps1
```

Open `https://localhost:7143/app` once the stack is ready. With a workspace directory configured, Gateway serves the workspace and AppHost registers `banksphere-workspace` at the same exact callback. Without the directory, the development flag continues to serve the original authentication harness. Supply the existing stack prerequisites and provision a confirmed Identity user with banking-reader. Investigations additionally require fraud-reviewer and independently configured exact case grants. Approval history also depends on the existing approval grants. [Browser authentication](../docs/frontend/browser-authentication.md) and [resource permissions](../docs/frontend/04-roles-permissions.md)

## Deploy

Build using `npm ci` and `npm run build`. Mount the resulting `dist` directory as read-only deployment content and set `Gateway__WorkspaceDirectory` to its absolute path on the Gateway host. Gateway serves the shell on `/app` and `/app/auth/callback` and versioned static assets under `/app/assets/`. The public HTTPS origin must match the Identity issuer and discovery URLs. Register the `banksphere-workspace` public client and its exact origin plus `/app/auth/callback`. For another approved client ID, change the `banksphere-client` meta value at build time and register the same value in Identity. Keep Gateway API and stream routing on that origin and preserve incremental SSE delivery at ingress.

Open all authorized executions at `/app?view=investigations`. Append `&case=<case-id>` for a case-scoped history link. Use **Start AI investigation** in the case-scoped workspace or the Fraud Investigation AI tab. Gateway checks the exact case write grant and evidence eligibility. Refresh history while starting to discover the running execution, then choose **Watch progress**. Stopping observation leaves the start request and workflow independent. Stage timings come from the event journal and validated outcomes come from the persisted execution.

**Pending Approvals** lists the server-scoped queue with cursor paging and links to the case, execution, advisory report and authorized evidence. Approve, Reject and Request more evidence submit the loaded checkpoint version. Gateway enforces exact grant, expiry and reviewer independence. The decision contract records the disposition and has no free-text rationale field. Authoritative fraud decisions remain in the Fraud Investigation record.

The shell implements BankSphere Identity sign-in. Production issuer, ingress, tenant grants and Entra browser onboarding remain deployment acceptance items. The [API contracts](../docs/frontend/02-api-contracts.md) document replay, legacy checkpoints and saved-session limits.

Open `/app?view=knowledge` for the policy directory, upload form, lifecycle controls, semantic search and grounded answers. The backend requires a configured subject-to-tenant assignment and a document ACL match. Policy writes also require compliance-officer. Permanent deletion becomes available after the configured archive retention period.

The Copilot accepts customer, bank account, transaction, fraud investigation, credit application and compliance case references. All six entity detail pages reuse the contextual drawer with the current record fixed. The stream delivers status, evidence and citation events followed by the advisory response. Cancelling or closing the drawer aborts the request. Entity evidence is limited to approved synthetic transactions and fraud cases with a matching readable synthetic transaction. Customer, account, credit and compliance contexts provide policy guidance. [Policy configuration](../docs/policy-knowledge.md) ? [AI workspace behavior](../docs/frontend/10-ai-user-experience.md)

The Administration workspace uses the native Identity capability endpoint to show the authorized Users, Roles and permissions, Resource access or Audit logs views. See [administration workspace and bootstrap](../docs/frontend/17-administration.md) for deployment configuration and audit coverage.
