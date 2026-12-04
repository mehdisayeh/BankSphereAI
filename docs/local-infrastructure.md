# Local infrastructure

## Visual Studio and SDK prerequisites

BankSphereAI targets `net9.0`. `global.json` selects .NET SDK `9.0.302`
or a later patch in the same feature band, and Aspire AppHost SDK `13.6.5`.
Use Visual Studio 2022 17.14 or a newer compatible release with the ASP.NET
and web development workload. Open `BankSphereAI.slnx` from the repository root.
[SDK and Visual Studio compatibility](https://learn.microsoft.com/en-us/dotnet/core/porting/versioning-sdk-msbuild-vs)

If the IDE reports `MSB4236` for `Microsoft.NET.Sdk` or `Microsoft.NET.Sdk.Web`
while `dotnet --info` reports a valid SDK, check the IDE's MSBuild version with
Help > About or `MSBuild.exe -version` from its developer shell. Check for a
local SDK resolver override and confirm that the solution is opened from the
checkout containing `global.json`.

## Start the stack

Run `.\scripts\Start-LocalStack.ps1` from the repo root. The command expects
PowerShell, a running Docker engine using Linux containers, the .NET 9 SDK from
`global.json`, and a trusted ASP.NET Core development certificate for Identity
(`dotnet dev-certs https --trust`). Docker needs space to download and unpack SQL
Server 2022, RabbitMQ 4.2, Redis 8.2, and Qdrant for compliance policy retrieval. The dashboard listens on port 15888,
Identity on 7100, and Aspire assigns the remaining application ports.

The start script writes the SQL and RabbitMQ passwords under
`Parameters:sql-password` and `Parameters:rabbitmq-password` in AppHost user
secrets if values are absent. Those secrets are local development credentials.
Keep the same values across restarts with existing volumes. SQL Server and RabbitMQ
use persistent Docker volumes. Redis is disposable. Production credentials and
database grants belong to the deployment configuration.

Each SQL-backed API and the monitoring worker has a separate database and EF
migration history. AppHost injects each database as `ConnectionStrings:Banking`
and waits for its SQL resource before starting the project. RabbitMQ and Redis
references supply `ConnectionStrings:rabbitmq` and `ConnectionStrings:redis`
to the projects that use them. The banking APIs wait for Identity readiness,
Accounts waits for Customers, and Transactions waits for Accounts. Monitoring
and Fraud Investigation can start consuming independently of the producer.

Each project finishes startup migrations and any enabled seed before opening
its HTTP listener. The AppHost enables migrations and enables the synthetic seed
for Customers, Accounts, and Transactions in Development. Startup logs include
the database name, SQL data source, migration phase, and seed completion. The seed
uses fixed IDs, dates, and random seeds, with reserved `example.test` contacts.
Restarting with the same databases preserves the existing seed. Suspicious examples
cover high-value transfers, a simulated rapid-transfer label, and a simulated
unusual-cash label. Monitoring currently evaluates the event amount and simulator
scenario.

To opt into development personas and synthetic credit and compliance fixtures, start
the stack with the React workspace and the same-origin browser client. From the
repository root, build the existing frontend and start AppHost in a dedicated shell.

```powershell
npm --prefix frontend ci
npm --prefix frontend run build
dotnet dev-certs https --check --trust
$env:Gateway__EnableBrowserAuthHarness = 'true'
$env:Gateway__WorkspaceDirectory = (Resolve-Path frontend/dist).Path
.\scripts\Start-LocalStack.ps1 -EnableDevelopmentAccess
```

The default workspace URL is `https://localhost:7143/app`. AppHost registers the
public client `banksphere-workspace` with the exact callback
`https://localhost:7143/app/auth/callback` and uses `https://localhost:7143/` as
the issuer. Keep any explicitly configured authority identical to that issuer.
Verify startup in a second shell with
`.\scripts\Verify-LocalStack.ps1 -ExpectedIssuer https://localhost:7143/ -WaitSeconds 180`.

Use an existing enabled, confirmed synthetic Identity account, or register one
through **Register** at `/app?view=register`. For registration and email confirmation,
configure `Identity__Notifications__Host`, `Identity__Notifications__Port`,
`Identity__Notifications__From`, and `Identity__Notifications__AccountActionUri`
in the AppHost shell before launch. Set the action URI to
`https://localhost:7143/app?view=confirm-email`. Use a development mailbox you
control and an SMTP service with trusted TLS. Supply
`Identity__Notifications__Username` and `Identity__Notifications__Password` from
your secret source if the service requires credentials. Open **Confirm email**
in the workspace and enter the email and the decoded `token` query value from
the delivered message.
Repeat with a separate account for each persona.

In the second shell, use the loopback SQL endpoint from Aspire Resources and the
same SQL credentials AppHost uses. Paste the SQL resource's local connection
string at the masked prompt. The grant tool selects each service's catalog.

```powershell
$env:DOTNET_ENVIRONMENT = 'Development'
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:Authentication__Mode = 'BankSphere'
$env:DevelopmentAccess__Enabled = 'true'
$sql = Read-Host 'Local Aspire SQL connection string' -AsSecureString
$email = Read-Host 'Confirmed synthetic Identity email'
$reader = @{ Email = $email; Persona = 'BankingReader' }
try {
    $env:BANKSPHERE_DEVELOPMENT_SQL = [pscredential]::new('local-sql', $sql).GetNetworkCredential().Password
    $catalog = .\scripts\Grant-DevelopmentAccess.ps1 @reader -List
    $customer = ($catalog | Where-Object Resource -eq 'Customers').Records[0].Id
    .\scripts\Grant-DevelopmentAccess.ps1 @reader -Read @{ Customers = $customer } -DryRun
    .\scripts\Grant-DevelopmentAccess.ps1 @reader -Read @{ Customers = $customer }
} finally {
    Remove-Item Env:BANKSPHERE_DEVELOPMENT_SQL -ErrorAction SilentlyContinue
}
```

Restart AppHost with the same workspace configuration and `-EnableDevelopmentAccess`
to load the exact grants from `.local/development-access.json`, then sign in again
at `/app`. Choose explicit parent and child IDs from `-List` for scoped directories.
Use the persona table and the separate fraud approval procedure for other roles.
[Development resource provisioning](resource-authorization.md#development-personas-and-exact-grants)

### Operations Overview demo data

Before the first startup for a demo database, set
`$env:Database__DemoActivityDate = '2026-12-04'` using a UTC date appropriate to
the demo. The development stack adds 240 synthetic transactions and 24 customer
onboardings across the 28 days before that date. It also seeds the credit and
compliance fixtures with several lifecycle states and risk classifications.
Use the same date for each restart of that database. The fixture IDs are stable,
so changing the date leaves existing fixture dates intact. The original seed
and its historical reporting periods are preserved.

After startup, use the same local setup and SQL connection as above to discover
the synthetic records and grant read access to an existing development banking
operator. Keep any write grants defined separately.

```powershell
$operator = @{ Email = $email; Persona = 'BankingOperator' }
$catalog = .\scripts\Grant-DevelopmentAccess.ps1 @operator -List
$reads = @{}
foreach ($resource in 'Customers', 'Accounts', 'Transactions', 'CreditApplications') {
    $reads[$resource] = @(($catalog | Where-Object Resource -eq $resource).Records.Id)
}
.\scripts\Grant-DevelopmentAccess.ps1 @operator -Read $reads -DryRun
.\scripts\Grant-DevelopmentAccess.ps1 @operator -Read $reads
```

Restart AppHost to load the exact grants. Compliance review cards require the
compliance officer permission and exact compliance case grants. Fraud and
approvals use their separate investigator and reviewer provisioning.

## Verify

- On Docker Desktop, check `docker desktop status` and `docker info` first. The Docker CLI can be installed while the Linux engine is unavailable. Check free space on the Windows drive that hosts the Docker disk image and SQL fixtures. Preserve persistent volumes and use the existing startup script after the engine is reachable.
- For a Qdrant entrypoint error on a Linux AMD64 engine, check the cached image
  without mounting its data volume. A normal pull can reuse the existing
  unpacked layers.

  ```powershell
  docker image inspect qdrant/qdrant:v1.19.2 --format '{{.Os}}/{{.Architecture}} {{json .Config.Cmd}}'
  docker run --rm --entrypoint /bin/sh qdrant/qdrant:v1.19.2 -c 'wc -c /qdrant/entrypoint.sh /qdrant/qdrant; /qdrant/qdrant --version'
  ```

  If the original image is damaged, recover Docker storage and re-pull the
  pinned image. For the verified empty local Qdrant volume, this workstation
  used the official `v1.19.1` image. Set `$env:Qdrant__ImageTag = 'v1.19.1'`
  in the AppHost shell to reproduce that Development-only override. Check
  storage compatibility before using an older tag with a populated volume.
  Restart AppHost after recovering failed dependencies so Aspire reevaluates
  readiness and starts the waiting services.
- For React verification, build `frontend/dist` and set `Gateway__WorkspaceDirectory` to its absolute path before starting AppHost. Check `/app` and its emitted assets at the Gateway HTTPS endpoint. Follow the [workspace deployment instructions](../frontend/README.md#run-with-the-local-aspire-stack).

- `/health/live` checks the process. `/health/ready` checks the configured SQL,
  RabbitMQ, and Redis dependencies where applicable. An infrastructure failure
  returns HTTP 503 and the health check logger records the failing check by name.
  For successful probe timings, set
  `Logging__LogLevel__Microsoft.Extensions.Diagnostics.HealthChecks=Debug`
  in the project environment.
- Check **Resources** in the Aspire dashboard for the SQL databases, RabbitMQ,
  Redis, policy-vectors, APIs, and TransactionMonitoring worker. `.\scripts\Verify-LocalStack.ps1`
  checks host readiness and existing Identity and authorization behavior on Windows.
- In your SQL client, check the Aspire databases for 100 customers in
  `BankSphere_Customers.customers.Customers`, 150 accounts in
  `BankSphere_Accounts.accounts.Accounts`, and 2,000 transactions in
  `BankSphere_Transactions.transactions.Transactions` on a fresh development
  stack. Fraud cases are stored in `fraudinvestigation.Cases` in
  `BankSphere_FraudInvestigation`, with indicators on the case and a
  `FraudInvestigationCreated.v1` outbox record. Five automated cases are expected
  after the initial queues drain on a new stack.
- In **Traces**, open a synthetic transaction trace for a flagged event. The
  publisher and consumer spans share a W3C trace ID, and each next envelope keeps the
  correlation ID and points to the previous message ID as its causation ID.
- RabbitMQ's management UI shows the three event queues and their `.dead` queues.
  The final event remains available for a downstream consumer. Malformed messages
  are rejected directly. Handler failures are retried with a delay and RabbitMQ
  moves messages to dead-letter queues when the quorum delivery limit is exceeded.

`dotnet test BankSphereAI.slnx` runs the unit and SQL integration tests. The
integration tests use local SQL Express by default, or a server supplied via
`BANKSPHERE_TEST_SQL_CONNECTION`. The login needs permission to create and
drop isolated test databases. The SQL messaging test exercises seeding, the two
consumers, concurrent redelivery, and trace/correlation propagation with an
in-memory cache. Use the live Aspire stack to exercise RabbitMQ and Redis.

The SQL outbox marks messages published after RabbitMQ confirms receipt. A crash
between broker confirmation and SQL commit can cause redelivery. The monitor and
fraud inboxes commit the message ID and side effects in the same SQL transaction,
and RabbitMQ acknowledges only after that transaction commits. Redis caches only
the built-in monitoring thresholds for ten minutes.
