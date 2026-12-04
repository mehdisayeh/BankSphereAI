# BankSphere AI

The solution projects inherit .NET 9,
C# 13, nullable reference types, analyzers, and warnings as errors.
SDK 9.0.302 (or a later 9.0.3xx patch) is selected by global.json.
Use an IDE supporting the .NET 9 SDK and .slnx format, or the CLI.

## Verify

```powershell
dotnet --list-sdks
dotnet sln BankSphereAI.slnx list
dotnet restore BankSphereAI.slnx
dotnet build BankSphereAI.slnx
dotnet test BankSphereAI.slnx
dotnet tool restore
```

NuGet versions are centralized in Directory.Packages.props. The existing EF tool
manifest is aligned with EF Core 9.0.23. Prior EF 9 migration history is preserved.
The SQL integration tests use SQL Express by default, or BANKSPHERE_TEST_SQL_CONNECTION.
They create and delete uniquely named BankSphereAI_Tests_* or BankSphereAI_IdentityTests_* databases.
See [verification](docs/verification.md) for current build, migration, and test results.
See the [F06 readiness report](docs/frontend/18-f06-readiness.md) for the application verification and deployment acceptance status.

## Identity and banking authentication

The [Identity guide](docs/identity.md) documents the four-layer service, registered OIDC
clients, role provisioning, certificate/SMTP configuration, endpoints, and token lifecycle.
Aspire applies the Identity migrations to the dedicated BankSphere_Identity database.

All six banking APIs independently validate Identity access tokens through BankSphere.Security.
The existing six roles/policy names are preserved. Existing policies now also require the
matching permission and banking scope. Public registration receives no roles; privileged
roles are assigned only through the explicit deployment command documented in the guide.

Production requires external RSA signing/encryption certificates, protected persistent
Data Protection keys, an HTTPS issuer/binding, registered HTTPS callbacks, and SMTP settings.
No private keys or passwords are committed. Development alone can use OpenIddict-generated
certificates.

## Start the AI API

```powershell
dotnet run --project src/AI/BankSphere.AI.Api --no-launch-profile -- --urls http://localhost:5080
curl.exe http://localhost:5080/
curl.exe http://localhost:5080/health/live
curl.exe http://localhost:5080/health/ready
```

The root returns {"service":"BankSphere AI","status":"ready"}; both health endpoints
return HTTP 200 Healthy. Stop with Ctrl+C. This API requires no database or AI credentials.
The Gateway uses Aspire service discovery to reach the Identity, banking and AI APIs.
See the [Gateway guide](docs/api-gateway.md) for the HTTPS entry point and route inventory.

The banking APIs use SQL Server. Aspire injects each service's own database connection
via `ConnectionStrings__Banking` and configures service discovery for downstream HTTP calls.

```powershell
.\scripts\Start-LocalStack.ps1
```

Use a running Linux-container Docker engine, the .NET SDK selected by `global.json`,
and a trusted ASP.NET Core development HTTPS certificate. The startup script stores
the SQL Server and RabbitMQ passwords in AppHost user secrets on first run and reuses
them for persistent volumes. Open the Aspire dashboard using the sign-in URL printed
in the console. Use Ctrl+C to stop the stack.

Aspire starts SQL Server, RabbitMQ, Redis, the APIs, and the TransactionMonitoring
worker. Startup applies EF migrations and loads 100 synthetic customers, 150
accounts, and 2,000 transactions. Five seeded transactions are flagged and produce
fraud cases with risk indicators through the broker. The Resources view shows
readiness, Swagger links and the Gateway HTTPS URL. See [local infrastructure and verification](docs/local-infrastructure.md).

## Structure

- src/BuildingBlocks: SharedKernel, Observability, EventBus, Security, and existing Persistence.
- src/Services: seven contexts (six banking contexts plus Identity), each with Api, Application, Domain, and Infrastructure projects.
- src/AI: nine projects; specialized AI libraries have no implemented AI features.
- src/Integrations and src/Gateway: Web SDK composition roots.
- orchestration: Aspire AppHost and ServiceDefaults.
- tests: Foundation, banking unit/API contracts, SQL persistence, Identity unit/security, and Identity SQL/HTTP integration tests.
- workers, infrastructure, pipelines: reserved directories with .gitkeep.

The [physical tree](docs/repository-tree.txt) excludes generated bin/obj, Git/IDE metadata,
and local runtime files. The [project inventory](docs/project-inventory.md) lists every
registered project, its restored target framework, and all direct project references.
See [architecture](docs/architecture.md) for dependency decisions.

Identity adds ASP.NET Core Identity, OpenIddict, asymmetric JWTs, PKCE, session revocation,
and the dedicated identity schema. Existing banking features, schemas, and API routes remain.
