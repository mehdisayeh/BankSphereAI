# BankSphere AI workspace

This frontend hosts the Assistant, Investigation and Knowledge Base workspaces. Contextual Copilot is available inside the Assistant. It uses the existing BankSphere Identity authorization-code flow and same-origin Gateway API contracts. The execution view observes workflows and presents approval history and advisory reports. Workflow start and review decisions remain the existing authorized API operations.

## Build and checks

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

Open all authorized executions at `/app?view=investigations`. Append `&case=<case-id>` for a case-scoped history link. Start the execution through the existing Gateway operation with the appropriate grant, refresh history, select the execution, and choose **Watch progress**.

The shell implements BankSphere Identity sign-in. Production issuer, ingress, tenant grants and Entra browser onboarding remain deployment acceptance items. The [API contracts](../docs/frontend/02-api-contracts.md) document replay, legacy checkpoints and saved-session limits.

Open `/app?view=knowledge` for the policy directory, upload form, lifecycle controls, semantic search and grounded answers. The backend requires a configured subject-to-tenant assignment and a document ACL match. Policy writes also require compliance-officer. Permanent deletion becomes available after the configured archive retention period.

The Copilot accepts customer, bank account, transaction, fraud investigation, credit application and compliance case references. A future entity detail page can pass `context={{ entityType, entityId }}` with the existing `send` prop to fix the context. The panel streams policy guidance and authorized synthetic evidence, and cancels on request or unmount. Operational entity evidence requires an approved projection. [Policy configuration](../docs/policy-knowledge.md) ? [AI workspace behavior](../docs/frontend/10-ai-user-experience.md)

The Administration workspace uses the native Identity capability endpoint to show the authorized Users, Roles and permissions, Resource access or Audit logs views. See [administration workspace and bootstrap](../docs/frontend/17-administration.md) for deployment configuration and audit coverage.
