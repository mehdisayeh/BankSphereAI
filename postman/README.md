# BankSphereAI Postman collection

Import [the v2.1 collection](BankSphereAI.postman_collection.json) and
[BankSphereAI.Local](BankSphereAI.Local.postman_environment.json) into the Postman
desktop app. Select **BankSphereAI.Local** as the active environment. Use local
values for credentials and tokens. Keep populated environment exports private.

## Aspire endpoints

Start Aspire from the repository root with `.\scripts\Start-LocalStack.ps1`.
For banking, Identity and AI workflows, set `gatewayBaseUrl` to the HTTPS
Gateway URL from the Aspire dashboard. The environment defaults to
`apiRoutingMode=gateway`, which sends client-facing requests through the
Gateway. Keep `identityIssuer` aligned with Identity's advertised issuer
(the default local issuer is `https://localhost:7100`).
For the opt-in browser topology, use `https://localhost:7143` for both
`gatewayBaseUrl` and `gatewayIdentityIssuer`. Use the registered
`banksphere-browser-harness` client and its exact
`https://localhost:7143/app/auth/callback` for the manual PKCE workflow.
Keep automatic authorization redirects disabled so Postman can compare state
and redeem the code itself. Run this workflow with disposable local credentials.
Use `apiRoutingMode=direct` and set the individual service URLs to debug a
service directly. In direct mode, `identityIssuer` remains the expected advertised
issuer. If the running Identity advertises the Gateway in browser mode, set
`identityIssuer` to that Gateway issuer while retaining the direct
`identityBaseUrl` and a registered callback for the chosen client.
Infrastructure health and per-service Swagger checks use
the individual project URLs in either mode.

Use the URL shown for each project under **Resources** in the Aspire dashboard.
Identity uses `https://localhost:7100` by default. The other ports can change on
each restart. Set these variables to the current project origins without trailing slashes.

| Aspire project | Environment variable |
| --- | --- |
| banksphere-identity-api | identityBaseUrl |
| banksphere-customers-api | customersBaseUrl |
| banksphere-accounts-api | accountsBaseUrl |
| banksphere-transactions-api | transactionsBaseUrl |
| banksphere-fraudinvestigation-api | fraudBaseUrl |
| banksphere-compliance-api | complianceBaseUrl |
| banksphere-creditassessment-api | creditBaseUrl |
| banksphere-ai-api | aiBaseUrl |
| banksphere-transactionmonitoring | monitoringBaseUrl |
| banksphere-gateway | gatewayBaseUrl |
| banksphere-mcpserver | mcpBaseUrl |
| banksphere-a2ahost | a2aBaseUrl |

For automation, run this PowerShell after Aspire initializes. It uses the
verification report to populate a temporary environment and exports the public
HTTPS certificate for Newman. The importable environment stays unchanged.

~~~powershell
$ErrorActionPreference = 'Stop'
.\scripts\Verify-LocalStack.ps1
$resources = (Get-Content .local/stack-health.json -Raw | ConvertFrom-Json).Services
$environment = Get-Content postman/BankSphereAI.Local.postman_environment.json -Raw | ConvertFrom-Json
$services = @{
    identity = 'identity-api'
    customers = 'customers-api'
    accounts = 'accounts-api'
    transactions = 'transactions-api'
    fraud = 'fraudinvestigation-api'
    compliance = 'compliance-api'
    credit = 'creditassessment-api'
    ai = 'ai-api'
    monitoring = 'transactionmonitoring'
    gateway = 'gateway'
    mcp = 'mcpserver'
    a2a = 'a2ahost'
}
$privateDir = Join-Path ([IO.Path]::GetTempPath()) ('banksphere-postman-' + [guid]::NewGuid())
New-Item -ItemType Directory -Path $privateDir | Out-Null
$localEnv = Join-Path $privateDir 'BankSphereAI.runtime.json'
$caCert = Join-Path $privateDir 'aspnet-dev.pem'
$collection = 'postman/BankSphereAI.postman_collection.json'
function Save-BankSphereEnvironment {
    [IO.File]::WriteAllText($localEnv, ($environment | ConvertTo-Json -Depth 8))
}
function Set-BankSphereVariable([string]$key, [string]$value) {
    $entry = $environment.values | Where-Object key -eq $key
    if (!$entry) { throw "Missing environment variable $key" }
    $entry.value = $value
}
foreach ($key in $services.Keys) {
    $resource = $resources | Where-Object Service -eq ('banksphere-' + $services[$key])
    if (!$resource.Url) { throw "Missing Aspire endpoint for $key" }
    Set-BankSphereVariable ($key + 'BaseUrl') ($resource.Url.TrimEnd('/'))
}
Save-BankSphereEnvironment
dotnet dev-certs https --export-path $caCert --format PEM
if ($LASTEXITCODE) { throw 'Could not export the local HTTPS public certificate.' }
~~~

