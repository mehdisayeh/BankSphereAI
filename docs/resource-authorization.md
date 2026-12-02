# Banking resource authorization

Resource checks run in the resource-owning HTTP service before the handler, following the existing Gateway, authentication and named policies. BankSphere Identity validates signed access tokens and checks the live session and grants. Its six banking roles and permissions use the `banking` scope. The profile customer link does not imply record access. Entra validates one configured directory, issuer, audience and allowed client, maps the delegated scope and app roles, and uses the verified object ID as the subject. Its existing method-and-route allowlist still applies. Administrator and AI service identities acquire no banking record permissions through these grants.

## Grant rules

Each rule below is cumulative with the existing endpoint policy and domain checks. Resource denial on the new checks returns a generic 404, with the same response for any ungranted ID regardless of whether it exists. Authentication, named policies and the existing Entra allowlist retain their 401/403 behavior.

| Resource | Reads | Writes and linked creation |
| --- | --- | --- |
| Customer | Exact customer read grant for details, eligibility and each row in the directory. Fraud-risk projection also requires the existing reviewer policy. | Customer write grant for contact changes and for creating a linked account, credit application or compliance case. Independent customer registration keeps the existing operator policy. |
| Account | Exact account read grant for details, directory rows and the account-scoped transaction page. Customer-scoped directory reads also require a customer read grant. | Synthetic ingestion requires an account write grant and a customer read grant. The existing downstream account lookup requires account read access and verifies the owner. |
| Transaction | Exact transaction read grant for direct details and every transaction directory row. The customer-wide fraud history projection requires an explicit `FraudHistories` read grant keyed by anchor transaction and the existing reviewer policy. Entra additionally requires the anchor in `Transactions` under its existing allowlist. | Opening an investigation requires a transaction write grant and the downstream transaction read. That write scope includes the active-case duplicate check for the linked transaction and category. |
| Fraud investigation | Exact case read grant for each directory row, details, evidence, analysis, workflow status and reports. Transaction-scoped discovery also requires the parent transaction read grant. MCP evidence and status also require the existing MCP case grant. | Case write grant for attaching evidence, requesting review, recording a decision, running AI analysis and starting or deciding via the compatibility workflow. Existing reviewer assignment and workflow rules still apply. |
| Credit application | Exact application read grant for status and each directory row. Customer-scoped history also requires the parent customer read grant. MCP summary also requires the existing credit role and MCP grant. | Submission is linked to an authorized customer and retains the downstream customer eligibility check. |
| Compliance case | Exact case read grant plus the compliance policy. | Opening a case requires the referenced customer?s write grant and the compliance policy. |

Transaction directories apply exact transaction read IDs in SQL before search, count, sorting, paging and projection. The customer and account routes also require the corresponding parent read grant. Parent scopes filter the IDs stored on the transaction. Query-string account and customer IDs further restrict readable rows and never grant access. The legacy account-scoped response retains its existing fields. Fraud history intentionally includes permitted evidence from prior transactions across the anchor customer?s accounts. Its separate grant authorizes that specific projection. Granting access to a case, customer, account or transaction does not transitively grant access to other linked records. A successful create returns its usual response and creates no standing grant for the new ID. Account opening, credit submission and fraud intake still forward the caller?s bearer token for their dependent reads. Keep those permissions and grants in sync across services.

AI approval endpoints retain their distinct per-investigator approval grants and the scoped downstream case evidence read. Approval lists query eligible case IDs before paging. Existing human identity, requester separation, enhanced compliance, version and case checks continue to apply. MCP/A2A delegation, chat session ownership and policy document tenant/ACL enforcement retain their existing checks. Background transaction monitoring consumes authenticated infrastructure events and does not expose a caller-driven resource API.

## Provisioning and rollout

### Development personas and exact grants

