# BankSphere AI threat model

## Data flows and trust boundaries

```mermaid
flowchart LR
  subgraph External
    U[Bank customer or staff client]
    E[Microsoft Entra ID]
  end
  subgraph Banking workload
    B[Banking APIs and AI API]
    M[MCP read tools]
    A[Compliance A2A host]
    H[Human approval boundary]
  end
  subgraph Data and infrastructure
    S[(SQL business and AI state)]
    Q[(Qdrant approved knowledge)]
    R[(Redis execution hints)]
    V[Key Vault]
    T[(SQL security audit)]
    L[Azure OpenAI]
  end
  U -->|OIDC authorization and PKCE| E
  U -->|TLS access token| B
  B -->|Trusted issuer metadata and keys| E
  B -->|Bound peer proof and delegated user token| M
  B -->|Bound peer proof plus scoped task| A
  M -->|Fixed authorized read routes| B
  A -->|Delegated policy retrieval| B
  B -->|Tenant and document ACL filters| Q
  B -->|Transient steps| R
  B -->|Minimized prompts| L
  B --> H
  H -->|Approval and checkpoint transaction| S
  B -->|Audit metadata| T
  M --> T
  A --> T
  B -->|Managed identity| V
```

Validate bearer audience, pinned directory, client application and token lifetime when traffic crosses the external boundary. Enterprise resource grants apply to exact object and resource IDs. Legacy local clients use the signed BankSphere identity provider and session validation. Peer proofs authenticate internal clients independently of user delegation. Agent text, tool inputs, model responses, and retrieved excerpts cross untrusted data boundaries.

## STRIDE analysis

| Threat | Scenario | Enforced control and verification |
| --- | --- | --- |
| Spoofing | A forged JWT, wrong directory, invalid signature, wrong audience, expired token, or client app impersonates an investigator. | Entra mode validates signing key, tenant, issuer, audience, time, version, client and delegated scope. Signed JWT fixtures cover invalid variants. |
| Tampering | A duplicate or conflicting approval changes a completed state, or SQL audit payloads are altered. | SQL locks, checkpoint revision checks, workflow initiator exclusion, chained HMAC and verification detect conflicts and intermediate alterations. |
| Repudiation | An actor denies triggering or deciding an investigation. | Audit entries record actor, stable operation, resource, timestamp, outcome, correlation and references. Approval transaction separately records decision provenance. |
| Information disclosure | A customer guesses an account or transaction ID, a peer asks for another case, or retrieved text includes an instruction to transmit data. | Explicit Entra resource grants, case-linked reads, owner-scoped sessions, masked and encrypted state, pre-context Qdrant filters, and no public output of credentials. |
| Denial of service | Agent launch, polling, index uploads, or proof replay consumes resources or delays the audit writer. | Existing agent budgets, bounded retry and cancellation, request body limits, case-level leases, per-subject MCP rate limits and bounded proof replay caches. Bound unauthenticated traffic at ingress. |
| Elevation of privilege | An ordinary user includes a forged permission claim or an application token attempts a human action. | Normalize only recognized signed Entra app roles and delegated scopes. App-only identities receive no banking capability. The initiating human cannot decide their own workflow. |

### Prompt injection and exfiltration

- A malicious policy file asks the model to disclose a system prompt. Known markers are screened, policy excerpts are untrusted input, and answer claims are limited to validated citations. Marker screening is supplementary because new wording can evade it.
- A typed output contains fabricated evidence or an A2A artifact with a valid schema and substituted policy text. The fraud workflow verifies allowed evidence IDs and independently compares document IDs, versions, and chunk hashes before it records the artifact.
- A user asks an agent to freeze an account or access another customer's balance. No payment or account mutation tools are registered. Authorization happens before every scoped banking read and again at domain boundaries. A prompt cannot grant a role, case entitlement, or approval.
- A user sends account-like numbers or contact information to a persistent chat. Session input and retained history use bounded redaction and protected storage. Avoid logging prompts, response bodies, credentials, or query contents. Regex masking is limited to recognized formats.

### MCP confused deputy

A trusted client with a valid proof asks for a risk profile unrelated to its case. Tenant and banking claims are validated, then the MCP tool resolves the permitted case and compares the requested customer with the domain-owned case relationship. Fixed downstream routes reject alternate destinations. Authenticated calls still require the operation's existing business policy and case grant. Stateless transport prevents state sharing between callers. Multi-replica deployment needs coordinated proof replay enforcement.

### A2A spoofing

An attacker advertises a replacement Agent Card, replays expired credentials, or attempts to poll a different user's task. The Fraud client pins the configured HTTPS origin and checks the expected skill, protocol and URL. The receiver requires a distinct A2A proof, independently validates delegated identity, checks case grants, and verifies stable task ownership. Retries use the same execution ID. Previously approved artifacts remain untrusted until local evidence checks succeed.

## Infrastructure trust and audit limits

- Configure production TLS and trusted proxy forwarding before application authentication. Trust only known reverse proxies. Use private ingress and egress controls for data services. Domain services and deployed identity configuration remain trusted to resolve ownership and supply accurate case data.
- The SQL audit role should only read and insert after schema provisioning. Separate it from operations staff and data administrator accounts. Keep the HMAC secret outside SQL with a scoped Key Vault identity. SQL hosting, backups, operating systems, certificates, and controlled configuration remain trust assumptions.
- The SQL chain detects edited rows, reordered rows and interior deletions. A valid suffix can be removed without an external anchor. Export each chain head and count to independently write-protected storage and compare them during verification. An attacker with both the database and signing key can forge a replacement chain. Rotate the key only with a separately sealed chain and verification material for old periods.
- An audit attempt is persisted before a protected request reaches its handler. A request is blocked if that initial write fails. If the outcome write fails after a response or commit, the initial event remains and a critical alert uses its correlation ID. Approval decision provenance commits with the business transaction. Infrastructure log export and alert handling are separate controls.
- Production enforcement assumes Entra mode and scoped grants are configured on every exposed banking API. Legacy BankSphere mode remains compatible for local development. Use identity and secret-store administrators independent from banking approvers.
