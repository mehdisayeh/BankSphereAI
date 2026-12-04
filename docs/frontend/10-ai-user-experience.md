# AI user experience

| Capability | UI / integration | Data and limits |
| --- | --- | --- |
| AI-02 One-shot banking chat | Assistant composer | BankingSupportAnswer includes answer and requiresHumanSupport |
| AI-03 Streamed banking chat | POST with fetch and AbortController | SSE delta/text, done, error/code/correlationId only |
| AI-04 through AI-09 Saved conversation | Start opt-in, search titles, restore, rename and delete | Owner-only SQL history, bounded redacted transcript and revision-checked mutations |
| AW-01–02 Case analysis | Case advisory panel | Structured risk, findings and evidence references; requires scoped tools and matching synthetic transaction facts |
| AW-03, AW-05, AW-06, AW-12 through AW-15 Multi-agent investigation | Case status, execution history, report and live timeline | Show observed progress, validated stages and authorized evidence with persisted recovery |
| AW-07–11 Human approval | Case-linked pending list and drawer | Checkpoint decision, expiry, case grants and enhanced compliance gate |
| KB-01–02 Policy ingestion/status | Authorized Upload and document status lookup | Metadata, content hash, chunk count and indexing timestamp |
| KB-03 Semantic search | Knowledge search results | Effective version, tenant, ACL, location and snippets |
| KB-04 Grounded answer | Policy question and citations | Show exact structured citation references and quote when supported |

BankingSupportChat resolves a keyed support agent. The fraud workflow composes FraudAnalysisAgent for transaction patterns, ComplianceAgent for policy/compliance, EvidenceReviewerAgent for evidence gaps, SupervisorAgent for route/next-step judgment and InvestigationReportAgent for final report. ConcurrentEvidenceWorkflow combines transaction history, customer risk and policy observations. Internal MCP provides scoped banking fact reads and A2A delegates compliance work over an authenticated server path. Direct browser calls stop at Gateway. See [agent definitions](../../src/AI/BankSphere.AI.Agents/InvestigationAgents.cs), [MCP](../mcp-integration.md), [A2A](../a2a-integration.md) and [state](../ai-state.md).

Render case workflow states exactly as returned (Running, AwaitingApproval, NeedsMoreEvidence, Completed, Rejected, Failed, Cancelled). Start/status/report are case-scoped. The workflow source verifies a matching synthetic transaction; this constrains immediate operational use. Start may execute concurrently gathered and sequential analysis during the initiating request. A 202 also represents an approval boundary, not necessarily detached execution. Requester self-approval is forbidden. Follow an execution using AW-15 and reconnect from the last processed event ID. Read AW-14 for state recovery and validated outputs. Disconnecting the observer leaves the start request independent. The compatibility decision endpoint has a deployment-dependent result and is excluded from persistent clients. Escaped plain text, status banners and evidence deep links avoid exposing untrusted markup. Render the allowlisted workflow event labels as a timeline and use the persisted timestamps for stage timing. Saved chat commits a complete answer at its expected revision before the result is available. Use stateless streaming for token-by-token chat. AI approval records acceptance of advisory work. The banking fraud decision remains FR-05.

## G11 browser behavior

The Assistant sidebar searches server titles and pages by the returned offset. Opening an entry restores its retained transcript. Renaming and deleting use the loaded revision. On a conflict, the workspace reloads the record and requires a fresh explicit submission. Message drafts stay in memory while the current conversation reloads.

The Investigation workspace offers global history and a case-scoped view. Case filters accept the case ID. The date window includes the From date and excludes the Before date at midnight UTC. Open an execution to review its validated stages, authorized references, approval history and report. Use Refresh history to discover a newly started execution. Watch progress subscribes to Gateway independently. Stop watching closes the observer. Reconnect uses the last processed sequence for the open execution and recovers persisted details after the stream ends. The visible event history is limited to the most recent 500 events. Closing the detail view discards its in-memory cursor.

## Knowledge Base and contextual Copilot

Open Knowledge Base to filter the server-side document directory and inspect the effective date, classification, ACL, current index and accessible revision history. Compliance officers with document access can upload or replace policy content, publish new metadata versions, deactivate or archive, retry indexing and delete after configured retention. Search and ask use the current authorized index. Answers show the cited policy source, version, location and verbatim excerpt.

The Assistant offers a Contextual Copilot panel with entity type and ID fields. Existing or future detail pages can render the same component with a fixed `context` prop. Requests display validated SSE frames as they arrive. Cancel request or leaving the view aborts the request. The panel reports entity evidence availability separately from policy support. Its approved entity evidence is limited to a synthetic transaction summary for transaction contexts and fraud cases with a matching readable synthetic transaction. The four other context types can ask policy questions and receive an unavailable entity evidence result. Production evidence projections need explicit approval. The panel presents advisory results and leaves banking workflow decisions to the existing human-owned commands.

Treat a report, chat answer, citation or evidence pointer as a read-only projection. Keep the supported/unsupported grounding signal separate from entity evidence availability, verify cited versions when linking, and preserve distinct workflow approval and banking decision controls. A disconnected observer can reopen execution details and resume from a validated cursor.