## Authentication and fixtures

The default stack has no seeded users or registered OAuth clients. Use a
confirmed, enabled, disposable Identity user and a configured public first-party
client. Register the client with `Identity__Clients__0__ClientId` and
`Identity__Clients__0__RedirectUris__0` in Identity's startup configuration.
Use the exact registered HTTPS callback with no query or fragment. The
collection reads the redirect header without visiting the callback.
See [Identity deployment and role provisioning](../docs/identity.md).

Set `clientId`, `redirectUri`, `loginEmail`, `loginPassword` and, if required,
`authenticatorCode`. Keep the Postman cookie jar on and trust the development
HTTPS certificate. The authentication workflow gets the antiforgery token and
secure cookie, signs in, generates PKCE S256 and state, validates the redirect
and exchanges the code. It stores `accessToken` and `refreshToken` automatically.
**Rotate refresh token** replaces both. The reduced-scope branch stores a
separate pair for its 403 assertion, with the direct-service error code
checked in direct mode.

The Newman sandbox may lack Web Crypto. Set a fresh host-generated
`pkceEntropy` before each authenticated Newman run. To enter credentials
privately, edit the temporary environment file outside the repository or
populate `$environment` from a local secret source before calling
`Save-BankSphereEnvironment`. When editing the file directly, apply the entropy
setting first so saving from PowerShell does not overwrite your edits.

~~~powershell
Set-BankSphereVariable pkceEntropy (node -p "require('node:crypto').randomBytes(32).toString('hex')")
Save-BankSphereEnvironment
~~~

Roles are independent. Each named banking policy requires the matching role
and permission plus the `banking` scope. The normal scope is
`openid profile email banking offline_access`.

