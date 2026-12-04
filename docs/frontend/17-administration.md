# Administration workspace

Use P28–31 and the [administration and audit contracts](02-api-contracts.md#administration-and-audit) to complete the current screens. A role-only principal does not inherit administration duties. Offer one distinct view per configured duty and preserve the server's protected-target result. Hide or disable commands until the current target response supplies `canManage`; retain read-only target details where permitted. Show exact grant ID and mode on confirmation and re-read grants, history and sessions after an ambiguous response.

Complete the audit picker with Transactions and Knowledge. Apply per-source filters and validation, keep Identity duty audit distinct from banking entitlements and show only current authorized rows. Distinguish an empty result from a denied or unavailable source, and keep actor, entity and correlation fields visible in the selected row's detail.

Open Administration in the existing Gateway-hosted React application. The navigation item appears after the authenticated capabilities request authorizes an administration duty.

| Duty | Workspace | Access |
| --- | --- | --- |
| Accounts | Users | Search, page, sort and view users, inspect email confirmation and effective roles and permissions, activate or deactivate accounts, manage lockout and revoke individual sessions. |
| Roles | Users and Roles and permissions | Discover the existing roles and permissions, assign and revoke roles for eligible users. |
| Resources | Users and Resource access | Select a user and an approved exact resource and grant or revoke read and write independently. Review grant history. |
| Audit | Audit logs | Filter Identity administration changes by actor, user, action, time range, outcome and correlation ID. Open record details to view the state change and correlation ID. |

Role, account, session and grant mutations require a separate confirmation in the workspace. Changes to account status, lockout, roles or grants invalidate the target user's sessions. Individual session revocation affects only the selected session. The account must have confirmed email before activation or new role or resource assignments. Directory searches may contain email addresses, so exclude these query strings from ingress and telemetry logs.

The Identity administration audit is written in the transaction that changes the account, role, session or grant. Its records contain actor and target UUIDs, timestamps, outcome, action, correlation ID and bounded state projections. Application logs, OpenTelemetry and pre-existing security audit entries have separate purposes and retention. Banking, AI approval and Knowledge Base audit queries are service-owned and independently authorized. Existing banking histories remain available through their resource-scoped record endpoints. Production audit retention and storage approval remain outstanding. See the [Gateway audit contracts](../api-gateway.md#operational-audit).

## Bootstrap and approvals

Operate within one dedicated native Identity deployment with one banking data boundary and its own Identity database, issuer and banking service stores. Native Identity does not have a tenant claim or tenant-partitioned banking data. Entra and development persona mode retain their own provisioning and authorization paths.

1. Create a separate confirmed and enabled native Identity account for each required duty. Use the existing Identity provisioning and sign-in process, apply the deployment's privileged-account controls such as MFA, and leave the banking roles empty. Obtain the subject UUID from the account's own authenticated profile.
2. After security and operations approval, set `Identity__Administration__DedicatedTenantDeployment=true` and configure the subject UUIDs under `Identity__Administration__Accounts__0`, `Identity__Administration__Roles__0`, `Identity__Administration__Resources__0` or `Identity__Administration__Audit__0`. Each subject can hold one duty. Administrative mutations against any configured administrator are forbidden. Perform changes to the bootstrap assignments through trusted deployment configuration.
3. Have the responsible service owners validate the exact resource UUIDs and approve each capability separately. For example, set `Identity__Administration__Catalog__Read__Accounts__0=<account-uuid>` and approve and configure the corresponding Write entry separately. Supported catalog keys are Customers, Accounts, Transactions, FraudCases, CreditApplications, ComplianceCases and AiApprovals. AiApprovals use the investigation case UUID and leave the existing human, downstream evidence, reviewer/requester and enhanced compliance checks in force.
4. Apply the Identity `AddAdministrationAudit` and `AddManagedResourceGrants` migrations, then set `Identity__Administration__Enabled=true` on Identity. Review the settings before rollout and validate the Gateway issuer, native session routing, separate operational and approval roles, grant removal, and banking visibility from distinct subjects.
5. Approve an audit retention schedule, backups and database privileges. Keep audit updates and deletes restricted to an approved retention or break-glass process. Set production ingress and telemetry redaction before using real accounts. Coordinate any transition from deployment-managed resource grants independently.

Grant rows change through the API and take effect through the live native session verification call. The resource catalog itself is trusted deployment configuration. Removing a catalog entry suppresses its matching stored grant in the live scope. Reintroducing that entry can reactivate an existing grant, so revoke its stored assignments before reintroducing a retired entry. Existing deployment grants remain independently effective and must be removed through their original provisioning channel. The administration API manages Identity-owned grants and leaves the development CLI and Entra allowlists in their existing workflows.
