# BankSphereAI Postman collection

Import [the v2.1 collection](BankSphereAI.postman_collection.json) and
[BankSphereAI.Local](BankSphereAI.Local.postman_environment.json) into the Postman
desktop app. Select **BankSphereAI.Local** as the active environment. Use local
values for credentials and tokens. Keep populated environment exports private.

## Aspire endpoints

Start Aspire from the repository root with `.\scripts\Start-LocalStack.ps1`.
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
separate pair for its 403 assertion.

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

| Role | HTTP coverage |
| --- | --- |
| `banking-reader` | Customer, account, transaction, fraud and credit reads |
| `banking-operator` | Customer writes, account opening, manual fraud operations and credit submission |
| `simulator` | Synthetic transaction ingestion |
| `fraud-reviewer` | Decision by the assigned reviewer |
| `compliance-officer` | Compliance opening and lookup |
| `credit-officer` | Role and permission assertion in the auth workflow. No HTTP route requires it |

For account opening, credit submission, ingestion and manual investigation
opening, the token also needs `banking-reader` because these operations forward
it to another API. The registered `permission:*` policies have no direct HTTP
route bindings.

## Run requests and workflows

- Start with **Runtime smoke** for project health, Identity and AI diagnostics,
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
  pagination examples, run **Transactions / Account history and pagination**.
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

Coverage counts a method and route template once per project. Swagger static
assets and UI redirect aliases are outside the API inventory.

| Project | Business or Identity routes | OIDC metadata | Health | Development Swagger entry points |
| --- | ---: | ---: | ---: | ---: |
| Identity | 13 | 2 | 2 | 2 |
| Customers | 4 | 0 | 2 | 2 |
| Accounts | 2 | 0 | 2 | 2 |
| Transactions | 3 | 0 | 2 | 2 |
| Fraud Investigation | 5 | 0 | 2 | 2 |
| Compliance | 2 | 0 | 2 | 2 |
| Credit Assessment | 2 | 0 | 2 | 2 |
| AI | 1 | 0 | 2 | 2 |
| Transaction Monitoring | 0 | 0 | 2 | 0 |
| Gateway | 0 | 0 | 2 | 0 |
| MCP Server | 0 | 0 | 2 | 0 |
| A2A Host | 0 | 0 | 2 | 0 |
| **Total** | **32** | **2** | **24** | **16** |

Gateway, MCP, A2A and Monitoring expose health only. There is no transfer
execution API, general entity search, or delete operation. Transaction history
supports status, time range, page and order parameters. A `BankTransfer`
simulator record represents synthetic activity without transferring funds.
Fraud escalation, resolution and closure are internal domain operations.
The HTTP lifecycle covers evidence, human review and the assigned reviewer's
decision.

## Verification results

The collection contains **244 requests covering 74 distinct endpoints**.
The JSON passed the Postman v2.1 schema check. The route inventory matched the
source and all 32 business and Identity routes in the live OpenAPI documents.
All 405 scripts parsed, and 77 JSON payloads were checked against the live
OpenAPI request schemas for undeclared properties.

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
