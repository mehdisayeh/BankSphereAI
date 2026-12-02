# Persistent AI state

The existing Aspire SQL Server resource provisions a separate BankSphere_AI_State database through ConnectionStrings__ai-state. It holds conversation sessions, current investigation checkpoints, retained executions, progress events and approval decisions. Redis holds only short-lived execution step hints. Approved documents, access policies, source provenance, and retrieval remain in the [policy knowledge subsystem](policy-knowledge.md).

## Workflow and approval recovery

Start an investigation through POST /api/investigations/{id}/start. SQL records the current step, execution ID, case version, optimistic checkpoint revision, and execution lease. An authorized retry after lease expiry uses the same execution ID. Read-only analysis may replay after a crash. An already-persisted approval boundary retains its report and does not rerun the agents.

Approval creation and checkpoint pause commit together. A decision and the corresponding checkpoint change also commit together. The same actor can retry the same decision at the original checkpoint version and receive the recorded outcome. A competing decision returns 409. An expired request returns 410 and never approves itself. Requesting more evidence closes that approval and moves the workflow to evidence resolution. A new investigation run requires a newer case version.

Configure an explicit case grant for each investigator:

```text
BankingState__CasesByInvestigator__<signed-user-subject>__0=<investigation-guid>
```

The caller needs a valid interactive banking session, banking-reader and fraud-reviewer policies, and current authorization from the fraud service. Enhanced compliance routes also require compliance-officer. Case grants are independent from agent tool grants.

| Endpoint | Use |
| --- | --- |
| GET /api/approvals/pending | List up to 25 active, permitted requests. Pass before=<id> to page. |
| GET /api/approvals/{id} | Read the request or its recorded outcome. |
| POST /api/approvals/{id}/approve | Approve using a body containing checkpointVersion. |
| POST /api/approvals/{id}/reject | Reject using a body containing checkpointVersion. |
| POST /api/approvals/{id}/request-evidence | Request more evidence using a body containing checkpointVersion. |

The existing investigation decision endpoint uses the same approval transaction when SQL is configured. Legacy workflow files remain on disk and are not automatically imported. An explicitly configured legacy checkpoint directory remains available for development when the SQL connection is absent.

## Conversation sessions

POST /api/ai/sessions creates an opt-in session. The session collection GET lists owner-only metadata. PATCH renames and DELETE removes a session at its expected revision. GET /api/ai/sessions/{id} returns that user's session. POST /api/ai/sessions/{id}/chat accepts message and revision. The provider sees at most the last eight retained turns, with user and assistant messages in their original roles. Common account-like numbers, IBANs and email patterns are redacted before session persistence. Input and assistant history are bounded. The existing chat endpoints remain stateless. No chat content is indexed by Qdrant or stored in Redis.

## Storage and retention

Set optional BankingState__SessionLifetime, BankingState__ApprovalLifetime, and BankingState__CleanupInterval as .NET TimeSpan strings. Defaults are one day, two days, and fifteen minutes. Expired conversations are inaccessible immediately and removed by the cleanup worker. Set BankingState__TerminalHistoryRetention to enable deletion of old terminal workflow and approval audit records. Audit history is retained by default. Current running, approval and evidence-resolution checkpoints are excluded from terminal cleanup. Retained executions and their events are pruned after their latest checkpoint and approval dependencies are removed.

SQL protects session and checkpoint payloads using ASP.NET Core Data Protection. In Windows development the key ring uses DPAPI. A production deployment requires an encrypted SQL connection with certificate verification, a shared persistent BankingState__KeyDirectory, and an external BankingState__KeyCertificatePath with its password supplied directly by the secret store. Preserve those keys with the database backups. The isolated database is upgraded under the existing SQL schema lock on first use or readiness. The upgrade copies the surviving current checkpoint per case into history with an unknown start time and no replay events. It adds session metadata with a default title and uses creation time when legacy activity is unknown. Entra sessions use the verified tenant and subject as owner. Legacy unqualified owners have no stored tenant provenance and are inaccessible in Entra mode until expiry. Redis failures do not affect persisted checkpoint revisions or approval decisions.

For AppHost-managed deployments, supply the certificate password through the secret parameter Parameters__ai-state-key-password.

Run the SQL-backed integration cases against an isolated database on the local SQL Express instance, or supply BANKSPHERE_TEST_SQL_CONNECTION for an alternate test server. The tests create and drop only their uniquely named test databases.

```powershell
dotnet test tests/Unit/BankSphere.AI.Tests --filter FullyQualifiedName~Sql
```
