# AI user experience

| Capability | UI / integration | Data and limits |
| --- | --- | --- |
| AI-02 One-shot banking chat | Assistant composer | BankingSupportAnswer includes answer and requiresHumanSupport |
| AI-03 Streamed banking chat | POST with fetch and AbortController | SSE delta/text, done, error/code/correlationId only |
| AI-04–06 Saved conversation | Start opt-in, restore known ID, send message with revision | SQL retention, owner authorization, bounded/redacted history, no saved stream or history index |
| AW-01–02 Case analysis | Case advisory panel | Structured risk, findings and evidence references; requires scoped tools and matching synthetic transaction facts |
| AW-03,05,06 Multi-agent investigation | Case status and report | Render returned stages, outcome, evidence and next step; no invented live agent events |
| AW-07–11 Human approval | Case-linked pending list and drawer | Checkpoint decision, expiry, case grants and enhanced compliance gate |
| KB-01–02 Policy ingestion/status | Authorized Upload and document status lookup | Metadata, content hash, chunk count and indexing timestamp |
| KB-03 Semantic search | Knowledge search results | Effective version, tenant, ACL, location and snippets |
| KB-04 Grounded answer | Policy question and citations | Show exact structured citation references and quote when supported |

BankingSupportChat resolves a keyed support agent. The fraud workflow composes FraudAnalysisAgent for transaction patterns, ComplianceAgent for policy/compliance, EvidenceReviewerAgent for evidence gaps, SupervisorAgent for route/next-step judgment and InvestigationReportAgent for final report. ConcurrentEvidenceWorkflow combines transaction history, customer risk and policy observations. Internal MCP provides scoped banking fact reads and A2A delegates compliance work over an authenticated server path. Direct browser calls stop at Gateway. See [agent definitions](../../src/AI/BankSphere.AI.Agents/InvestigationAgents.cs), [MCP](../mcp-integration.md), [A2A](../a2a-integration.md) and [state](../ai-state.md).

Render case workflow states exactly as returned (Running, AwaitingApproval, NeedsMoreEvidence, Completed, Rejected, Failed, Cancelled). Start/status/report are case-scoped. The workflow source verifies a matching synthetic transaction; this constrains immediate operational use. Start may execute concurrently gathered and sequential analysis during the initiating request. A 202 also represents an approval boundary, not necessarily detached execution. Requester self-approval is forbidden. Poll Running with bounded backoff and pause when the page is hidden. Show progress only from server state or completed report stages. The compatibility decision endpoint has a deployment-dependent result and is excluded from persistent clients. Escaped plain text, status banners and evidence deep links avoid exposing untrusted markup. No chain-of-thought, AG-UI event feed, generic contextual copilot, agent tool timeline, user conversation list or knowledge document browser is exposed. Contextual AI is limited to the case-ID contracts. Suggested prompts can be local help text without appended banking data. AI approval records acceptance of advisory work. The banking fraud decision remains FR-05.
