# Fraud and Compliance A2A

The Fraud Investigation workflow calls the separately deployable BankSphere.A2AHost during its Compliance stage. It uses the official A2A .NET SDK v1 protocol over JSON-RPC. The current NuGet package is a preview. The public Agent Card is available at /.well-known/agent-card.json and advertises only the protocol endpoint, contract version, and assessment skill.

The version 1 request contains the workflow execution ID, investigation ID, and a fixed policy topic. The Compliance host retrieves approved policy chunks using the delegated banking identity. The AI API applies its existing tenant, document ACL, and effective-date filtering. The remote artifact contains a bounded disposition and policy references with content hashes. Policy text stays in the knowledge service and the fraud workflow's local retrieval. The workflow checks reference IDs, versions, and hashes against independently retrieved evidence before persisting an assessment. Remote results cannot authorize banking actions or override workflow routing.

## Configure and run

Aspire provisions separate development A2A proof credentials and wires the AI client to the Compliance host. Give each investigator an explicit case grant using the token's immutable subject:

```text
BankingA2A__CasesBySubject__<subject>__0=<investigation-guid>
```

Configure the same user's knowledge tenant and document ACL in the [policy knowledge guide](policy-knowledge.md). Start the Aspire AppHost, open the Compliance Agent Card at http://localhost:5087/.well-known/agent-card.json, and start a scoped fraud workflow through POST /api/investigations/{id}/start. The completed report includes the validated remote assessment in its Compliance stage. Use the same active banking identity for the workflow and policy permissions.

For independent deployment, configure the following settings with private HTTPS endpoints and a shared A2A-specific proof key from a secret store. The key is Base64 for at least 32 random bytes.

| Service | Setting |
| --- | --- |
| Fraud AI API | BankingA2A__Endpoint, BankingA2A__ProofKey, optional BankingA2A__Timeout |
| Compliance A2A host | BankingA2A__PublicEndpoint, BankingA2A__KnowledgeOrigin, BankingA2A__ProofKey, BankingA2A__StateDirectory, BankingA2A__CasesBySubject |
| Compliance A2A host | Authentication__Authority for the trusted banking issuer |

The client pins the configured endpoint and checks the Agent Card before sending any credential. Each POST carries a short-lived service proof bound to the delegated banking JWT. The receiving service verifies the proof, rejects replay, validates the JWT and session, and checks the caller's case grant. HTTPS is required outside development. A standalone AI API with A2A configuration absent retains its local Compliance stage flow.

## Task lifecycle

The server persists an immutable request identity and task snapshot before starting detached work. Duplicate sends for the same actor and execution return the same logical task. A request conflict for that execution is rejected. The client polls task state, retries transient transport and policy failures, and requests remote cancellation when its deadline or caller cancellation is reached. A duplicate send with fresh credentials can recover a working task interrupted by a process restart. A canceled or completed task cannot be restarted. Credentials are held only in memory during active work.

Use a private persistent state directory. The file store holds an exclusive writer lock and uses atomic snapshot replacement. It supports one Compliance process per directory. A multi-replica deployment needs a shared transactional task store and coordinated replay enforcement. Retain terminal snapshots for the deployment's replay window.

## Verification

```powershell
dotnet test tests/Integration/BankSphere.A2A.IntegrationTests
```

The suite uses the official SDK, the production ASP.NET transport over Kestrel TCP, signed JWT fixtures, and controlled policy responses. It covers discovery, authorized calls, outages, malformed artifacts, credential expiry, duplicate requests, task persistence, cancellation, and transient recovery.

The Aspire smoke check used the AppHost-managed Compliance process and a separate SDK client over TCP. Isolated HTTPS fixtures supplied the identity metadata, session validation, and fictional policy data. The full Docker-backed banking stack was unavailable during this check.
