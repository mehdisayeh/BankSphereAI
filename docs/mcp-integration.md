# BankSphere MCP integration

The MCP server exposes stateless Streamable HTTP at /mcp with the official ModelContextProtocol.AspNetCore SDK. It advertises six read-only tools and typed result schemas. Existing banking APIs remain responsible for authentication, permissions, and domain-owned data. Scoped fraud and credit routes also check the operator's resource grants independently.

| Tool | Scope |
| --- | --- |
| get_transaction_summary | Fraud reviewer and assigned case. The case identifies the transaction. |
| get_customer_risk_profile | Fraud reviewer and assigned case. The customer ID must match the case. |
| get_fraud_case_evidence | Fraud reviewer and assigned case. Only evidence IDs and indicator severities are returned. |
| get_case_investigation_status | Fraud reviewer and assigned case. |
| search_banking_policies | Compliance officer or fraud reviewer. The AI API independently applies the caller's tenant mapping and policy ACLs. |
| get_credit_assessment_summary | Credit officer and explicitly assigned application. |

Each caller also needs banking-reader and the banking OAuth scope. Provision grants using the immutable subject from the banking access token. Aspire forwards these settings to the MCP server and domain APIs in development:

```text
BankingMcp__Grants__<subject>__Cases__0=<investigation-guid>
BankingMcp__Grants__<subject>__CreditApplications__0=<application-guid>
```

For policy retrieval, configure the subject's tenant and approve the document ACL as described in [Compliance policy knowledge](policy-knowledge.md).

## Service identity and transport

The AI client signs a separate MCP service proof for each HTTP request. The proof expires in 30 seconds and is bound to the banking access token supplied in X-Banking-Delegation. The MCP server checks the proof and prevents replay, then independently validates the user delegation with BankSphere Identity. Downstream services receive the validated user's banking token and validate it themselves. The MCP service proof stays within the AI-to-MCP connection. An agent cannot supply an identity, endpoint, or credential through tool arguments.

The local Aspire environment provisions a random ephemeral proof key for the two services. For production, supply BankingMcp__ProofKey from a secret store to both the AI API and the MCP server. Use a Base64-encoded random key of at least 32 bytes. Configure BankingMcp__Endpoint on the AI API with the MCP HTTPS URL ending in /mcp. Set Authentication__Authority and the MCP server's trusted HTTPS Services__Transactions, Services__Customers, Services__Cases, Services__Credit and Services__Knowledge origins. Configure the same grants on the MCP server and affected fraud and credit APIs. Production rejects inbound plain HTTP and downstream plain HTTP origins. The proof is an internal BankSphere service credential. Generic OAuth-only MCP clients require an adapter that implements this delegation protocol.

The Fraud Agent uses MCP for transaction, risk and case evidence when the connector is configured. Its bounded transaction history stays on the existing application reader. The Compliance Agent retrieves approved excerpts through the MCP policy tool. Errors from a configured connector fail the relevant read. Standalone AI deployments with no MCP configuration retain their existing readers.

Timeout and per-subject request limits are configured by BankingMcp__Timeout (default 8 seconds) and BankingMcp__RequestsPerMinute (default 60). Timed-out or denied tool calls return error codes and correlation IDs. Audits record the subject, tool, outcome, elapsed time and trace, without tool arguments or result content. Replay protection and request limits are process-local. Multi-replica deployments need shared enforcement before using the same service identity across replicas.

## Verification

```powershell
dotnet test tests/Integration/BankSphere.Mcp.IntegrationTests
```

These tests use the actual SDK client and ASP.NET Core MCP route with controlled downstream HTTP fixtures. They exercise discovery, typed responses, proof binding, replay, scopes, invalid inputs, deadlines and safe errors.
