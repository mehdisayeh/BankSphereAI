<div align="center">

# BankSphere AI

**An AI-powered banking operations platform for managing customer records, assessing risk, and investigating fraud with human oversight.**

![.NET 9](https://img.shields.io/badge/.NET-9-512BD4?style=flat-square&logo=dotnet&logoColor=white)
![React 19](https://img.shields.io/badge/React-19-087EA4?style=flat-square&logo=react&logoColor=white)
![TypeScript](https://img.shields.io/badge/TypeScript-5.9-3178C6?style=flat-square&logo=typescript&logoColor=white)
![Aspire](https://img.shields.io/badge/Aspire-13.6-5C2D91?style=flat-square)
![Azure OpenAI](https://img.shields.io/badge/Azure-OpenAI-0078D4?style=flat-square)

[Architecture](#-architecture) · [Agentic AI](#-agentic-ai) · [Workspace](#-workspace) · [Quick start](#-quick-start)

</div>

## 🏦 Overview

BankSphere AI brings core banking, fraud investigation, credit assessment, and compliance into one role-aware workspace. Its business objectives are to streamline daily operations, give reviewers traceable evidence and policy citations, and preserve human accountability for case decisions.

| Area | Implemented capabilities |
| --- | --- |
| **Banking operations** | Operations dashboard with queue drilldowns, customer onboarding and contact updates, account opening and lifecycle management, balance views, and searchable transaction history. |
| **Transaction monitoring and fraud** | Event-driven monitoring of simulated transactions, detection history, fraud case intake, assignment, evidence review, escalation, and decision timelines. |
| **Credit and compliance** | Credit application intake, assessment and independent review, plus compliance screening, KYC, due diligence, and case decisions. |
| **AI-assisted work** | Saved assistant conversations, streamed quick questions, contextual Copilot, policy search and grounded answers, plus fraud workflow progress and approval queues. |

## 🏗 Architecture

```mermaid
flowchart LR
    UI["React workspace"] -->|"Same-origin HTTPS"| GW["ASP.NET Core / YARP Gateway"]
    GW --> ID["Identity / OpenIddict"]
    GW --> OPS["Customers · Accounts · Transactions"]
    GW --> RISK["Fraud · Credit · Compliance"]
    GW --> AI["AI API / Agent Framework"]

    OPS -->|"Transaction events"| MQ["RabbitMQ"]
    MQ --> MON["Transaction Monitoring worker"]
    MON -->|"Monitoring and detection events"| MQ
    MQ -->|"Projection updates"| OPS
    MQ -->|"Fraud detections"| RISK

    AI -->|"Scoped tool calls"| MCP["MCP Server"]
    MCP --> OPS
    MCP --> RISK
    MCP -->|"Policy search"| AI
    AI -->|"Delegated assessment"| A2A["Compliance A2A Host"]
    A2A -->|"Policy evidence"| AI
    AI --> AZ["Azure OpenAI"]
    AI --> VEC[("Qdrant policy index")]
    AI --> CACHE[("Redis execution cache")]
    ID --> SQL[("SQL Server / separate databases")]
    OPS --> SQL
    RISK --> SQL
    MON --> SQL
    AI --> SQL
```

Aspire AppHost wires the local services and infrastructure, supplies service discovery and configuration, and exposes health and telemetry in the dashboard.

### Microservices

| Service | Responsibility |
| --- | --- |
| **Identity** | Sign-in, OIDC token issuance, session lifecycle, and access administration. |
| **Customers** | Customer records, contact information, and eligibility. |
| **Accounts** | Account opening, lifecycle actions, and balance projections. |
| **Transactions** | Transaction directory, simulation, and published transaction events. |
| **Transaction Monitoring** | Background worker that evaluates transaction events and publishes monitoring outcomes. |
| **Fraud Investigation** | Fraud case intake, evidence, assignments, review, and human decisions. |
| **Credit Assessment** | Application intake, assessment, recommendation, and review. |
| **Compliance** | Screening, KYC, due diligence, and compliance case lifecycle. |

The **AI API** hosts the assistant, Copilot, policy knowledge, and investigation orchestration. The **Gateway** serves the React workspace and routes its API requests. The **MCP Server** and **A2A Host** expose separate integration endpoints.

### Technology stack

| Layer | Technologies |
| --- | --- |
| **Web** | React 19, TypeScript, Vite |
| **Services and edge** | .NET 9, C# 13, ASP.NET Core, YARP |
| **Data and messaging** | SQL Server, EF Core, RabbitMQ, Redis, Qdrant |
| **AI and protocols** | Microsoft Agent Framework, Microsoft.Extensions.AI, Azure OpenAI, MCP SDK, A2A .NET SDK (preview) |
| **Identity and operations** | ASP.NET Core Identity, OpenIddict, Microsoft Entra ID, .NET Aspire, OpenTelemetry |

## 🤖 Agentic AI

| Capability | How BankSphere AI uses it |
| --- | --- |
| **Multi-agent fraud investigation** | Parallel evidence collection feeds fraud analysis, compliance review, evidence review, supervision, and report drafting. Versioned approval checkpoints let an independent reviewer approve, reject, or request more evidence. Reports remain advisory. |
| **Agentic RAG** | Policy ingestion and semantic retrieval use Azure OpenAI embeddings and Qdrant. Tenant, document, and effective-date filters constrain retrieval. The workflow uses approved excerpts and validates citations for grounded answers and reviews. |
| **MCP** | The Streamable HTTP server exposes scoped, read-only tools for transaction summaries, customer risk, fraud evidence and status, policy search, and credit summaries. |
| **A2A** | The fraud workflow can delegate a policy assessment to the Compliance A2A Host. The host publishes an Agent Card and returns references that the workflow checks against independently retrieved evidence. |

[AI workflows](docs/ai-infrastructure.md) · [Policy knowledge](docs/policy-knowledge.md) · [MCP](docs/mcp-integration.md) · [A2A](docs/a2a-integration.md) · [Persistent AI state](docs/ai-state.md)

## 🔐 Security and enterprise design

- **Identity and authorization.** The workspace uses OIDC authorization code with PKCE and keeps tokens in memory. APIs validate access tokens and enforce permissions and resource grants. Microsoft Entra ID is a configurable authentication mode for supported hosts.
- **Delegated AI access.** MCP and A2A validate short-lived service proofs alongside user delegation. Resource grants and document ACLs constrain the evidence each call can retrieve.
- **Accountability.** Independent review gates, versioned decisions, and operational audit records preserve actor and decision history. A configurable SQL security audit sink adds HMAC-chain integrity verification.
- **Service boundaries and reliability.** Banking contexts own their data and separate API, application, domain, and infrastructure layers. SQL outbox and inbox patterns support durable event delivery and deduplication. OpenTelemetry and health endpoints expose runtime signals.

[Identity](docs/identity.md) · [Resource authorization](docs/resource-authorization.md) · [Enterprise security](docs/enterprise-security.md)

## 🖥 Workspace

| Operations Dashboard | Fraud Investigation | Policy Knowledge Base |
| :---: | :---: | :---: |
| _Screenshot placeholder_ | _Screenshot placeholder_ | _Screenshot placeholder_ |
| Activity trends and queue drilldowns | Case evidence, AI execution history, and review | Policy lifecycle, semantic search, and cited answers |

The React workspace also includes an AI Banking Assistant, contextual Copilot drawers, and permission-scoped administration for users, roles, resource access, and audit logs. [Frontend guide](frontend/README.md)

## 🚀 Quick start

Prerequisites are Windows with PowerShell, the **.NET SDK selected by [global.json](global.json)** (9.0.302 or a later patch in the same feature band), **Node.js 24+**, and a running **Docker engine in Linux-container mode**.

From the repository root:

```powershell
dotnet dev-certs https --trust
npm --prefix frontend ci
npm --prefix frontend run build

$env:Gateway__EnableBrowserAuthHarness = 'true'
$env:Gateway__WorkspaceDirectory = (Resolve-Path frontend/dist).Path
.\scripts\Start-LocalStack.ps1 -EnableDevelopmentAccess
```

1. Open the Aspire dashboard using the URL printed in the console. Check resource readiness, then open the workspace at **[https://localhost:7143/app](https://localhost:7143/app)**. AppHost provisions the local dependencies, applies migrations, and loads synthetic development data.
2. Sign in with an enabled, confirmed BankSphere Identity account. Follow the local guide to set up a development persona and assign roles and record grants. New account confirmation requires SMTP configuration. [Local setup and access provisioning](docs/local-infrastructure.md)
3. For model-backed features, configure an Azure OpenAI chat deployment and credentials. Policy retrieval also requires an embedding deployment and scoped policy documents. [AI setup](docs/ai-infrastructure.md) · [Policy setup](docs/policy-knowledge.md)

## 📁 Repository layout

| Path | Contents |
| --- | --- |
| `frontend/` | React workspace, feature modules, and UI tests |
| `src/Services/` | Banking and Identity APIs, plus the monitoring worker |
| `src/AI/` | Agents, workflows, RAG, state, and AI API |
| `src/Gateway/` · `src/Integrations/` | YARP Gateway, MCP Server, and A2A Host |
| `src/BuildingBlocks/` | Shared kernel, security, persistence, messaging, and observability |
| `orchestration/` | Aspire AppHost and shared service defaults |
| `tests/` · `scripts/` · `docs/` | Test suites, local tooling, and technical guides |

## 🧪 Testing and engineering

```powershell
dotnet build BankSphereAI.slnx
dotnet test BankSphereAI.slnx
npm --prefix frontend run lint
npm --prefix frontend test
```

The solution includes xUnit unit, API contract, SQL and messaging integration, and architecture tests. Frontend coverage uses Vitest and Testing Library, with a separate Playwright browser authentication suite. The architecture tests enforce project boundaries. The build centralizes package versions and treats analyzer warnings as errors.

See the verification guide for integration prerequisites, including SQL Server, and recorded results. [Verification](docs/verification.md) · [Architecture decisions](docs/architecture.md)
