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
the stack with `.\scripts\Start-LocalStack.ps1 -EnableDevelopmentAccess`. Use the
SQL endpoint shown in Aspire Resources to configure the local grant script.
Restart the opted-in stack after applying or revoking grants. Add
`Gateway__EnableBrowserAuthHarness=true` before launch to run browser verification
against the provisioned users. [Development resource provisioning](resource-authorization.md#development-personas-and-exact-grants)

## Verify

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
