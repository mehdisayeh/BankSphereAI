# Banking support AI

BankSphere uses Microsoft Agent Framework 1.28.0 on .NET 9. The AI API registers
an Azure OpenAI chat client through Microsoft.Extensions.AI and resolves the
keyed BankingSupportAgent per request. Each request has a fresh agent run and
its own budget. Both endpoints require the existing `banking-reader` policy.
Tool implementations are registered in code and authorize the current caller
against their own policy before invocation. The built-in tool provides general
support guidance.

## Configuration

Set the following in the AI service environment or AppHost configuration.
Local Development uses `AzureCliCredential` and the Azure CLI sign-in.
Other environments use a system-assigned managed identity by default. Grant
the chosen principal permission to invoke the Azure OpenAI deployment.

| Environment variable | Purpose |
| --- | --- |
| `BankingAi__Endpoint` | HTTPS resource origin |
| `BankingAi__Deployment` | Deployment name supporting chat completions, structured outputs, tools and streaming |
| `BankingAi__InputUsdPerMillionTokens` | Input rate in USD per million tokens |
| `BankingAi__OutputUsdPerMillionTokens` | Output rate in USD per million tokens |
| `BankingAi__ManagedIdentityClientId` | Optional user-assigned managed identity client ID |
| `BankingAi__Timeout` | Request deadline, default `00:00:45` |
| `BankingAi__MaxRetries` | Azure SDK retry limit, default `1` |
| `BankingAi__MaxMessageBytes` | User input size in UTF-8 bytes, default `8192` |
| `BankingAi__MaxInputTokensPerRun` | Estimated input token budget, default `48000` |
| `BankingAi__MaxOutputTokensPerCall` | Provider output cap per attempt, default `512` |
| `BankingAi__MaxOutputTokensPerRun` | Reserved output budget for the complete run, default `3072` |
| `BankingAi__MaxModelCalls` | Model calls per run, including tool follow-ups, default `3` |
| `BankingAi__MaxUsdPerRun` | Estimated USD cost limit, default `0.10` |

Use the highest applicable input and output rates for the selected deployment.
The budget reserves estimated input, capped output and maximum retry spend
before each provider call. Input estimates use UTF-8 byte counts with framing
headroom for messages, tool schemas and structured output. This reservation is
per request. Azure usage is the source for billed token counts.

When endpoint and deployment are both unset, the service can start and its
chat routes return `503 ai.unavailable`. Configuring a provider requires both
settings and positive token rates. The Azure SDK handles transient HTTP retry
and server retry guidance within the run deadline.

## HTTP endpoints

Send `{"message":"How do I contact official banking support?"}` as JSON with
a BankSphere bearer token.

- `POST /api/ai/chat` returns `answer` and `requiresHumanSupport` as typed JSON.
- `POST /api/ai/chat/stream` flushes `delta` events with incremental text and
  ends with `done`. An error before the first event returns Problem Details.
  An error after streaming starts emits a terminal `error` event. A disconnected
  client cancels the run. This route streams text.

The Aspire dashboard receives the `BankSphere.AI` trace and meter, which record
duration, deployment, correlation, tool outcomes and available provider token
usage. Provider payload logs are disabled. Use general support questions and
keep private account, card and customer details out of messages.

Run the credential-free tests with
`dotnet test tests/Unit/BankSphere.AI.Tests`.