Start the local stack with `scripts/Start-LocalStack.ps1 -EnableDevelopmentAccess`. This builds the Debug services, opts into the local grant file, and seeds five synthetic credit drafts and five compliance cases tied to the existing synthetic customers. Create and confirm separate development Identity accounts using the existing Identity provisioning workflow. The grant tool accepts existing accounts by email. Set `BANKSPHERE_DEVELOPMENT_SQL` from your local SQL connection using your local secret source. Use the same SQL listener as AppHost. The tool selects the fixed per-service database names and accepts only supported loopback listeners. Both host environments must be `Development` and `DevelopmentAccess__Enabled` must be `true`.

| Persona | Identity roles | Supported resource writes |
| --- | --- | --- |
| BankingReader | banking-reader | None |
| BankingOperator | banking-reader, banking-operator | Customers and Transactions |
| FraudInvestigator | banking-reader, banking-operator | Transactions and FraudCases |
| FraudReviewer | banking-reader, fraud-reviewer | FraudCases |
| CreditAnalyst | banking-reader, credit-officer | None |
| ComplianceOfficer | banking-reader, compliance-officer | Customers for linked case intake |
| TransactionSimulator | banking-reader, simulator | Accounts for synthetic ingestion |
| ReadOnlyWithoutGrants | banking-reader | None. The tool assigns zero resource grants. |

```powershell
$env:DOTNET_ENVIRONMENT = 'Development'
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:DevelopmentAccess__Enabled = 'true'
$operator = @{ Email = 'operator@example.test'; Persona = 'BankingOperator' }
$catalog = .\scripts\Grant-DevelopmentAccess.ps1 @operator -List
$customer = ($catalog | Where-Object Resource -eq 'Customers').Records[0].Id
.\scripts\Grant-DevelopmentAccess.ps1 @operator -Read @{ Customers = $customer } -DryRun
.\scripts\Grant-DevelopmentAccess.ps1 @operator -Read @{ Customers = $customer }
.\scripts\Grant-DevelopmentAccess.ps1 @operator -Write @{ Customers = $customer }
.\scripts\Grant-DevelopmentAccess.ps1 @operator -Revoke -Read @{ Customers = $customer }
.\scripts\Grant-DevelopmentAccess.ps1 @operator -Revoke -All
.\scripts\Grant-DevelopmentAccess.ps1 -Email 'empty@example.test' -Persona ReadOnlyWithoutGrants
```

The CLI queries each owning service's SQL model before granting access. `-List` prints exact IDs and available parent IDs for the selected persona. Fraud cases appear after they have been persisted, including cases produced after RabbitMQ monitoring. Rerun discovery after processing. The tool checks each case's transaction, customer and account against the owning Transactions service's synthetic catalog. This includes transactions generated later by the simulator on seeded customers and accounts. Select each required parent and child explicitly. A transaction-scoped fraud directory needs both `Read:Transactions` and `Read:FraudCases`. Similar parent requirements apply to customer-scoped credit and compliance history.

Use distinct investigator and reviewer accounts. The existing AI workflow initiation policy requires the reviewer role and an exact case write grant. Use a separate `FraudReviewer` account with the exact case read and `-ApproveCase <case-guid>` for AI approval. The existing reviewer assignment, human approval, requester separation, enhanced compliance and workflow checks still apply. `FraudHistories` is an explicit transaction-keyed read grant for reviewers.

```powershell
# Use the case Id and TransactionId returned by -List.
.\scripts\Grant-DevelopmentAccess.ps1 -Email 'reviewer@example.test' -Persona FraudReviewer `
    -Read @{ FraudCases = $caseId; Transactions = $transactionId } -ApproveCase $caseId