For development persona checks, set `loginEmail` and `loginPassword` for the
explicitly provisioned account and copy its selected synthetic IDs into the existing
customer, account, transaction, investigation, credit or compliance variables.
Use **Authentication to customer, account and transaction** only for its sign-in
and profile requests when testing a single persona, then run individual directory
requests with the resulting bearer. Keep `allowBankingWrites=false` for read checks.
The **Authentication and role-based authorization** regression expects all six roles
on its separate test fixture. For an empty-directory check, repeat sign-in using
the `ReadOnlyWithoutGrants` account. Run **Development persona scope** with
`developmentExpectedCustomerIds=[]`, or supply the JSON array of expected exact customer IDs for an authorized reader.
[Development resources and persona provisioning](../docs/resource-authorization.md#development-personas-and-exact-grants)

| Role | HTTP coverage |
| --- | --- |
| `banking-reader` | Customer, account, transaction, fraud and credit reads |
| `banking-operator` | Customer writes, account opening, manual fraud operations and credit submission |
| `simulator` | Synthetic transaction ingestion |
| `fraud-reviewer` | Decision by the assigned reviewer |
| `compliance-officer` | Compliance opening, lookup and directory |
| `credit-officer` | Role and permission assertion in the auth workflow. No HTTP route requires it |

For account opening, credit submission, ingestion and manual investigation
opening, the token also needs `banking-reader` because these operations forward
it to another API. The registered `permission:*` policies have no direct HTTP
route bindings.

## Run requests and workflows

- Run **Gateway smoke** using only `gatewayBaseUrl`. **Gateway configured
  checks** contains separate assertions for an insufficient-scope token and an
  exhausted Gateway authentication quota. **AI APIs** includes regular and
  streaming chat, sessions, approvals, investigation status and policy search.
- Use **Runtime smoke** for project health, Identity and AI diagnostics,
  malformed Identity requests and anonymous 401 checks. **Development API
  descriptions** checks OpenAPI and Swagger UI.
- Before sending an individual protected request, run **Identity / Cookie and
  bearer session**, or send its login and code-exchange requests in order.
  Protected requests inherit Bearer auth. Public, cookie and negative requests
  override it. Read-only seed examples have deterministic UUIDs.
- Select a folder under **Workflows** for a single Collection Runner iteration.
  **Core banking regression** runs the main synchronous operations with one
  primary login. Other folders cover onboarding, authorization, idempotency,
  monitoring, fraud and compliance and credit. Requests automatically capture
  IDs and concurrency versions for subsequent requests. For transaction
  pagination examples, run **Transactions / Account history and pagination**. Run **Transactions / Transaction directory** for global UUID search and customer-scoped filtering. Provision exact read grants for the seeded transaction IDs and the customer or account named in a scoped route.
- In **API reference and individual requests / Customers / Customer profiles**,
  run **Browse readable customers** or **Search and filter readable customers**
  with a reader token. An empty page is valid without customer read grants.
  Provision a synthetic customer's ID to verify populated results. Registration
  by itself does not add the new customer to the directory.
- In **API reference and individual requests / Accounts**, run **Browse readable
  accounts** with the same reader token. For **Browse readable accounts for the
  seeded customer**, provision the customer read grant in both services and
  provision exact account read grants for the linked accounts you expect to see.
- Run **Fraud Investigation / Investigation directory** individually after an approved grant administrator provisions the exact case read IDs for the reader, including the monitored case ID, and the transaction read ID for the scoped route. Set `fraudInvestigationId`, `monitoredFraudId` and `monitoredTransactionId` in the active environment.
- Run **Compliance / Compliance case directory** with a compliance-officer token after provisioning a read grant for `complianceCaseId` and a customer read grant for the scoped request. Use a case and customer captured by the compliance intake example.
- Run **Credit Assessment / Credit application directory** with a reader token after provisioning the exact application read grant and the customer read grant for the scoped request. Use the captured `creditApplicationId` and `customerId` from the EUR submission example.
- Set `allowBankingWrites=true` on a disposable local stack to create synthetic
  records. References and contact emails are unique per run. Standalone update
  requests use the captured ID and version. The collection has no delete
  requests. Leave the write flag disabled for read-only checks.
- Run **Registration and recovery (opt-in)** and session actions individually
  with an enabled `allowIdentityChanges` flag set to `true`. Registration needs
  the antiforgery request first. Confirmation and reset need Identity SMTP,
  a mailbox you control, and the delivered `confirmationToken` or `resetToken`.
  Identity never returns them in HTTP responses. Reauthenticate after changing
  the password or revoking the active session, and reset the opt-in flag.
- Identity defaults to 30 credential and token requests per minute per IP.
  Run workflow folders separately. Treat authenticated Newman exports and
  reports as sensitive.

Install [Newman](https://learning.postman.com/docs/collections/using-newman-cli/installing-running-newman/).
These examples retain TLS verification. For the second command, use a
credentialed environment with all six role grants and `allowBankingWrites=true`.

~~~powershell
newman run $collection -e $localEnv --ssl-extra-ca-certs $caCert --folder 'Runtime smoke' --folder 'Development API descriptions' --timeout-request 15000
newman run $collection -e $localEnv --ssl-extra-ca-certs $caCert --folder 'Core banking regression' --timeout-request 15000 --bail failure
~~~

## Suspicious transaction and eventual consistency

**Submit a high-value synthetic event** uses the seeded customer and account
and captures `monitoredTransactionId` on HTTP 201. Monitoring and fraud case
creation run asynchronously. `GET /investigations/{id}` requires a case UUID
generated by Fraud Investigation. The API has no route to search or list cases
by transaction ID, so Postman alone cannot discover the UUID for a new case.

For a known case, set `monitoredTransactionId` and `monitoredFraudId`,
enable `enableKnownCasePoll=true`, and run **Poll a known monitored case**
with a reader token. It retries HTTP 404 until the case appears or the
deadline expires, then checks the case category, reported actor and
transaction UUID. Other HTTP failures stop the poll. The defaults are 45
seconds and a one-second interval. Set a finite runner request timeout too.

On a local stack, the following read-only SQL bridge runs both phases in
Newman without copying a transaction UUID, case UUID or JWT. Start with the
credentialed temporary environment above and `allowBankingWrites=true`. Set
`$sqlContainer` to the current Aspire SQL container shown by `docker ps`.
The helper uses the container's existing local credential and never dequeues
RabbitMQ messages.

~~~powershell
$submitted = Join-Path $privateDir 'submission.environment.json'
newman run $collection -e $localEnv --ssl-extra-ca-certs $caCert --folder 'Submit a high-value synthetic event' --timeout-request 15000 --bail failure --export-environment $submitted
if ($LASTEXITCODE) { throw 'Synthetic submission failed.' }
$environment = Get-Content $submitted -Raw | ConvertFrom-Json
$transactionId = [guid](($environment.values | Where-Object key -eq 'monitoredTransactionId').value)
if ($transactionId -eq [guid]::Empty) { throw 'Submission did not capture a transaction UUID.' }
$deadline = [DateTimeOffset]::UtcNow.AddSeconds(45)
$guidPattern = '^[0-9a-fA-F]{8}(-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}$'
do {
    $query = @"
SET NOCOUNT ON;
SELECT TOP (1) Id
FROM BankSphere_FraudInvestigation.fraudinvestigation.Cases
WHERE TransactionId = '$transactionId' AND Category = 'TRANSACTION-MONITORING';
GO
"@
    $result = $query | docker exec -i $sqlContainer bash -c 'SQLCMDPASSWORD=$MSSQL_SA_PASSWORD /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b -l 3 -t 3 -h -1 -W'
    if ($LASTEXITCODE) { throw 'Read-only fraud case lookup failed.' }
    $caseId = $result | ForEach-Object { $_.Trim() } | Where-Object { $_ -match $guidPattern } | Select-Object -First 1
    if (!$caseId) { Start-Sleep -Seconds 1 }
} until ($caseId -or [DateTimeOffset]::UtcNow -ge $deadline)
if (!$caseId) { throw 'No monitored case appeared before the SQL lookup deadline.' }
Set-BankSphereVariable monitoredFraudId ([guid]$caseId).ToString('D')
Set-BankSphereVariable enableKnownCasePoll 'true'
Save-BankSphereEnvironment
newman run $collection -e $localEnv --ssl-extra-ca-certs $caCert --folder 'Poll a known monitored case' --timeout-request 15000 --bail failure
~~~

Remove temporary environment exports when finished. They can contain
credentials or tokens. Use the SQL bridge only for the local development stack.

## Coverage and boundaries

The [Gateway route and policy inventory](../docs/api-gateway.md) identifies
the client-facing paths and their service owners. The collection preserves
the existing Identity and banking workflows and adds Gateway and AI
requests. The monitoring worker, MCP and A2A checks are direct development
health probes. The Gateway has no transfer execution API, general entity
search or delete operation. Synthetic transaction ingestion does not move
funds.

## Direct-mode baseline results

The following runs predate the Gateway changes and describe the original
direct-service collection.

| Run | Requests | Assertions | Result |
| --- | ---: | ---: | --- |
| Running Aspire stack, Runtime smoke and Development API descriptions | 74 | 227 | Passed |
| Isolated SQL fixture with real Identity and banking handlers, Core banking regression | 33 | 187 | Passed |
| Isolated SQL fixture, additional folders listed below | 79 | 401 | Passed |

The additional isolated run covered **Authentication and role-based
authorization**, **Authentication to customer, account and transaction**,
**Duplicate requests and idempotency**, **Fraud investigation lifecycle**,
**Compliance and credit application**, **Banking validation and business
rules**, **Account history and pagination**, and **Assigned-reviewer
authorization**. The fixture used a temporary OAuth client, user and SQL
database. The live Aspire Identity database had no confirmed user or
registered client, so its coverage used public and negative scenarios.

The remaining 58 requests include standalone copies of workflow operations,
the positive email and account-management paths, and the asynchronous workflow.
The poll was separately tested in Newman with a loopback responder for
404-to-200, timeout and disabled execution. The SQL bridge's lookup was checked
against an existing seeded case. The complete Newman-to-RabbitMQ workflow and
SMTP delivery were outside the runtime runs above.

## Operational banking workflows

Use the **Operational banking workflows (Gateway)** folder with disposable records. Set `allowBankingWrites` to `true` for the disposable environment. Select individual requests and use the token for the role performing each action. Provision the exact read or write grant for each subject. Populate the case or application ID in the environment. The first detail request and each successful mutation updates the corresponding version variable. If the writer has only a write grant, start with the version saved from the creation or previous authorized read. On a conflict, refresh and check the current state before retrying.

- **Fraud**. Set `fraudInvestigationId`. Assign, add a note and escalate as the operator. Use the existing evidence and review requests before recording the authoritative decision with the named fraud reviewer. Switch back to the operator to resolve, close and reopen. Read the timeline with an authorized reader. The older evidence and review example assertions inspect full case projections, so use a token that also satisfies the case read policy and grant when running those assertions.
- **Credit**. Set `creditApplicationId` and `creditEvidenceReference` to an attached synthetic document. If testing extra documents, have the officer request them and the operator attach the reference and resubmit. Set `creditAssessorSubject` and `creditReviewerSubject` to the subjects of two distinct credit officers. Begin assessment, calculate, recommend and request review as the assigned assessor. Switch to the designated reviewer to decide. Enable the existing calculation policy locally with `Credit__FinancialCalculation__Version=synthetic-v1` and `Credit__FinancialCalculation__IncludeHousing=true` on the CreditAssessment service.
- **Compliance**. Set `complianceCaseId`. Begin review, request evidence and attach a protected reference. Run **Begin or resume review** again after attachment. Record the synthetic screening, KYC, enhanced diligence and risk, then decide and close as an authorized officer.

## Core banking operations and reference data

Use the Gateway folder **Core banking operations and reference data**. Supply an access token with the route policy. Reference reads use the owning service policy and show catalog provenance. Account reads need the exact account read grant. Set `accountId` and use **Read account version** before a new command. For suspension, select an Active synthetic account and an operator token with the exact write grant. Enable writes with `allowBankingWrites=true`. The example captures the original version and key for **Reconcile suspension**. Keep the same account, key and payload if the initial response is lost. For a new intent, explicitly clear `accountMutationKey` and `accountMutationVersion`, and read the current version.

Run the other lifecycle commands individually with their appropriate role and prerequisites. Freeze/unfreeze and restriction changes require a compliance officer with the exact account write grant. Set `accountRestrictionId` for removal. Activation needs current verified eligibility evidence and closure needs a fresh authoritative zero ledger snapshot. The application does not populate authoritative ledger snapshots in development.

The customer creation example uses the operator role in local Identity. **Submit synthetic customer** uses the attempt key in the synthetic email address so the original body can be reconstructed for **Reconcile synthetic customer**. Clear `customerCreationKey` before an explicitly new attempt. The reconcile request never creates a customer.

## Operations Dashboard and Monitoring

Use the collection's Operations Dashboard and Monitoring folder with the Gateway and an access token for the selected section. Set `monitoringAlertId` from the alert directory and use a granted `transactionId` for detection history. A monitoring-only outage can be verified by comparing a 503 from its section with a successful transaction dashboard request.

### Saved conversations and execution progress

The **AI APIs** folder contains Gateway requests for owner-scoped conversation lists, rename and delete. Use the same token that created the session. Create, read, chat and rename capture the latest saved revision. Use a disposable session for deletion.

Use **List investigation executions** to populate `aiExecutionId`. Start an investigation in a separate tab to observe live execution. Send **Stream workflow progress** with the investigator token and `aiLastEventId=0` for replay from the beginning. On reconnect set `aiLastEventId` to the last processed SSE ID. View **Read investigation execution** to recover the saved state. Approve with the separate authorized reviewer identity through the existing approval API to observe completion.