API references are available in the [Azure OpenAI provider guide](https://learn.microsoft.com/en-us/agent-framework/integrations/by-component/model-providers/azure-openai)
and the [official .NET structured output sample](https://github.com/microsoft/agent-framework/blob/main/dotnet/samples/02-agents/Agents/Agent_Step02_StructuredOutput/Program.cs).

## Fraud investigation

An investigator with both `banking-reader` and `fraud-reviewer` can submit
`POST /api/fraud-cases/{id}/analyze` with an existing synthetic case UUID and
an empty body. `GET /api/fraud-cases/{id}/analysis` returns the latest saved
report after checking case access again. A report attached to an older case
version returns HTTP 409 and requires fresh analysis. The provider's reported
model identifier and a UTC timestamp are saved with the report.

The agent uses case-bound, read-only tools. The AI API forwards the
investigator's bearer credential to the banking services, which apply their
own policies. The evidence sent to the model is limited to synthetic
transaction amounts and timestamps, risk levels, and provenance identifiers.
Beneficiary references are compared inside Transactions. Reports contain
finding codes and verifiable references. The validator rejects an unknown
evidence identifier, an unsupported finding, or an attempt to waive human
approval before storage.

The synthetic review policy examines the preceding 90 days of booked activity
across the customer's accounts. It uses up to 40 comparable amounts in the
same currency and direction. It flags EUR or USD amounts at 10,000 or higher,
and amounts at least three times the comparison median when three samples
are available. It also checks recorded KYC and current high-risk assessments,
severe case indicators, and whether an outgoing beneficiary is absent from
observed prior beneficiary activity. Insufficient amount history is a finding
in its own right. Risk levels represent review priorities. Every result
requires human approval, and the agent has read-only access.

Set `BankingAi__FraudAnalysisDirectory` to a private writable persistent
directory for deployed instances. By default the AI service uses
`BankSphereAI/fraud-analyses` under the process user's local application data
directory. This file-backed implementation stores one report per case using
atomic replacement and is intended for a single AI API instance. Aspire
supplies service discovery references for the three evidence APIs. For a
standalone host, configure `Services__Transactions`, `Services__Customers`
and `Services__FraudInvestigation` to trusted origins.

## Multi-agent investigation

Use an existing synthetic fraud case UUID and a bearer token with both
`banking-reader` and `fraud-reviewer`.

| Endpoint | Behavior |
| --- | --- |
| `POST /api/investigations/{id}/start` | Run evidence collection and draft review. The response contains the execution ID, state, and revision |
| `GET /api/investigations/{id}/status` | Read the persisted execution state |
| `GET /api/investigations/{id}/report` | Read the evidence-backed report with its draft, approved, or rejected state |
| `POST /api/investigations/{id}/decision` | Approve or reject a pending revision using `{"executionId":"â€¦","revision":2,"approve":true}` |

The Agent Framework graph fans out to transaction-history analysis, customer
risk analysis, and versioned policy retrieval. A failed evidence read leaves a
recorded gap and preserves results from the other branches. An authorization
denial blocks the workflow. The sequential graph invokes FraudAnalysisAgent,
ComplianceAgent, EvidenceReviewerAgent, SupervisorAgent, and
InvestigationReportAgent with separate typed inputs. Each stage receives only
its scoped evidence. The agents have no banking tools. The banking evidence
services authorize the forwarded investigator token.

Conditional edges route to missing evidence resolution first, then enhanced
compliance review for a verified customer risk flag, manual escalation for
other unusual activity, or normal review. The supervisor confirms the
deterministic route. The compliance stage verifies the recorded KYC and risk
indicators. The report lists the required next step, evidence citations and
model versions. It cannot execute the next step.

The workflow persists an application checkpoint at the approval boundary.
`AwaitingApproval` is the request for a human decision. A decision must match
the execution ID and revision. Enhanced reviews also require
`compliance-officer`. Approval resumes at report publication, with one atomic
state transition. Rejection leaves the report marked `Rejected`. Repeating a
start for the same case version returns its existing execution. After an
interruption, a new start after an expired running lease can repeat
the read-only draft phase with the same ID. Replaying an identical decision
does not call an agent again. The workflow has no banking write operations.

`BankingAi__WorkflowTimeout` defaults to two minutes. The directed graphs
have no cycles. The five model calls share a budget and each is capped at
240 output tokens or the configured provider limit, whichever is lower.
`BankingAi__WorkflowCheckpointDirectory` selects a private persistent
directory. The default is `BankSphereAI/workflows` in the service user's
local application data directory. The atomic file repository is intended for
one AI API instance. Approval resumes from the application's persisted boundary,
and the framework executes each read-only graph in process.

The workflow graphs use the [Agent Framework workflow builder and execution APIs](https://learn.microsoft.com/en-us/agent-framework/concepts/workflows/builder-and-execution?pivots=programming-language-csharp).

See [Compliance policy knowledge](policy-knowledge.md) for the Aspire Qdrant resource and RAG API.