```

The script maintains `.local/development-access.json` atomically and leaves identity credentials in the existing secret sources. Keep the local file writable only by trusted development operators. Aspire applies the file on restart to the owning APIs and AI. Run the stack with its Development access opt-in again after changing grants. The script refuses to stack incompatible role personas. A new role assignment invalidates prior sessions so the user signs in again. Removing a resource grant leaves Identity roles in place. A case-read revocation also removes its associated managed AI approval. The file is scoped to one checkout and local data boundary. Aspire rejects overlapping manually configured grants while a subject is managed through the file. Production continues to use its separately approved resource configuration and administration.

Run `.\tests\DevelopmentAccess.Tests.ps1` for script checks and the solution's .NET tests for read and write isolation, scoped directories and monitored-case discovery. Local verification exercised all eight personas through the Gateway in Chrome with Kestrel and SQL Server, and checked the exact AI approval mapping in the Aspire manifest. The local Docker engine did not respond for a full Aspire and RabbitMQ run.

The Gateway and Customers service require `banking-reader` for `GET /customers`. The Customers service resolves the request's verified subject to exact readable customer IDs and restricts the SQL query by those IDs before applying search, filters, counts and pagination. A caller with no customer read grants receives an empty page with a zero total. Write grants do not contribute to directory visibility. Entra admits this specific GET for a verified human in the configured directory and uses the existing per-subject Customers allowlist for the query. Existing Entra mutation rules are unchanged.

The directory returns only the ID, customer number, display name, type, segment, lifecycle status and KYC status. An existing customer read grant permits exact lookup by stored email or phone because the same grant permits reading those fields in customer details. Directory responses omit contact values and use `Cache-Control: no-store`. Configure production ingress and telemetry to avoid recording directory query strings, which may contain names, phone numbers or email addresses.

Customer registration returns the new ID to the creator. To make the record discoverable, the designated grant administrator must explicitly provision that ID for each approved operator under `Read:Customers` (or the approved subject's Entra `Customers` allowlist). In local Identity mode, provision `Write:Customers` separately for approved mutations. Apply the trusted configuration through the deployment's update or restart process and verify visibility using the target principal. Failed provisioning leaves the customer inaccessible through the directory.

Apply the Customers `AddCustomerDirectoryIndexes` migration before rollout. It adds indexes for the four directory filters and extends the contact parent index to cover contact matching. The existing unique customer number index supports number lookup. Name substrings and contact checks run against the scoped query without a separate search index.

The Accounts service exposes `GET /accounts` and `GET /customers/{customerId}/accounts` to `banking-reader`. Both restrict SQL to exact account read grants before computing results and totals. The scoped route also checks the customer grant in Accounts and forwards the same bearer token to Customers' eligibility endpoint to confirm that the customer exists and is readable. The query requires a current ownership entry for the requested customer. The summary on that route includes only the ownership type for that customer. The global directory includes no ownership data. Both omit balances, limits and mandates, and use `Cache-Control: no-store`. Keep account identifiers in search terms out of production query-string telemetry.

Entra permits only the new GET methods for verified humans through the existing route allowlist. The scoped route checks the configured customer ID before forwarding and uses the caller's account allowlist for the SQL query. In deployed Entra mode, configure the trusted Customers origin for HTTPS as required by the existing forwarding handler. Provision exact account read IDs after account opening using the approved grant process. Opening an account or receiving a customer grant does not add account read access.

Apply the Accounts `AddAccountDirectoryIndexes` migration before rollout. It indexes account filters, opening date and current ownership lookup. It bounds product codes to the existing 250-character domain limit and aborts if legacy data exceeds that limit.

- For BankSphere Identity, provision explicit IDs under `BankingResources:Subjects:<sub>:Read:<resource>:<index>` and `BankingResources:Subjects:<sub>:Write:<resource>:<index>`. For example, `BankingResources__Subjects__<sub>__Read__Accounts__0=<account-guid>`. An absent grant denies resource access. Aspire forwards settings to the banking APIs and AI; grant data belongs in trusted deployment configuration.
- Entra uses its existing `Authentication:Entra:Resources:<oid>:<resource>:<index>` inside the configured directory. The allowlist continues to define permitted methods, including its existing restrictions on creation and mutation. Entra fraud history additionally needs `FraudHistories:<index>` for each approved anchor.
- BankSphere Identity has no trusted banking tenant identifier. Deploy it with one banking data boundary per deployment. Entra rejects other directories, but banking records do not have tenant-aware storage or queries. A deployment that shares storage between tenants requires an approved model and separate verification.
- Apply `AddTransactionDirectoryIndexes` for customer/date/ID, date/ID and external-reference indexes. Existing account/date/ID and scoped replay indexes remain in place.
- Simulator replay is keyed by account, customer, source and external reference. Apply the transactions migration before serving ingestion and coordinate rollout so no older writer uses the global key. Existing rows stay in place. Restoring the global uniqueness constraint requires reconciling duplicate references across account/customer scopes first.
- Register future banking operations in groups guarded by `RequireBankingResources`. Each needs a named policy and an explicit resource rule. For new discovery APIs, apply tenant and resource restrictions in the query before pagination, counts and projections. Add authorization tests for routes, body references, downstream calls and lists.

### Fraud investigation directory rollout

`GET /investigations` and `GET /transactions/{transactionId:guid}/investigations` require `banking-reader`. Both restrict SQL to exact `FraudCases` read IDs before search, counting, sorting, paging and projection. The transaction-scoped route also requires the route transaction in `Read:Transactions`. Entra allows the two GETs for verified, delegated fraud reviewers in the configured directory and checks the parent against their `Transactions` allowlist. It passes only that subject's `FraudCases` IDs to the SQL query. The global list returns an empty page when the caller has zero case read grants. A granted parent with no granted matching case also returns an empty page. The summary includes related resource IDs and current assignment identifiers. Responses use `Cache-Control: no-store`. Keep case identifiers and assignments out of production query-string telemetry.

Manual creation returns the case ID. The monitored workflow persists the same kind of case and writes a correlated `FraudInvestigationCreated` outbox event with `CaseId` and `TransactionId`. For monitored cases, use the case ID from that event in a trusted operations or provisioning process. The designated grant administrator must confirm the case and transaction, the intended principal, and approval under the deployment's data boundary. Provision the exact ID under `BankingResources:Subjects:<sub>:Read:FraudCases:<index>` or `Authentication:Entra:Resources:<oid>:FraudCases:<index>`. For the scoped route also provision the exact transaction read ID if needed. Apply the trusted configuration, then verify both routes as the approved principal and verify that a principal without the case grant cannot find it by search or count. Revoke the grant through the same configuration process when approval ends. Case creation, the event, assignment and parent grants confer no case read access by themselves. Local case writes and AI approval scope require their separate approvals.

Apply FraudInvestigation migration `20261130194821_AddInvestigationDirectoryIndexes` before rollout. It adds indexes for creation ordering, customer, transaction, status and linked transaction lookup on the existing case tables.

### Credit application directory rollout

Both compliance directories, `GET /compliance-cases` and `GET /customers/{customerId:guid}/compliance-cases`, require `compliance-officer`. The Compliance API constrains SQL to exact `ComplianceCases` read IDs before search, counting, sorting, paging and projection. Customer history also requires the route customer in `Read:Customers` and matches the stored case customer ID. An authorized subject with zero case read IDs receives an empty page with a zero total. Local write grants confer no directory visibility. Entra continues to require a verified human from the configured tenant with the mapped ComplianceOfficer role and exact configured resource IDs. The Entra route allowlist permits only GET for these directory routes. The summary omits screening results, evidence, KYC documents, review notes and decision rationale.

`GET /credit-applications` and `GET /customers/{customerId:guid}/credit-applications` require `banking-reader`. Both restrict SQL to exact `CreditApplications` read IDs before search, counting, sorting, paging and projection. The customer-scoped route also requires the route customer in `Read:Customers` and matches the customer ID stored on the application. No cross-service database access is needed. A subject with no application read grants receives an empty page with a zero total if otherwise authorized for the route. Write grants do not contribute to visibility.

Entra permits only the new GET methods for verified delegated credit analysts. The existing `CreditAnalyst` mapping provides both `banking-reader` and `credit-officer`, and the scoped route checks the customer's ID against the subject's `Customers` allowlist. Local Identity evaluates its two roles independently. The responses omit income, expenses, debts, documents, scoring inputs and decision rationale, and use `Cache-Control: no-store`. Keep application and assignment identifiers and purpose filters out of production query-string telemetry.

Submission returns the new ID. To enable discovery, the designated grant administrator provisions it under `BankingResources:Subjects:<sub>:Read:CreditApplications:<index>` or the approved subject's Entra `CreditApplications` allowlist. Approve a separate exact customer read grant for scoped history. Apply trusted configuration and verify visibility as the target principal. Submission, officer assignment and customer access do not confer application read access.

Apply `20261130200947_AddCreditApplicationDirectoryIndexes` before rollout for submission date, customer and status ordering on the existing application table.

## Decisions for approval

1. Approve the grant administrator, the evidence required to assign a new customer to an operator, read and write approval criteria, and the provisioning and revocation turnaround. Approve how configuration updates and failures are coordinated across services. Keep automatic creator/owner grants, role-wide access and new Entra write routes outside the current rollout.
2. Approve who can discover cases and linked records, which projections include related IDs or counts, and whether reviewers, branches, teams or customer ownership qualify for future grants. Approve any extension of the case decision or assignment model.
3. Approve production tenant separation and prove the deployed issuer, ingress, downstream token forwarding and data boundaries. Decide whether synthetic-only AI evidence meets rollout requirements and approve case/history projections and retention before production use.

## Operational banking case writes

The FraudInvestigation, CreditAssessment and Compliance operational commands check named role policies and exact resource IDs for each request. Local Identity uses the relevant `BankingResources:Subjects:{subject}:Write:{resource}` grant. Delegated Entra users require the corresponding `Authentication:Entra:WriteResources:{subject}:{resource}` grant on the owning service. Entra `Resources` grants govern read access for these records. Assigning an officer or reviewer provides workflow responsibility. That subject still requires the appropriate role and exact grant to act.

Account balance and history require an exact Accounts read grant with the reader policy. Versioned account commands require an exact Accounts write grant with the operator policy for activation, suspension and closure, or the compliance officer policy for freeze, unfreeze and restriction changes. The command receipt includes full account details only when the account read policy and grant also apply. Retained mutation responses remain subject to the original route’s current authorization and any read permission needed to disclose the stored response.

Service reference endpoints publish non-record selections under their named policies. They confer no access to the records selected in a form.

### Native Identity managed grants

Approved single-boundary native Identity deployments can opt in to persistent grants. Identity owns the exact subject, resource type, UUID and independent read or write assignment. Banking APIs obtain the current subject's managed scope from the existing trusted HTTPS session validation call and combine it with their configured native grants. Resource checks still run at the owning service. Managed AI approval grants use the case UUID and retain the existing human and workflow checks. Entra and development provisioning follow their existing rules. See [administration workspace and bootstrap](frontend/17-administration.md).

### Operational audit scope

Resource audit access follows the owning service's exact read grants and named policy. A write grant alone leaves audit records inaccessible. AI approval rows additionally require approval-read scope for the case and downstream evidence access. The existing enhanced-compliance restriction applies to those rows. Revoking a managed resource or approval grant removes that authorization through live session validation and invalidates the target sessions. Independent configured grants must be removed through their original provisioning channel.

Identity administrative mutation records and banking operational records are written with the corresponding mutation. AI approval decisions follow AI state retention. Knowledge Base audit follows the catalog tenant, current document ACL and the ACLs at the recorded transition. Document deletion removes content and vector generations while retaining minimal ACL and audit metadata. Approve explicit audit retention, backup and database write privileges before production use.
