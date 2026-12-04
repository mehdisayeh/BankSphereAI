# API contracts

For current Gateway hosting, browser and live provider verification, see the [F06 readiness report](18-f06-readiness.md).

The Gateway allowlist and downstream endpoint mappings govern public reachability. [Administration and audit](#administration-and-audit) extends the banking, AI and Identity inventory below.

## Administration and audit

AD routes use the prefix `/identity/administration` in native Identity mode. A live banking API session with no role claim and a configured dedicated subject is required for a duty. The capabilities probe returns four booleans and is the sole administration navigation input. Exact banking record rights still apply downstream.

| ID | Method and suffix | Duty | Input and successful result |
| --- | --- | --- | --- |
| AD-01 | GET /capabilities | Authenticated | `AdministrationCapabilities {accounts,roles,audit,resources}` |
| AD-02 | GET /users | Accounts, Roles or Resources | `search` ≤256, `enabled`, `confirmed`, `sort=email\|email-desc\|newest`; page of `AdministrationUser` |
| AD-03 | GET /users/{id} | Accounts, Roles or Resources | `AdministrationUserDetails {account,roles,permissions,canManage}` |
| AD-04 | GET /roles | Roles | Array of `AdministrationRole {name,permissions}` |
| AD-05 | GET /users/{id}/sessions | Accounts | Page of `AdministrationSession` |
| AD-06 | PUT /users/{id}/enabled | Accounts | Required JSON boolean `enabled`; 204 |
| AD-07 | PUT /users/{id}/lockout | Accounts | Required JSON boolean `locked`; 204 |
| AD-08 | DELETE /users/{id}/sessions/{session} | Accounts | Session ID 1–100 characters; 204 |
| AD-09 | PUT or DELETE /users/{id}/roles/{role} | Roles | Catalog role 1–64 characters; 204 |
| AD-10 | GET /resource-catalog | Resources | Optional exact `resource` and boolean `write`; page of `ManagedResourceGrant` |
| AD-11 | GET /users/{id}/grants | Resources | Array of `ManagedResourceGrant {resource,resourceId,write}` |
| AD-12 | GET /users/{id}/grant-history | Resources | Page of Identity administration audit records |
| AD-13 | PUT or DELETE /users/{id}/grants/{resource}/{resourceId}/{mode} | Resources | Exact catalog enum, UUID and lowercase `read` or `write`; 204 |
| AD-14 | GET /audit | Audit | Page of Identity administration audit records |

`AdministrationUser` fields are id, nullable email, displayName, enabled, emailConfirmed, nullable lockoutEndUtc and createdAtUtc. `AdministrationSession` fields are id, clientId, createdAtUtc, lastUsedAtUtc, expiresAtUtc and nullable revokedAtUtc. Administration pages return items and nullable nextOffset, with offset 0–1,000,000 and limit 1–100, default 25. User sort ties use ID. Sessions sort newest created first and audit newest occurrence first, both with ID tie-break. Catalog sorts by resource, UUID and write flag.

Account, role and grant actions check protected targets, user eligibility and configured duties. Added roles/grants require eligible enabled and confirmed targets. Successful changes to account status, lockout, roles or grants invalidate target sessions. Revoking a single session affects that session. Treat 400 as validation, 401 as session loss, 403 as duty/protected target denial and 404 as missing target. Refresh state after a failed or ambiguous command. These actions have no frontend revision or G14 recovery headers. [Bootstrap and grant lifecycle](17-administration.md)

| Audit GET | Effective access and resource boundary |
| --- | --- |
| /operations/audit/customers, /accounts, /transactions, /fraud under /operations/audit | Banking reader; exact read grants on corresponding entities |
| /operations/audit/credit | Banking reader and credit officer; exact application read grants |
| /operations/audit/compliance | Compliance officer; exact case read grants |
| /operations/audit/ai-approvals | Investigator, exact fraud-case and approval visibility, downstream access and enhanced-compliance checks |
| /api/knowledge/audit | Reader and compliance officer, tenant and document ACL |
| /identity/administration/audit | Native Audit duty |

Each audit source supports `actor, entity, domain, entityType, action, from, to, outcome, correlation, offset, limit`; timestamps are inclusive and `entity` is a UUID. Identity uses UUID actor and accepts domain identity and entityType user. Banking actor is a bounded string (100 chars), action ≤200; Identity and AI approval action ≤80. AI approval accepts domain ai-approvals, entityType approval and outcome succeeded. Choose known fixed values per source. Return items and nextOffset with audit identity, actor, entity, operation, occurrence time, outcome, correlation and bounded before/after state where recorded. AI approvals expose caseId. Preserve source-specific request validation and audit retention. These feeds represent committed operations. [Audit route and persistence notes](../api-gateway.md#operational-audit)

## Gateway and banking contracts

The [Gateway allowlist](../../src/Gateway/BankSphere.Gateway/GatewayRoutes.cs) is authoritative for method, service, route, policy, limits and timeouts. The downstream path equals the Gateway path except GET `/api/ai` → `/`. The `:guid` suffix is a router constraint, so send only the UUID. R = banking-reader, O = banking-operator, F = fraud-reviewer, C = compliance-officer, S = simulator, I = R and F, K = R and C. “auth” denotes the Gateway default authenticated bearer policy. Public OAuth and cookie endpoints still apply Identity protocol requirements.

The listed policy is required for entry. Banking record routes and linked creates also check explicit grants on route IDs or body references. AI case endpoints retain case and downstream checks. Treat a resource-denied 404 the same as a missing record. TX-03 replay keys are scoped to account, customer, source and external reference. [Resource authorization](../resource-authorization.md)

### CU-05 customer directory query

| Parameter | Contract |
| --- | --- |
| `search` | Optional trimmed text up to 254 characters. Matches a customer number prefix, a substring of the full legal individual name or preferred name, a substring of the registered business name, or an exact stored email or phone. SQL collation controls text comparison. URL-encode input. |
| `type` | `Individual` or `LegalEntity`. All filters are optional and combine with AND. |
| `segment` | `Retail`, `PrivateBanking`, `SmallBusiness` or `Corporate`. |
| `status` | `Onboarding`, `Active`, `Suspended` or `Closed`. |
| `kycStatus` | `Pending`, `Verified` or `Expired`. |
| `pageNumber`, `pageSize` | Default 1 and 25. Supported ranges are 1–100000 and 1–100. |
| `sort`, `descending` | Sort by `customerNumber` (default), `name`, `type`, `segment`, `status` or `kycStatus`. Direction defaults to ascending. Ties use ascending ID. Enum sorting uses the declared enum order. |

`Page<CustomerSummary>` returns `items`, `pageNumber`, `pageSize` and `totalCount`. Counts include only matches visible under the caller’s customer read grants. A page beyond the last returns empty items and the filtered total. A caller with no read grants receives zero matches. Invalid parameters return 400, unauthenticated callers receive 401, and callers missing the reader policy receive 403. The response is private to the authenticated call and uses `Cache-Control: no-store`.

### AC-03 and AC-04 account directory queries

| Parameter | Contract |
| --- | --- |
| `search` | Optional trimmed text up to 64 characters. Matches an account number prefix or exact account UUID, IBAN or BIC. IBAN accepts spaces and lowercase letters. BIC lookup accepts lowercase letters. |
| `type` | `Current`, `Savings` or `Business`. All filters are optional and combine with AND. |
| `productCode` | Exact product code, up to 250 characters. SQL collation controls account number and product code comparisons. |
| `currency` | Supported three-letter currency code. Normalized to uppercase. |
| `status` | `Pending`, `Active`, `Suspended`, `Frozen` or `Closed`. |
| `pageNumber`, `pageSize` | Default 1 and 25. Supported ranges are 1–100000 and 1–100. |
| `sort`, `descending` | Sort by `accountNumber` (default), `productCode`, `type`, `currency`, `status` or `openedAt`. Default direction and ID tie-breaker are ascending. Enum sorting uses the declared enum order. |

`Page<AccountSummary>` has the same pagination shape and empty-page behavior as CU-05. Totals include only matching, readable accounts. AC-04 also requires access to the named customer and returns only currently linked accounts. Its `customerOwnershipType` is the requested customer's `Primary`, `Joint` or `Authorized` relationship. AC-03 returns null for that field. Both routes include the current account version and omit balances, transaction limits and other owner IDs. AC-04 uses the existing 404 behavior for a missing or resource-denied customer and Entra's existing 403 allowlist behavior. Failure to contact Customers can return 503. Successful directory responses use `Cache-Control: no-store`.

| ID | Service | Method | Gateway route | Policy | Request | Response | Success | Frontend usage |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| ID-01 | identity | GET | `/identity/antiforgery` | public | - | requestToken, headerName | 200 | Load CSRF |
| ID-02 | identity | GET | `/connect/authorize` | public | - | OAuth redirect or challenge | 302 | Authorize PKCE |
| ID-03 | identity | POST | `/identity/register` | public | RegisterCommand | - | 202 | Register |
| ID-04 | identity | POST | `/identity/login` | public | LoginCommand | - | 204 | Sign in |
| ID-05 | identity | POST | `/identity/confirm-email` | public | ConfirmEmailCommand | - | 204 | Confirm email |
| ID-06 | identity | POST | `/identity/forgot-password` | public | ForgotPasswordCommand | - | 202 | Request reset |
| ID-07 | identity | POST | `/identity/reset-password` | public | ResetPasswordCommand | - | 204 | Reset password |
| ID-08 | identity | POST | `/connect/token` | public | OAuth form | OAuth token response | 200 | Exchange or refresh |
| ID-09 | identity | POST | `/identity/change-password` | auth | ChangePasswordRequest | - | 204 | Change password |
| ID-10 | identity | POST | `/identity/revoke-sessions` | auth | RevokeSessionsRequest | - | 204 | Revoke sessions |
| ID-11 | identity | POST | `/identity/logout` | auth | - | - | 204 | Sign out |
| ID-12 | identity | GET | `/identity/me` | auth | - | UserProfile | 200 | Load profile |
| ID-13 | identity | GET | `/identity/sessions/validate` | auth | - | - | 204 | Infrastructure validation |
| ID-14 | identity | GET | `/.well-known/openid-configuration` | public | - | OIDC discovery | 200 | Protocol metadata |
| ID-15 | identity | GET | `/.well-known/jwks` | public | - | JWK set | 200 | Protocol signing keys |
| CU-01 | customers | POST | `/customers` | O | CreateCustomer | CustomerDetails | 201 | Create customer |
| CU-02 | customers | GET | `/customers/{id:guid}` | R | - | CustomerDetails | 200 | Open customer |
| CU-03 | customers | GET | `/customers/{id:guid}/eligibility` | R | - | CustomerEligibility | 200 | Read eligibility |
| CU-04 | customers | PUT | `/customers/{id:guid}/contact` | O | UpdateCustomerContact | CustomerDetails | 200 | Update contact |
| CU-05 | customers | GET | `/customers` | R | Query parameters | Page<CustomerSummary> | 200 | List and search readable customers |
| AC-01 | accounts | POST | `/accounts` | O | OpenAccount | AccountDetails | 201 | Open account |
| AC-02 | accounts | GET | `/accounts/{id:guid}` | R | - | AccountDetails | 200 | Read account |
| AC-03 | accounts | GET | `/accounts` | R | Query parameters | Page<AccountSummary> | 200 | List and search readable accounts |
| AC-04 | accounts | GET | `/customers/{customerId:guid}/accounts` | R | Query parameters | Page<AccountSummary> | 200 | Browse readable accounts linked to a readable customer |
| TX-01 | transactions | GET | `/accounts/{accountId:guid}/transactions` | R | - | Page<TransactionDetails> | 200 | Browse account transactions |
| TX-02 | transactions | GET | `/transactions/{id:guid}` | R | - | TransactionDetails | 200 | Read transaction |
| TX-03 | transactions | POST | `/simulation/transactions` | S | IngestSimulation | TransactionDetails | 200 / 201 | Simulation tooling only |
| TX-04 | transactions | GET | `/transactions` | R | Transaction directory query | Page<TransactionSummary> | 200 | Browse readable transactions |
| TX-05 | transactions | GET | `/customers/{customerId:guid}/transactions` | R | Transaction directory query | Page<TransactionSummary> | 200 | Browse readable transactions recorded for this customer |
| FR-01 | fraudinvestigation | POST | `/investigations` | O | OpenFraudInvestigation | FraudDetails | 201 | Open investigation |
| FR-02 | fraudinvestigation | GET | `/investigations/{id:guid}` | R | - | FraudDetails | 200 | Read investigation |
| FR-03 | fraudinvestigation | POST | `/investigations/{id:guid}/evidence` | O | AttachFraudEvidence | FraudDetails | 200 | Attach evidence |
| FR-04 | fraudinvestigation | POST | `/investigations/{id:guid}/reviews` | O | RequestFraudReview | FraudDetails | 200 | Request review |
| FR-05 | fraudinvestigation | POST | `/investigations/{id:guid}/decisions` | F | RecordFraudDecision | FraudDetails | 200 | Record human decision |
| FR-06 | fraudinvestigation | GET | `/investigations` | R | Query parameters | Page<FraudInvestigationSummary> | 200 | Browse readable manual and monitored cases |
| FR-07 | fraudinvestigation | GET | `/transactions/{transactionId:guid}/investigations` | R | Query parameters | Page<FraudInvestigationSummary> | 200 | Discover readable cases for a granted transaction |
| CO-01 | compliance | POST | `/compliance-cases` | C | OpenComplianceCase | ComplianceDetails | 201 | Open compliance case |
| CO-02 | compliance | GET | `/compliance-cases/{id:guid}` | C | - | ComplianceDetails | 200 | Read compliance case |
| CO-03 | compliance | GET | `/compliance-cases` | C | Query parameters | Page<ComplianceCaseSummary> | 200 | Browse readable compliance cases |
| CO-04 | compliance | GET | `/customers/{customerId:guid}/compliance-cases` | C | Query parameters | Page<ComplianceCaseSummary> | 200 | Browse readable cases for a granted customer |
| CR-01 | creditassessment | POST | `/credit-applications` | O | SubmitCreditApplication | CreditStatus | 201 | Submit credit application |
| CR-02 | creditassessment | GET | `/credit-applications/{id:guid}/status` | R | - | CreditStatus | 200 | Read credit status |
| CR-03 | creditassessment | GET | `/credit-applications` | R | Query parameters | Page<CreditApplicationSummary> | 200 | Browse readable credit applications |
| CR-04 | creditassessment | GET | `/customers/{customerId:guid}/credit-applications` | R | Query parameters | Page<CreditApplicationSummary> | 200 | Browse readable applications for a granted customer |
| AI-01 | ai | GET | `/api/ai` | public | - | service, status | 200 | Readiness diagnostic |
| AI-02 | ai | POST | `/api/ai/chat` | R | ChatRequest | BankingSupportAnswer | 200 | Send one-shot question |
| AI-03 | ai | POST | `/api/ai/chat/stream` | R | ChatRequest | SSE delta / done / error | 200 | Stream answer |
| AI-04 | ai | POST | `/api/ai/sessions` | R | - | AgentSession | 201 | Start saved session |
| AI-05 | ai | GET | `/api/ai/sessions/{id:guid}` | R | - | AgentSession | 200 | Read saved conversation and retained transcript |
| AI-06 | ai | POST | `/api/ai/sessions/{id:guid}/chat` | R | SessionChatRequest | SessionChatResponse | 200 | Send saved turn |
| AI-07 | ai | GET | `/api/ai/sessions` | R | search, offset, limit | ConversationPage | 200 | List own saved conversations |
| AI-08 | ai | PATCH | `/api/ai/sessions/{id:guid}` | R | RenameConversationRequest | ConversationSummary | 200 | Rename saved conversation |
| AI-09 | ai | DELETE | `/api/ai/sessions/{id:guid}` | R | revision query | - | 204 | Delete saved conversation |
| AW-01 | ai | POST | `/api/fraud-cases/{id:guid}/analyze` | I | - | FraudAnalysisResult | 200 | Run analysis |
| AW-02 | ai | GET | `/api/fraud-cases/{id:guid}/analysis` | I | - | FraudAnalysisResult | 200 | Read analysis |
| AW-03 | ai | POST | `/api/investigations/{id:guid}/start` | I | - | WorkflowStatus | 200 / 202 | Start workflow |
| AW-04 | ai | POST | `/api/investigations/{id:guid}/decision` | I | WorkflowApprovalRequest | WorkflowStatus | 200 | Compatibility decision |
| AW-05 | ai | GET | `/api/investigations/{id:guid}/status` | I | - | WorkflowStatus | 200 | Read workflow status |
| AW-06 | ai | GET | `/api/investigations/{id:guid}/report` | I | - | WorkflowReport | 200 | Read report |
| AW-07 | ai | GET | `/api/approvals/pending` | I | - | ApprovalRequestView array | 200 | Browse pending approvals |
| AW-08 | ai | GET | `/api/approvals/{id:guid}` | I | - | ApprovalRequestView | 200 | Read approval |
| AW-09 | ai | POST | `/api/approvals/{id:guid}/approve` | I | ApprovalDecisionRequest | WorkflowStatus | 200 | Approve AI report |
| AW-10 | ai | POST | `/api/approvals/{id:guid}/reject` | I | ApprovalDecisionRequest | WorkflowStatus | 200 | Reject AI report |
| AW-11 | ai | POST | `/api/approvals/{id:guid}/request-evidence` | I | ApprovalDecisionRequest | WorkflowStatus | 200 | Request more evidence |
| AW-12 | ai | GET | `/api/ai/workflow-executions` | I | caseId, state, fromUtc, toUtc, offset, limit | WorkflowExecutionPage | 200 | List readable executions |
| AW-13 | ai | GET | `/api/investigations/{id:guid}/executions` | I | state, fromUtc, toUtc, offset, limit | WorkflowExecutionPage | 200 | List case executions |
| AW-14 | ai | GET | `/api/investigations/{id:guid}/executions/{executionId:guid}` | I | - | WorkflowExecutionDetails | 200 | Open a retained execution |
| AW-15 | ai | GET | `/api/investigations/{id:guid}/executions/{executionId:guid}/events` | I | Last-Event-ID header | SSE WorkflowProgressEvent | 200 | Follow or replay execution activity |
| KB-01 | ai | POST | `/api/knowledge/documents` | K | multipart policy upload | KnowledgeUploadResult | 200 / 201 | Index policy |
| KB-02 | ai | GET | `/api/knowledge/documents/{id:guid}/status` | R | - | KnowledgeDocumentStatus | 200 | Read indexing result |
| KB-03 | ai | POST | `/api/knowledge/search` | R | KnowledgeQuery | KnowledgeSearchHit array | 200 | Search policy excerpts |
| KB-04 | ai | POST | `/api/knowledge/ask` | R | KnowledgeQuery | KnowledgeAnswer | 200 | Ask policy question |

| KB-05 | ai | GET | `/api/knowledge/documents` | R | search, classification, lifecycle, indexState, offset, limit, sort | KnowledgeDocumentPage | 200 | Page authorized documents |
| KB-06 | ai | GET | `/api/knowledge/documents/{id:guid}` | R | - | KnowledgeDocumentDetails | 200 | Read metadata, status and history |
| KB-07 | ai | PATCH | `/api/knowledge/documents/{id:guid}/metadata` | K | KnowledgeMetadataRequest | KnowledgeUploadResult | 200 | Publish metadata as a new version |
| KB-08 | ai | PATCH | `/api/knowledge/documents/{id:guid}/lifecycle` | K | KnowledgeLifecycleRequest | KnowledgeDocument | 200 | Deactivate, activate or archive |
| KB-09 | ai | POST | `/api/knowledge/documents/{id:guid}/reindex` | K | revision | KnowledgeUploadResult | 200 | Rebuild index or retry staging |
| KB-10 | ai | DELETE | `/api/knowledge/documents/{id:guid}` | K | revision | - | 204 | Delete after archival retention |
| AI-10 | ai | POST | `/api/ai/copilot/stream` | R plus entity role and grant | CopilotRequest | SSE status, evidence, citation, done | 200 | Scoped advisory assistance |

## Policy catalog and contextual Copilot

- Catalog paging uses zero-based `offset` and `limit` from 1 to 100. The response is `{ items, nextOffset }`. Source and version search is case-insensitive. Sort by `source` or `effectiveDate` descending. Document ID breaks ties. Tenant and ACL filtering precede paging. Unknown or inaccessible document IDs return 404. Deployment-specific Entra policy requirements still apply.
- A `KnowledgeDocument` contains metadata, the optimistic revision, lifecycle, index state, last successful index result when present, archive and deletion-eligibility timestamps, and whether reindexing has source excerpts. Details include accessible history and staged metadata. The compatibility status route returns the last successful index.
- Upload a replacement with multipart `documentId` and `revision`. Metadata writes use `revision`, `version`, `effectiveDate`, `classification` and an `accessPolicies` array. Lifecycle writes use `revision` and `lifecycle`. Reindex and delete take the current `revision` query parameter. Refetch details after a write. Stale revisions and retention violations return 409.
- Copilot accepts `{ entityType, entityId, question }`. Entity types are `Customer`, `Account`, `Transaction`, `FraudInvestigation`, `CreditApplication` and `ComplianceCase`. Fraud, credit and compliance also require their respective reviewer or officer policy. Unauthorized entity references return before streaming. A fraud context also needs an exact transaction read grant to return linked synthetic transaction evidence.
- SSE status frames report evidence and policy stages. Evidence frames contain the authorized transaction reference, amount, currency and timestamp. Citation frames carry validated `KnowledgeCitation` objects. The final `CopilotResult` includes `evidenceStatus`, `policyStatus`, `advisory` and `suggestedQuestions`. `policyStatus` is `supported`, `insufficient_evidence` or `unavailable`. Entity evidence availability is independent of policy evidence. Copilot requests are stateless and advisory.

## Request and response rules

- Transaction directory queries accept `search` (trimmed, up to 100 characters), `accountId`, `customerId`, `type`, `direction`, `status`, `currency`, inclusive `minAmount` and `maxAmount`, and inclusive UTC `fromUtc` and `toUtc`. Search matches the exact UUID (the stored internal transaction reference) or an external reference prefix under the database collation. Amount bounds are nonnegative, ordered, fit SQL decimal(19,4), and apply to stored amounts. Use a currency filter for a single-currency range.
- `pageNumber` defaults to 1 (1–100000) and `pageSize` defaults to 25 (1–100). `sort` supports `date` (default), `amount`, `type`, `direction`, `status`, `currency` and `externalReference`. `descending` defaults to true. Equal sort keys use ascending transaction UUID order in SQL Server. Pages contain `items`, `pageNumber`, `pageSize` and `totalCount`.
- All three routes require exact transaction read grants. TX-01 and TX-05 also require the named parent read grant and intersect any query filters with the route scope. TX-05 uses the customer ID recorded on the transaction. A granted scope with no matching readable rows returns an empty page. Resource-denied parents return 404 in local Identity mode and 403 under the existing Entra allowlist. Successful responses use `Cache-Control: no-store`.
- IDs denote the record named in the route. TX-01 and TX-04–05 use the transaction directory query above. CU-05 and AC-03–04 use the corresponding directory queries above. Pending approvals accept optional UUID `before`, up to 25 permitted entries.
- Authorization request supplies client_id, response_type=code, redirect_uri, scope, state, code_challenge and code_challenge_method=S256. Send token requests as application/x-www-form-urlencoded with grant_type, client_id, code, code_verifier, redirect_uri or refresh_token as appropriate. ID-01, ID-03 and ID-04 require cookie-aware handling. See [security](13-frontend-architecture.md).
- Banking JSON uses camel case and string enum serialization. Use [forms](07-forms-and-validation.md) for constraints and [domain workflows](09-business-workflows.md) for side effects. CU-04 and FR-03–05 require expectedVersion. AW-09–11 require checkpointVersion. Saved chat requires revision. Simulator replay uses the existing source record identity and payload equality. Most other creates have no general idempotency key. Knowledge upload can return changed=false.
- Treat 401 as a failed authentication challenge and 403 as denial. Handle 400 binding/validation, 404 absent or concealed records, 409 state/version conflicts, 413 body limits, 415 unsupported media, 429 throttling and 5xx upstream failures. AI chat additionally maps invalid input to 400, budget to 422, invalid provider output to 502, unavailable to 503 and timeout to 504. Approval expiration can return 410. Gateway-origin errors carry correlationId. Use stable service codes where present and preserve the response status when a body is empty. A malformed route UUID can fail routing before service validation.
- Defaults in [GatewayExtensions](../../src/Gateway/BankSphere.Gateway/GatewayExtensions.cs) are 30 authentication, 120 banking, 30 writes and 20 AI calls per 60 seconds. Logout, change password and revoke use the authentication limiter. Limits and timeouts are configurable. AI stream request timeout is 600s with a 120s downstream activity timeout. Default request caps are 32 KiB Identity, 64 KiB other routes and 2,162,688 bytes for knowledge multipart. Verify effective Kestrel and ingress limits with an actual upload.
- Two local Gateway health endpoints, `/health/live` and `/health/ready`, are operational probes. Development plus EnableApiDescriptions adds GET `/openapi` and eight GET `/openapi/{service}.json` entries forwarded to downstream `/swagger/v1/swagger.json`; all require R. The Gateway index is a route manifest. Availability of each forwarded JSON also depends on downstream Swagger registration and environment.

## Internal endpoints and documentation drift

Keep customer fraud-risk, transaction fraud-history, credit mcp-summary, fraud analysis-evidence, mcp-evidence and analysis-status downstream. Keep MCP, A2A, worker, queue and individual service Swagger URLs out of browser navigation. The Postman direct mode and direct AI URLs in policy examples are diagnostic paths. Policy documentation names compliance-officer for upload; the endpoint group and Gateway also require banking-reader. The compatibility decision uses an execution ID in legacy mode and passes that field to an approval-ID lookup in persistent mode. Use the explicit approval-resource routes for the persistent UI. Both return WorkflowStatus. A BankTransfer transaction type describes a transaction record; production payment initiation is absent from the allowlist.

## Representative wire examples

These shapes are transcribed from DTOs with synthetic values. The [Postman collection](../../postman/BankSphereAI.postman_collection.json) contains parameterized requests and workflow tests. Deployed values and actual response capture depend on local configuration.

```http
GET /accounts/11111111-1111-4111-8111-111111111111/transactions?pageNumber=1&pageSize=25&sort=date&descending=true&status=Booked
```
```json
{"items":[],"pageNumber":1,"pageSize":25,"totalCount":0}
```
```json
{"message":"What can the banking support assistant help with?"}
```
```json
{"answer":"I can help with banking support questions.","requiresHumanSupport":false}
```
```text
event: delta
data: {"text":"I can help"}

event: done
data: {}
```
```json
{"query":"What should an investigator do when source-of-funds evidence is missing?"}
```
```json
{"supported":false,"answer":"The available approved policy evidence does not support an answer.","citations":[]}
```
```json
{"checkpointVersion":2}
```

## Source DTO field reference

Declarations below retain CLR types and names from the source. Use camel case for JSON keys. Nullable types and defaulted values appear as in the declarations.

- [AccountDetails](../../src/Services/Accounts/BankSphere.Accounts.Application/DTOs/AccountDetails.cs) - `Guid Id, string AccountNumber, string? Iban, string? Bic, AccountType Type, AccountStatus Status, string ProductCode, string ProductName, string Currency, Guid PrimaryOwnerId, string BranchId, string Purpose, decimal DailyTransactionLimit, decimal MonthlyTransactionLimit, DateTimeOffset OpenedAtUtc, DateTimeOffset? ActivatedAtUtc, DateTimeOffset? ClosedAtUtc, long Version, IReadOnlyList<OwnerDetails> Owners`
- [AccountSummary](../../src/Services/Accounts/BankSphere.Accounts.Application/DTOs/AccountSummary.cs) - `Guid Id, string AccountNumber, string? Iban, string? Bic, string ProductCode, string ProductName, AccountType Type, string Currency, AccountStatus Status, OwnershipType? CustomerOwnershipType`
- [Address](../../src/BuildingBlocks/BankSphere.SharedKernel/ValueObjects/Address.cs) - `string Street, string City, string? Region, string PostalCode, string Country`
- [AddressDetails](../../src/Services/Customers/BankSphere.Customers.Application/DTOs/AddressDetails.cs) - `string Type, string Street, string City, string? Region, string PostalCode, string Country, DateTimeOffset FromUtc, DateTimeOffset? ToUtc`
- [AgentSession](../../src/AI/BankSphere.AI.Contracts/PersistentStateContracts.cs) - `Guid Id, string AuthorizedUserId, long Revision, DateTimeOffset CreatedAtUtc, DateTimeOffset ExpiresAtUtc, IReadOnlyList<AgentSessionMessage> Messages`
- [AgentSessionMessage](../../src/AI/BankSphere.AI.Contracts/PersistentStateContracts.cs) - `string Role, string Text`
- [ApprovalDecisionRequest](../../src/AI/BankSphere.AI.Contracts/PersistentStateContracts.cs) - `long CheckpointVersion`
- [ApprovalRequestView](../../src/AI/BankSphere.AI.Contracts/PersistentStateContracts.cs) - `Guid Id, Guid InvestigationId, Guid WorkflowId, long CheckpointVersion, InvestigationRoute Route, InvestigationNextStep Recommendation, HumanApprovalStatus Status, DateTimeOffset CreatedAtUtc, DateTimeOffset ExpiresAtUtc, string? DecidedBy, DateTimeOffset? DecidedAtUtc, string? DecisionCorrelationId`
- [AttachFraudEvidence](../../src/Services/FraudInvestigation/BankSphere.FraudInvestigation.Application/Features/AttachFraudEvidence/AttachFraudEvidence.cs) - `string Type, string Source, string Description, string Reference, string Sha256, long ExpectedVersion`
- [BankingSupportAnswer](../../src/AI/BankSphere.AI.Contracts/ChatContracts.cs) - `[property: JsonRequired] string Answer, [property: JsonRequired] bool RequiresHumanSupport`
- [ChangePasswordRequest](../../src/Services/Identity/BankSphere.Identity.Api/Contracts/Requests/ChangePasswordRequest.cs) - `string CurrentPassword, string NewPassword`
- [ChatError](../../src/AI/BankSphere.AI.Contracts/ChatContracts.cs) - `string Code, string CorrelationId`
- [ChatRequest](../../src/AI/BankSphere.AI.Contracts/ChatContracts.cs) - `string? Message`
- [ChatStreamDelta](../../src/AI/BankSphere.AI.Contracts/ChatContracts.cs) - `string Text`
- [ComplianceDetails](../../src/Services/Compliance/BankSphere.Compliance.Application/DTOs/ComplianceDetails.cs) - `Guid Id, string CaseNumber, Guid CustomerId, ComplianceCaseType Type, ComplianceStatus Status, RiskClassification Risk, string Jurisdiction, string Reason, DateTimeOffset DueAtUtc, string? Decision, string? Rationale, long Version`
- [ConfirmEmailCommand](../../src/Services/Identity/BankSphere.Identity.Application/Features/ConfirmEmail/ConfirmEmailCommand.cs) - `string Email, string Token`
- [ContactDetails](../../src/Services/Customers/BankSphere.Customers.Application/DTOs/ContactDetails.cs) - `string Type, string Value, bool Verified`
- [CorporateProfile](../../src/Services/Customers/BankSphere.Customers.Domain/Aggregates/Customer/CorporateProfile.cs) - `string RegisteredBusinessName, string RegistrationNumber, DateOnly IncorporationDate, string Industry, string LegalForm, string RegistrationCountry`
- [CreateCustomer](../../src/Services/Customers/BankSphere.Customers.Application/Features/CreateCustomer/CreateCustomer.cs) - `CustomerType Type, CustomerSegment Segment, IndividualProfile? Individual, CorporateProfile? Corporate, FinancialProfile Financial, Address Residence, string Email, string? Phone, string OnboardingChannel, string PreferredLanguage, string PreferredCommunicationChannel, IReadOnlyList<string> TaxResidencyCountries, IReadOnlyList<string>? AdditionalNationalities`
- [CreditStatus](../../src/Services/CreditAssessment/BankSphere.CreditAssessment.Application/DTOs/CreditStatus.cs) - `Guid Id, string ApplicationNumber, Guid CustomerId, CreditApplicationStatus Status, string ProductId, string Purpose, decimal RequestedAmount, string Currency, int TermMonths, DateTimeOffset? SubmittedAtUtc, DateTimeOffset? ReviewedAtUtc, string? AssignedOfficer, long Version`
- [CustomerDetails](../../src/Services/Customers/BankSphere.Customers.Application/DTOs/CustomerDetails.cs) - `Guid Id, string CustomerNumber, CustomerType Type, CustomerStatus Status, CustomerSegment Segment, IndividualProfile? Individual, CorporateProfile? Corporate, FinancialProfile Financial, KycStatus KycStatus, string OnboardingChannel, string Language, string CommunicationChannel, DateTimeOffset CreatedAtUtc, long Version, IReadOnlyList<ContactDetails> Contacts, IReadOnlyList<AddressDetails> Addresses, IReadOnlyList<DocumentDetails> Documents, IReadOnlyList<string> TaxResidencyCountries, IReadOnlyList<string> AdditionalNationalities`
- [CustomerEligibility](../../src/Services/Customers/BankSphere.Customers.Application/Features/GetCustomerEligibility/CustomerEligibility.cs) - `Guid Id, bool Exists, bool Eligible, long Version`
- [CustomerSummary](../../src/Services/Customers/BankSphere.Customers.Application/DTOs/CustomerSummary.cs) - `Guid Id, string CustomerNumber, string DisplayName, CustomerType Type, CustomerSegment Segment, CustomerStatus Status, KycStatus KycStatus`
- [DebtInput](../../src/Services/CreditAssessment/BankSphere.CreditAssessment.Application/Features/SubmitCreditApplication/DebtInput.cs) - `string LenderReference, decimal OutstandingAmount, decimal MonthlyPayment`
- [DocumentDetails](../../src/Services/Customers/BankSphere.Customers.Application/DTOs/DocumentDetails.cs) - `Guid Id, string Type, string Country, DateOnly IssueDate, DateOnly ExpiryDate, bool Verified`
- [DocumentInput](../../src/Services/CreditAssessment/BankSphere.CreditAssessment.Application/Features/SubmitCreditApplication/DocumentInput.cs) - `string Type, string ProtectedReference`
- [EvidenceDetails](../../src/Services/FraudInvestigation/BankSphere.FraudInvestigation.Application/DTOs/EvidenceDetails.cs) - `Guid Id, string Type, string Source, string Description, string Reference, string IntegrityHash, DateTimeOffset CollectedAtUtc`
- [FinancialProfile](../../src/Services/Customers/BankSphere.Customers.Domain/Aggregates/Customer/FinancialProfile.cs) - `string Occupation, EmploymentStatus EmploymentStatus, string? EmployerName, string? Industry, string AnnualIncomeRange, string SourceOfFunds, string SourceOfWealth, string ExpectedAccountActivity`
- [ForgotPasswordCommand](../../src/Services/Identity/BankSphere.Identity.Application/Features/ForgotPassword/ForgotPasswordCommand.cs) - `string Email`
- [FraudAnalysisResult](../../src/AI/BankSphere.AI.Contracts/FraudAnalysisResult.cs) - `Guid CaseId, FraudRiskLevel RiskLevel, IReadOnlyList<FraudFinding> Findings, IReadOnlyList<Guid> EvidenceIds, FraudRecommendation Recommendation, bool RequiresHumanApproval, string ModelVersion, DateTimeOffset AnalyzedAtUtc, string PolicyVersion, long CaseVersion, IReadOnlyList<FraudEvidenceReference> Evidence`
- [FraudDetails](../../src/Services/FraudInvestigation/BankSphere.FraudInvestigation.Application/DTOs/FraudDetails.cs) - `Guid Id, string CaseNumber, Guid CustomerId, Guid AccountId, Guid TransactionId, string CaseType, string Category, InvestigationStatus Status, bool IsActive, FraudSeverity Severity, int Priority, decimal RiskScore, string RiskLevel, string Description, decimal SuspectedAmount, decimal Exposure, string Currency, string ReportedBy, DateTimeOffset ReviewDueAtUtc, DateTimeOffset CreatedAtUtc, long Version, IReadOnlyList<ReviewDetails> HumanReviews, IReadOnlyList<EvidenceDetails> Evidence`
- [FraudEvidenceReference](../../src/AI/BankSphere.AI.Contracts/FraudEvidenceReference.cs) - `Guid Id, FraudEvidenceKind Kind`
- [IncomeInput](../../src/Services/CreditAssessment/BankSphere.CreditAssessment.Application/Features/SubmitCreditApplication/IncomeInput.cs) - `string Type, decimal MonthlyAmount, string EvidenceReference`
- [IndividualProfile](../../src/Services/Customers/BankSphere.Customers.Domain/Aggregates/Customer/IndividualProfile.cs) - `string LegalFirstName, string LegalLastName, string? PreferredName, DateOnly DateOfBirth, string PlaceOfBirth, string CountryOfBirth, string Nationality`
- [IngestSimulation](../../src/Services/Transactions/BankSphere.Transactions.Application/Features/IngestSimulation/IngestSimulation.cs) - `SimulatorRecord Record, IReadOnlyList<TransactionRiskSignal> RiskSignals, IReadOnlyList<TransactionMetadata> Metadata, IReadOnlyList<TransactionEnrichment> Enrichments`
- [InvestigationStageResult](../../src/AI/BankSphere.AI.Contracts/WorkflowResult.cs) - `InvestigationStage Stage, InvestigationConclusion Conclusion, IReadOnlyList<Guid> EvidenceIds, string ModelVersion, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ComplianceAssessment? RemoteCompliance = null`
- [KnowledgeAnswer](../../src/AI/BankSphere.AI.Contracts/KnowledgeContracts.cs) - `bool Supported, string Answer, IReadOnlyList<KnowledgeCitation> Citations`
- [KnowledgeCitation](../../src/AI/BankSphere.AI.Contracts/KnowledgeContracts.cs) - `Guid ChunkId, Guid DocumentId, string Source, string Version, string Location, string Quote`
- [KnowledgeDocumentStatus](../../src/AI/BankSphere.AI.Contracts/KnowledgeContracts.cs) - `KnowledgeMetadata Metadata, string ContentHash, int ChunkCount, DateTimeOffset IndexedAtUtc`
- [KnowledgeMetadata](../../src/AI/BankSphere.AI.Contracts/KnowledgeContracts.cs) - `Guid DocumentId, string Source, string Version, DateOnly EffectiveDate, KnowledgeClassification Classification, IReadOnlyList<string> AccessPolicies`
- [KnowledgeQuery](../../src/AI/BankSphere.AI.Contracts/KnowledgeContracts.cs) - `string? Query, Guid? DocumentId = null, KnowledgeClassification? Classification = null`
- [KnowledgeSearchHit](../../src/AI/BankSphere.AI.Contracts/KnowledgeContracts.cs) - `Guid ChunkId, KnowledgeMetadata Metadata, string Location, string Text`
- [KnowledgeUploadResult](../../src/AI/BankSphere.AI.Contracts/KnowledgeContracts.cs) - `KnowledgeDocumentStatus Document, bool Changed`
- [LoginCommand](../../src/Services/Identity/BankSphere.Identity.Application/Features/Login/LoginCommand.cs) - `string Email, string Password, string? AuthenticatorCode = null`
- [ObligationInput](../../src/Services/CreditAssessment/BankSphere.CreditAssessment.Application/Features/SubmitCreditApplication/ObligationInput.cs) - `string Type, decimal MonthlyAmount`
- [OpenAccount](../../src/Services/Accounts/BankSphere.Accounts.Application/Features/OpenAccount/OpenAccount.cs) - `Guid CustomerId, AccountType Type, string ProductCode, string ProductName, string Currency, string BranchId, string Purpose, decimal DailyTransactionLimit, decimal MonthlyTransactionLimit`
- [OpenComplianceCase](../../src/Services/Compliance/BankSphere.Compliance.Application/Features/OpenComplianceCase/OpenComplianceCase.cs) - `Guid CustomerId, ComplianceCaseType Type, string Jurisdiction, string Reason, string ScreeningSource, DateTimeOffset DueAtUtc`
- [OpenFraudInvestigation](../../src/Services/FraudInvestigation/BankSphere.FraudInvestigation.Application/Features/OpenFraudInvestigation/OpenFraudInvestigation.cs) - `Guid TransactionId, string CaseType, string Category, FraudSeverity Severity, int Priority, string DetectionSource, DateTimeOffset DetectedAtUtc, decimal RiskScore, string RiskLevel, string Description, decimal SuspectedFraudAmount, decimal EstimatedFinancialExposure, DateTimeOffset ReviewDueAtUtc`
- [OwnerDetails](../../src/Services/Accounts/BankSphere.Accounts.Application/DTOs/OwnerDetails.cs) - `Guid CustomerId, OwnershipType Type, DateTimeOffset FromUtc, DateTimeOffset? ToUtc`
- [Page](../../src/BuildingBlocks/BankSphere.SharedKernel/Pagination/Page.cs) - `IReadOnlyList<T> Items, int PageNumber, int PageSize, int TotalCount`
- [RecordFraudDecision](../../src/Services/FraudInvestigation/BankSphere.FraudInvestigation.Application/Features/RecordFraudDecision/RecordFraudDecision.cs) - `FraudDecisionClassification Classification, string Rationale, string EvidenceReference, long ExpectedVersion`
- [RegisterCommand](../../src/Services/Identity/BankSphere.Identity.Application/Features/Register/RegisterCommand.cs) - `string Email, string Password, string DisplayName`
- [RequestFraudReview](../../src/Services/FraudInvestigation/BankSphere.FraudInvestigation.Application/Features/RequestFraudReview/RequestFraudReview.cs) - `string Reviewer, string Reason, long ExpectedVersion`
- [ResetPasswordCommand](../../src/Services/Identity/BankSphere.Identity.Application/Features/ResetPassword/ResetPasswordCommand.cs) - `string Email, string Token, string NewPassword`
- [ReviewDetails](../../src/Services/FraudInvestigation/BankSphere.FraudInvestigation.Application/DTOs/ReviewDetails.cs) - `Guid Id, string Reviewer, string Reason, DateTimeOffset RequestedAtUtc, string? Decision, DateTimeOffset? DecidedAtUtc`
- [RevokeSessionsRequest](../../src/Services/Identity/BankSphere.Identity.Api/Contracts/Requests/RevokeSessionsRequest.cs) - `string? SessionId = null`
- [SessionChatRequest](../../src/AI/BankSphere.AI.Contracts/PersistentStateContracts.cs) - `string? Message, long Revision`
- [SessionChatResponse](../../src/AI/BankSphere.AI.Contracts/PersistentStateContracts.cs) - `BankingSupportAnswer Answer, long Revision`
- [SimulatorRecord](../../src/Services/Transactions/BankSphere.Transactions.Domain/Aggregates/BankingTransaction/SimulatorRecord.cs) - `string Source, string ExternalReference, Guid AccountId, Guid CustomerId, TransactionType Type, TransactionStatus Status, TransactionDirection Direction, Money Amount, Money OriginalAmount, string? ExchangeRateReference, DateTimeOffset TransactionDateUtc, DateTimeOffset? BookingDateUtc, DateOnly ValueDate, MerchantDetails? Merchant, CounterpartyDetails? Counterparty, PaymentInstrumentReference Instrument, string PaymentChannel, string PaymentMethod, string PaymentScheme, string Description, string? RemittanceInformation, string? TerminalId, string? DeviceReference, string? IpAddressReference, string? GeoLocationReference, string InitiationChannel, string SimulatorBatchId, string SimulationScenarioId`
- [SubmitCreditApplication](../../src/Services/CreditAssessment/BankSphere.CreditAssessment.Application/Features/SubmitCreditApplication/SubmitCreditApplication.cs) - `Guid CustomerId, string LoanProductId, string LoanPurpose, decimal RequestedAmount, string Currency, int TermMonths, string EmploymentType, decimal MonthlyIncome, decimal MonthlyExpenses, decimal MonthlyDebtPayments, decimal HousingExpenses, string SubmissionChannel, IReadOnlyList<IncomeInput> IncomeSources, IReadOnlyList<DebtInput> ExistingDebts, IReadOnlyList<ObligationInput> Obligations, IReadOnlyList<DocumentInput> Documents`
- [TransactionSummary](../../src/Services/Transactions/BankSphere.Transactions.Application/DTOs/TransactionSummary.cs) - `Guid Id, Guid AccountId, Guid CustomerId, string ExternalReference, TransactionType Type, TransactionDirection Direction, decimal Amount, string Currency, TransactionStatus Status, DateTimeOffset TransactionDateUtc`
- [TransactionDetails](../../src/Services/Transactions/BankSphere.Transactions.Application/DTOs/TransactionDetails.cs) - `Guid Id, Guid AccountId, Guid CustomerId, string ExternalReference, TransactionType Type, TransactionStatus Status, TransactionDirection Direction, decimal Amount, string Currency, DateTimeOffset TransactionDateUtc, string Source, string SimulatorBatchId, string SimulationScenarioId, bool IsSynthetic`
- [TransactionRiskSignal](../../src/Services/Transactions/BankSphere.Transactions.Domain/Aggregates/BankingTransaction/TransactionRiskSignal.cs) - `Guid Id, string Code, string Severity, string EvidenceReference, DateTimeOffset DetectedAtUtc`
- [UpdateCustomerContact](../../src/Services/Customers/BankSphere.Customers.Application/Features/UpdateCustomerContact/UpdateCustomerContact.cs) - `string Email, string? Phone, long ExpectedVersion`
- [UserProfile](../../src/Services/Identity/BankSphere.Identity.Application/DTOs/UserProfile.cs) - `Guid Id, string Email, string DisplayName, Guid? CustomerId, IReadOnlyList<string> Roles, IReadOnlyList<string> Permissions`
- [WorkflowApprovalRequest](../../src/AI/BankSphere.AI.Contracts/WorkflowResult.cs) - `Guid ExecutionId, long Revision, bool? Approve`
- [WorkflowReport](../../src/AI/BankSphere.AI.Contracts/WorkflowResult.cs) - `WorkflowState State, WorkflowResult Report`
- [WorkflowResult](../../src/AI/BankSphere.AI.Contracts/WorkflowResult.cs) - `Guid ExecutionId, Guid CaseId, long CaseVersion, InvestigationRoute Route, InvestigationNextStep NextStep, string PolicyVersion, FraudAnalysisDraft? PolicyAssessment, IReadOnlyList<EvidenceBranch> UnavailableSources, IReadOnlyList<InvestigationStageResult> Stages, DateTimeOffset DraftedAtUtc`
- [WorkflowStatus](../../src/AI/BankSphere.AI.Contracts/WorkflowResult.cs) - `Guid ExecutionId, Guid CaseId, WorkflowState State, long Revision, InvestigationRoute? Route, string? Failure, DateTimeOffset UpdatedAtUtc, string? CurrentStep = null`

## Postman request coverage

The index identifies checked-in examples, including negative requests. Collection assertions are supplementary; Newman was not executed in this analysis.

| API | Collection request examples |
| --- | --- |
| ID-01 | Get antiforgery token; Authentication limit rejects further requests |
| ID-02 | Reject authorization without a client; Authorize with PKCE S256; Authorize with a reduced scope |
| ID-03 | Reject registration without antiforgery header; Register a disposable user |
| ID-04 | Reject sign-in without antiforgery header; Sign in with the Identity cookie |
| ID-05 | Reject malformed email confirmation; Confirm email with the delivered token |
| ID-06 | Forgot-password response for an unknown address; Request a password reset for the disposable user |
| ID-07 | Reject malformed password reset; Reset password with the delivered token |
| ID-08 | Reject password grant; Exchange authorization code; Rotate refresh token |
| ID-09 | Change password without a token; Change the authenticated test password |
| ID-10 | Revoke sessions without a token; Revoke authenticated test sessions |
| ID-11 | Logout without a token; Log out the current test session |
| ID-12 | Profile without a bearer token; Get authenticated profile; Protected read challenges anonymous clients |
| ID-13 | Session validation without a bearer token; Validate current bearer session |
| ID-14 | OpenID discovery |
| ID-15 | Public signing keys |
| CU-01 | Create customer without a token; Create a synthetic customer; Reject empty tax residency |
| CU-02 | Read customer without a token; Reject authenticated caller without banking scope; Read captured customer |
| CU-03 | Customer eligibility without a token; Read customer eligibility |
| CU-04 | Update contact without a token; Update generated customer contact; Reject stale contact update |
| CU-05 | Browse readable customers; Search and filter readable customers |
| AC-01 | Open account without a token; Open a synthetic current account; Reject unknown customer when opening an account |
| AC-02 | Account without a token; Read captured account; Read seeded account |
| AC-03 | Browse readable accounts |
| AC-04 | Browse readable accounts for the seeded customer |
| TX-01 | Account history without a token; Filter and sort account transactions; Reject an oversized transaction page |
| TX-02 | Transaction without a token; Read captured transaction; Read seeded transaction |
| TX-03 | Ingest transaction without a token; Ingest a booked synthetic transaction; Replay identical ingestion |
| TX-04–05 | Search readable transactions by ID; List readable transactions for the seeded customer |
| FR-01 | Open investigation without a token; Open manual investigation; Reject duplicate active investigation |
| FR-02 | Investigation without a token; Read captured investigation; Poll known monitored investigation |
| FR-06–07 | Search a readable fraud case by UUID; Find an approved monitored case for its transaction |
| FR-03 | Attach evidence without a token; Attach synthetic evidence |
| FR-04 | Request a review without a token; Request human review; Assign review to a different subject |
| FR-05 | Record a decision without a token; Record human decision; Reject a decision by the unassigned reviewer |
| CO-01 | Open compliance case without a token; Open synthetic compliance review |
| CO-02 | Compliance case without a token; Read captured compliance review |
| CR-01 | Submit credit application without a token; Submit synthetic credit application; Reject inconsistent declared income |
| CO-03 | Search a readable compliance case by UUID |
| CO-04 | Find a readable compliance case in customer history |
| CR-02 | Credit application without a token; Read captured credit application status |
| CR-03 and CR-04 | Search a readable credit application by UUID; Find a readable credit application in customer history |
| AI-01 | AI service status; AI diagnostic rewrite |
| AI-02 | Banking chat |
| AI-03 | Banking chat SSE |
| AI-04 | Create chat session |
| AI-05 | Read chat session |
| AI-06 | Chat in session |
| AI-07 through AI-09 | List saved conversations, Rename saved conversation, Delete saved conversation |
| AW-12 through AW-15 | List authorized workflow executions, List investigation executions, Read investigation execution, Stream workflow progress |
| AW-01 | No matching template located |
| AW-02 | No matching template located |
| AW-03 | Start investigation workflow |
| AW-04 | No matching template located |
| AW-05 | Read investigation workflow status |
| AW-06 | No matching template located |
| AW-07 | List pending approvals |
| AW-08 | No matching template located |
| AW-09 | No matching template located |
| AW-10 | No matching template located |
| AW-11 | No matching template located |
| KB-01 | No matching template located |
| KB-02 | No matching template located |
| KB-03 | Search policy knowledge |
| KB-04 | No matching template located |

### Selected checked-in JSON templates

Double-braced values below are Postman substitutions. The collection contains additional requests, variables and response assertions.

**Create a synthetic customer**

```json
{
  "type": "Individual",
  "segment": "Retail",
  "individual": {
    "legalFirstName": "Camille",
    "legalLastName": "Martin",
    "preferredName": "Camille",
    "dateOfBirth": "1988-06-14",
    "placeOfBirth": "Lyon",
    "countryOfBirth": "FR",
    "nationality": "FR"
  },
  "financial": {
    "occupation": "Project coordinator",
    "employmentStatus": "Employed",
    "employerName": "Example Services",
    "industry": "Professional services",
    "annualIncomeRange": "EUR 45000–60000",
    "sourceOfFunds": "Salary",
    "sourceOfWealth": "Employment income",
    "expectedAccountActivity": "Monthly salary and household payments"
  },
  "residence": {
    "street": "10 rue Exemple",
    "city": "Lyon",
    "region": "Auvergne-Rhône-Alpes",
    "postalCode": "69002",
    "country": "FR"
  },
  "email": "banksphere+{{runId}}@example.test",
  "onboardingChannel": "Online",
  "preferredLanguage": "fr",
  "preferredCommunicationChannel": "email",
  "taxResidencyCountries": [
    "FR"
  ],
  "additionalNationalities": []
}
```

**Open a synthetic current account**

```json
{
  "customerId": "{{customerId}}",
  "type": "Current",
  "productCode": "DEMO-CURRENT",
  "productName": "Synthetic Current",
  "currency": "EUR",
  "branchId": "DEMO",
  "purpose": "Household payments",
  "dailyTransactionLimit": 15000,
  "monthlyTransactionLimit": 50000
}
```

**Open manual investigation**

```json
{
  "transactionId": "{{transactionId}}",
  "caseType": "Manual review",
  "category": "{{fraudCategory}}",
  "severity": "High",
  "priority": 2,
  "detectionSource": "Postman fixture",
  "detectedAtUtc": "{{fraudDetectedAt}}",
  "riskScore": 82,
  "riskLevel": "High",
  "description": "Investigate evidence for a synthetic banking anomaly.",
  "suspectedFraudAmount": 200,
  "estimatedFinancialExposure": 200,
  "reviewDueAtUtc": "{{fraudReviewDueAt}}"
}
```

**Submit synthetic credit application**

```json
{
  "customerId": "{{customerId}}",
  "loanProductId": "DEMO-PERSONAL-LOAN",
  "loanPurpose": "Home improvement",
  "requestedAmount": 8000,
  "currency": "EUR",
  "termMonths": 36,
  "employmentType": "Employed",
  "monthlyIncome": 4200,
  "monthlyExpenses": 1250,
  "monthlyDebtPayments": 160,
  "housingExpenses": 850,
  "submissionChannel": "Online",
  "incomeSources": [
    {
      "type": "Employment",
      "monthlyAmount": 4200,
      "evidenceReference": "synthetic:payslip-01"
    }
  ],
  "existingDebts": [
    {
      "lenderReference": "synthetic:lender-01",
      "outstandingAmount": 3200,
      "monthlyPayment": 160
    }
  ],
  "obligations": [
    {
      "type": "Utilities",
      "monthlyAmount": 140
    }
  ],
  "documents": [
    {
      "type": "Payslip",
      "protectedReference": "synthetic:payslip-01"
    }
  ]
}
```

**Banking chat**

```json
{"message": "{{aiMessage}}"}
```


## Endpoint-specific failure and effect reference

| Operation | Decisions that affect the client | Primary source |
| --- | --- | --- |
| ID-02, ID-08 | OAuth errors use protocol representations. A missing cookie can yield login_required. Invalid or reused grants cannot be retried with the same proof. Successful refresh rotates credentials. | AuthorizeEndpoint, TokenEndpoint, TokenRedemptionLockMiddleware |
| ID-03?07 | Register/login reject invalid CSRF; invalid confirmation/reset proof and invalid credentials are service outcomes. Registration and forgot-password acceptance are asynchronous from the user's perspective. | IdentityEndpointHelpers and Identity Application feature handlers |
| ID-09?13 | Password change/revocation may invalidate the current session. Logout revokes session and signs out the application cookie. Session validation returns no body. | ChangePasswordCommandHandler, RevokeSessionsCommandHandler, LogoutEndpoint, ValidateSessionEndpoint |
| CU-01 | Requires at least one tax residence and a valid customer profile; use returned customer ID. CustomerCreated is a domain event. | CreateCustomerHandler, Customer |
| CU-02?04 | Detail 404 on missing customer; eligibility can report exists=false. Contact changes can fail with optimistic conflict. | GetCustomerByIdHandler, GetCustomerEligibilityHandler, UpdateCustomerContactHandler |
| AC-01?02 | Unknown customer/account can produce 404, customer dependency failure 503 and invalid limits 400. Open stores an account and returns its ID. | OpenAccountHandler, GetAccountByIdHandler, BankAccount |
| TX-01–05 | Invalid page, sort, dates or input produce validation failure; missing transaction can produce 404. Identical simulation replay returns 200 and conflicting content returns 409; accepted new ingest emits TransactionCreated.v1. | ListTransactionsHandler, GetTransactionByIdHandler, IngestSimulationHandler |
| FR-01?02 | Transaction facts supply customer, account and currency; missing facts or case can produce 404. Invalid amount, duplicate active investigation and dependency failures have distinct recovery. | OpenFraudInvestigationHandler, GetFraudInvestigationHandler |
| FR-03?05 | Invalid hash/evidence is validation failure, stale or inactive state can produce 409 and an unassigned decision returns 403. Review request raises HumanReviewRequested. | FraudEvidenceHandler, RequestFraudReviewHandler, RecordFraudDecisionHandler, FraudCase |
| CO-01?02 | Case creation validates jurisdiction and due date; unknown case returns 404. | OpenComplianceCaseHandler, GetComplianceCaseHandler, ComplianceCase |
| CR-01?02 | Submission requires customer existence, matching totals and required supporting lines. Unknown application returns 404. Submission raises CreditApplicationSubmitted. | SubmitCreditApplicationHandler, GetCreditApplicationStatusHandler, CreditApplication |
| AI-02?06 | A streaming response switches from HTTP problem before start to SSE error after start. Saved mode can return concealed missing/expired session, stale revision or storage unavailable. | ChatEndpoints, PersistentStateEndpoints, AgentSessionService |
| AW-01?02 | Bad or unavailable source evidence is an analysis failure; missing saved analysis returns 404. | FraudAnalysisEndpoints, FraudInvestigationService |
| AW-03?06 | Invalid case or unavailable report can fail before presentation; a 200 workflow status can carry Failed. Status and report use case authorization independently. | InvestigationWorkflowEndpoints, FraudInvestigationWorkflow |
| AW-07?11 | Approval access requires interactive subject and case rights. On decision, expire with 410 or compete with 409. Same actor/same decision can replay an already committed transition. | PersistentStateEndpoints, HumanApprovalService |
| KB-01?04 | Upload can return 413 or 415; tenant/ACL can deny access or conceal a document. Retrieval can return an empty array and grounded ask can return supported=false. | KnowledgeEndpoints, PolicyIngestion, PolicyRetrieval, GroundedPolicyAnswer |

The shared banking middleware maps BusinessException validation, not found, conflict and forbidden to 400/404/409/403. HTTP dependencies map to 503 and unexpected failures to 500. [BankingApi](../../orchestration/BankSphere.ServiceDefaults/BankingApi.cs)

### Fraud investigation directory (FR-06 and FR-07)

Both GETs return `items`, `pageNumber`, `pageSize` and `totalCount`. Search matches a case number prefix or an exact case or internal transaction UUID. The transaction route and `transactionId` filter match the primary transaction and stored transaction links. The summary returns the primary transaction ID.

Filters combine with AND. Use `customerId`, `accountId`, `transactionId`, `status`, `severity`, `priority` (1–5), `caseType`, `detectionSource`, `riskLevel`, `assignedInvestigatorId`, or `reviewerId` for the pending review. Use `fromUtc` and `toUtc` for inclusive UTC creation bounds. Text filters are exact after trimming and follow database collation. `search` accepts up to 100 characters and the text filters accept up to 250.

`pageNumber` defaults to 1 (maximum 100000) and `pageSize` defaults to 25 (maximum 100). Sort by `date` (creation, default), `caseNumber`, `status`, `severity`, `priority`, `riskScore` or `reviewDueAtUtc`. `descending` defaults to true. Equal sort values use ascending investigation ID.

Each summary includes `id`, `caseNumber`, `customerId`, `accountId`, `transactionId`, `status`, `severity`, `priority`, `caseType`, `riskScore`, `riskLevel`, `detectionSource`, `createdAtUtc`, `reviewDueAtUtc`, `assignedInvestigatorId`, `assignedTeamId` and `pendingReviewerId`. Assignment fields may be null. Exact case read grants limit rows and totals, and FR-07 also requires an exact transaction read grant. Entra requires a verified delegated fraud reviewer. Responses use `Cache-Control: no-store`.

### Compliance case directory (CO-03 and CO-04)

- `search` accepts a case-number prefix or an exact UUID. The service trims the term and caps it at 100 characters.
- Filters are `customerId`, `type`, `status`, `jurisdiction` (two-letter ISO country code), `risk`, `complianceOfficerId`, `fromUtc`/`toUtc` (opening time) and `dueFromUtc`/`dueToUtc`. UTC boundaries are inclusive.
- `pageNumber` defaults to 1 and ranges from 1 to 100000. `pageSize` defaults to 25 and ranges from 1 to 100. Sort by `date` (opening time), `caseNumber`, `type`, `status`, `jurisdiction`, `risk` or `dueDate`. The default is `date` with `descending=true`. Equal values are ordered by case ID ascending.
- The response is `Page<ComplianceCaseSummary>`. Each item carries `id`, `caseNumber`, `customerId`, `type`, `status`, `jurisdiction`, `risk`, `openedAtUtc`, `dueAtUtc` and nullable `complianceOfficerId`.
- Both routes require C and scope rows and totals to exact case read grants. CO-04 also requires a customer read grant and intersects all filters with the route customer. Local Identity returns 404 for a denied parent grant and the Entra route allowlist returns 403. Successful directory responses use `Cache-Control: no-store`.

### Credit application directory (CR-03 and CR-04)

Both GETs return `items`, `pageNumber`, `pageSize` and `totalCount`. Search matches an application number prefix or an exact application UUID. Use `customerId` for customer UUID filtering. The scoped route intersects this optional filter with its route customer.

Filters combine with AND. Use `status`, `loanProductId`, `loanPurpose`, `assignedCreditOfficerId`, `currency`, `minAmount` and `maxAmount`. Amount bounds are inclusive, nonnegative, and fit decimal(19,4). The range compares stored amounts, so use `currency` to limit the comparison to one currency. Use `fromUtc` and `toUtc` for inclusive UTC submission bounds, which exclude drafts without a submission timestamp. Search accepts up to 100 characters. Text filters match exactly after trimming, follow SQL collation, and accept up to 250 characters.

`pageNumber` defaults to 1 (maximum 100000) and `pageSize` defaults to 25 (maximum 100). Sort by `date` (submission, default), `applicationNumber`, `status`, `loanProductId`, `amount`, `currency` or `termMonths`. `descending` defaults to true. Equal sort values use ascending application ID. Unsubmitted rows sort last by default and first in ascending date order.

Each summary includes `id`, `applicationNumber`, `customerId`, `loanProductId`, `loanPurpose`, `requestedAmount`, `currency`, `termMonths`, `status`, `submittedAtUtc` and `assignedCreditOfficerId`. Submission time and officer ID may be null. The response omits financial inputs, documents, scoring and decision details. Exact application read grants limit all rows and totals, and CR-04 also requires an exact customer read grant. Entra requires a verified delegated credit analyst with the mapped reader and officer roles. Responses use `Cache-Control: no-store`.

### Operational banking workflows (G08, G09 and G10)

Paths below are relative to the Gateway. Each command is a POST with a positive `expectedVersion` from the last read or write. On success the new commands return `{ id, version }`. Refresh the affected detail, list and history reads. Use the existing business error contract, including 409 for a stale version or an invalid transition. Exact write grants are evaluated independently of read grants. The existing fraud evidence, review and decision commands return their full case projection when the caller can also read that case. A write-only caller receives the ID and version.

| API | Path | Policy and grant |
| --- | --- | --- |
| FR-08 read timeline | GET `/investigations/{id}/timeline` | R and case read grant. Entra also requires F. |
| FR-09 to FR-14 | POST under `/investigations/{id}/` using `assignments`, `notes`, `escalation`, `resolution`, `closure`, `reopening` | O and case write grant. FR-05 still uses the assigned F reviewer and a case write grant. |
| CR-05 read full application | GET `/credit-applications/{id}` | Credit-officer and application read grant. CR-02 stays available under its status policy and scope. |
| CR-06 to CR-13 | POST under `/credit-applications/{id}/` using `assessment-start`, `document-requests`, `documents`, `resubmission`, `assessments`, `recommendations`, `reviews`, `decisions` | Exact application write grant. O for document and resubmission actions. Credit-officer for other actions, with assigned actor checks where applicable. |
| CO-02 read full case | GET `/compliance-cases/{id}` | C and case read grant. |
| CO-05 to CO-13 | POST under `/compliance-cases/{id}/` using `review-start`, `evidence-requests`, `screenings`, `kyc-reviews`, `due-diligence`, `documents`, `risk-assessments`, `decisions`, `closure` | C and case write grant. |

FR-08 returns `Page<InvestigationTimelineEntry>` with `id`, `kind`, `atUtc` and event-specific `detail` on each row. Default page number is 1 and page size is 25. Maximums are 1000000 and 100. Sort by UTC descending and ID ascending. Kinds are opened, assignment, note, transition, indicator, evidence, review and decision. The service pages a single authorized case's loaded history. Note visibility is recorded as metadata within the case grant.

CR-05 returns financial inputs, protected document references, policy-calculated DTI and disposable monthly income, risk factors, recommendations, reviews, decisions and status changes. Calculations require `Credit:FinancialCalculation:Version` and an explicit `Credit:FinancialCalculation:IncludeHousing` value. Unconfigured assessment requests return `credit.policy_unavailable` (409). The configured policy emits no credit score. An officer recommendation has no authority to approve or reject an application.

CO-02 includes screening source and records, KYC reviews, diligence, evidence, risk factors, officer, timestamps and review history. Listing retains the summary projection. Screening writes accept results gathered by the officer. Document operations record protected references.

See [forms](07-forms-and-validation.md) for payload fields and [Postman workflows](../../postman/README.md) for request examples.

## Account operations

All routes are Gateway contracts. The balance and history reads require R and an exact account read grant. Lifecycle commands are POSTs and require the indicated policy and an exact account write grant. Entra requires a verified delegated human and the existing tenant checks.

| ID | Gateway route under `/accounts/{id}` | Policy | Command fields other than `expectedVersion` | Rule |
| --- | --- | --- | --- | --- |
| AC-05 | GET `/balance` | R | — | Returns `AccountBalance`. Missing projection returns 404 with `account.balance_unavailable`. |
| AC-06 | GET `/lifecycle-history` | R | — | Returns an array of history entries, oldest first. |
| AC-07 | POST `/activation` | O | — | Pending or Suspended, no active restriction, recent server-provisioned customer and compliance eligibility. |
| AC-08 | POST `/suspension` | O | `reason` | Active to Suspended. |
| AC-09 | POST `/freeze` | C | `reason` | Active or Suspended to Frozen. |
| AC-10 | POST `/unfreeze` | C | `reason` | Frozen to Suspended. |
| AC-11 | POST `/closure` | O | `reason` | Pending, Active or Suspended, with a matching-currency, authoritative zero balance and zero pending amount as of the last five minutes. |
| AC-12 | POST `/restrictions` | C | `reason`, `restrictionType`, optional UTC `expiresAtUtc` | Adds a restriction to an account that can still be edited. |
| AC-13 | POST `/restriction-removal` | C | `reason`, `restrictionId` | Removes an existing unremoved restriction on an editable account. |

`AccountBalance` contains `accountId`, `bookedBalance`, `availableBalance`, `pendingAmount`, `currency`, `asOfUtc`, `source` and `ledgerReference`. The two modeled sources are `AuthoritativeLedger` and `Simulator`. The service returns the stored snapshot as of its recorded timestamp. `AccountDetails.restrictions` contains `id`, `type`, `reason`, `effectiveAtUtc`, `expiresAtUtc` and `removedAtUtc`.

History entries contain `id`, `previousStatus`, `newStatus`, `reason`, `changedBy`, `changedAtUtc`, `action`, `restrictionId` and `version`. Restriction events have unchanged status and an action of `restriction-added` or `restriction-removed`. Historical entries can have null action, restriction ID and version.

`ChangeAccountLifecycle.expectedVersion` must be positive and match the last account read or command receipt. Lifecycle writes return 200 with full `AccountDetails` when R and the exact read grant also apply. Otherwise the response is `AccountLifecycleUpdated` with `id` and `version`. Version conflicts return 409 with `account.version` or `persistence.concurrency`. Conflicts for unmet prerequisites include `account.transition`, `account.restricted`, `account.eligibility` and `account.closure_balance`. Activation evidence is server configuration at `AccountActivationEvidence:{accountId}` with `CustomerId` and `Eligibility` containing `CustomerEligible`, `ComplianceEligible`, `CheckedAtUtc` and `EvidenceReference`. Provision it from approved checks. Closure relies on the persisted ledger projection.

## Service-owned reference data

All endpoints are GET and return 200. Static enums are serialized as the domain member names used by existing forms. The currency and country lists share the validators used on writes. Jurisdiction values are the country codes accepted by the current validation rule.

| Gateway route | Policy | Values |
| --- | --- | --- |
| `/reference-data/customers` | R | Customer types, segments and statuses, KYC and employment statuses, risk levels, countries |
| `/reference-data/accounts` | R | Account types and statuses, ownership types, currencies with fraction digits, account products, branches |
| `/reference-data/transactions` | R | Transaction types, directions, statuses |
| `/reference-data/fraudinvestigation` | O or F | Investigation statuses, severity and decision classifications, fraud categories |
| `/reference-data/creditassessment` | O or credit-officer | Application statuses, recommendations, credit products |
| `/reference-data/compliance` | C | Case types and statuses, risk classifications, jurisdictions, screening types |

Business catalogs return `{ source, values }`. Each value contains `code`, `name`, and optional `type` and `currency`. The owning service binds `BankingCatalogs:AccountProducts`, `Branches`, `FraudCategories` or `CreditProducts` at startup. A configured catalog has source `configured`. Development can return source `synthetic-development` with fixture selections. An unprovisioned deployment returns `unavailable` and an empty array. Existing write contracts, including string validators, still apply.

## Mutation reconciliation

Customer creation, account opening and lifecycle, investigation creation and versioned workflows, credit submission and versioned workflows, and compliance creation and versioned workflows accept `Idempotency-Key`. Generate 16–128 URL-safe characters using letters, digits, hyphens, underscores or periods. A fresh key represents one explicit user intent. On supported calls the service scopes it to the verified subject, Entra tenant when applicable, HTTP operation and route ID or create parent ID. Independent customer creation has no parent.

Same-key submissions with the same bound payload are serialized and return the committed status, body and Location. `Idempotency-Replayed` is `false` on first commit and `true` for a stored result. A different payload in the same scope returns 409 with `idempotency.payload_mismatch`. A lock wait can return 409 with `idempotency.in_progress`. Current route policy and grants are applied before accessing the outcome. A stored response containing data that required a read grant is withheld if read access is lost.

After a timeout, network failure or ambiguous 5xx, retain the original submitted payload and use the same route, method, key and payload with `Idempotency-Reconcile: true`. This lookup cannot perform the mutation. A missing or expired outcome returns 404 with `idempotency.outcome_missing`. Use an authorized record read or escalate if the result remains unclear. Keep stale-version recovery separate by refreshing the record before an explicit new command and key. Never automatically resubmit a mutation.

The default retention is seven days with an hourly bounded cleanup. Configure `MutationRetention:Days` (1–90) and `MutationRetention:CleanupIntervalMinutes` (1–1440) per service. After expiry the server can accept the same key as a new submission, so clients must treat old keys as spent. Unkeyed calls retain their prior behavior. Customer contact, simulator and AI approval contracts retain their existing mechanisms.

## Operations dashboard and monitoring

| Method and route | Response |
| --- | --- |
| GET `/operations/dashboard/{section}` | `DashboardSection` with `readAtUtc`, `window`, `snapshot`, `period`, optional `recent` and `coverage`; see [metrics and chart semantics](11-dashboard-analytics.md) |
| GET `/monitoring/alerts` | `Page<MonitoringAlertDetails>` |
| GET `/monitoring/alerts/{id}` | `MonitoringAlertDetails`, or 404 for an absent or out-of-scope alert |

Alert IDs are detection event IDs. Alert details include customer, account and transaction IDs, UTC detection time, rule, risk score, processing status and authorized investigation references. References include the case ID, UTC creation time and optional case risk level and severity recorded at creation. `Detected` means the detection was observed. `InvestigationCreated` means an authorized creation event was observed for that alert. Until the authorized outcome is observed, display detection alone. A hidden case and an unobserved outcome produce the same alert representation.

Search accepts an alert or transaction UUID or a rule prefix. Filter on `transactionId`, `accountId`, `customerId`, `minRiskScore`, `maxRiskScore`, inclusive `fromUtc` and exclusive `toUtc`. Sort by `date`, `riskScore` or `rule`, with ID as the tie-breaker. Paging uses `pageNumber`, `pageSize` and `descending`. Filter errors return 400, source unavailability returns 503, and these responses are non-cacheable.

Transactions owns the `AddMonitoringProjection` migration. It creates the alert and case-link tables, a transactional inbox, and indexes for alert time, transaction history and case correlation. Dedicated RabbitMQ subscriptions preserve the existing fraud consumer's delivery. Case outcomes can arrive before their detections and become visible once both events are recorded.

## Saved conversations

`ConversationPage` contains `items` and nullable `nextOffset`. Each `ConversationSummary` contains `id`, `title`, `summary`, `revision`, `createdAtUtc`, `lastActivityAtUtc` and `expiresAtUtc`. The summary describes retained messages. `search` matches a literal, case-insensitive title substring up to 120 characters. Both list APIs in this section and the next default to `offset=0&limit=25`, with a maximum limit of 100. Conversation ordering is last activity descending, then ID descending. A successful turn updates last activity. Renames change the revision and preserve the activity timestamp. Lists reflect current data and concurrent changes can shift offset pages.

`GET /api/ai/sessions/{id}` returns the existing `AgentSession` with title, activity and the bounded, redacted user/assistant transcript. PATCH takes `{ "title": "New title", "revision": 2 }`. Titles are trimmed, redacted and bounded to 120 characters. DELETE takes the current revision in the query string and removes the active session immediately. Rename, delete and saved chat check the same revision. A stale revision yields 409. Unknown, expired and foreign sessions yield 404. The original expiry still governs availability. Saved chat returns the structured answer only after committing its turn. The stateless SSE chat path continues to deliver incremental output.

## Investigation execution history

`WorkflowExecutionPage` returns `items` and nullable `nextOffset`. Each `WorkflowExecutionSummary` has `status` (the `WorkflowStatus` contract), `caseVersion`, nullable `startedAtUtc` and nullable `correlationId`. Filter on the current state of each execution and its recorded start in `[fromUtc,toUtc)`. Rows sort by last update descending and execution ID descending. Older checkpoints imported at upgrade can have an unknown start and are omitted by date-bounded queries. The same execution ID can resume after an expired lease. A newer case version can create another execution while preserving the previous record.

`WorkflowExecutionDetails` contains `execution`, validated `stages`, typed `evidence` references, `approvals` and a nullable advisory `report`. References are restricted to currently readable banking records and current case evidence. Policy citations from internal delegation are omitted. Approval detail requires the existing interactive approval case grant. Enhanced compliance execution reads require the compliance policy in addition to the investigator policies and the exact case read grant. An unavailable or inaccessible execution or mismatched case/execution pair returns 404. SQL-unavailable installations return 503.

## Investigation SSE

Use a bearer-authenticated GET and an incremental SSE parser. Run it independently of the start POST. While the start request is pending, discover the execution ID via the case execution list. The event frame uses `id: <sequence>`, `event: <type>` and JSON `data`. The data contains `sequence`, `executionId`, `caseId`, nullable `correlationId`, `occurredAtUtc`, `type`, `state`, nullable `stage`, nullable `tool`, and `terminal`.

| Event types | Meaning |
| --- | --- |
| `workflow.started`, `workflow.resumed` | A new run or recovery attempt acquired a checkpoint lease |
| `stage.started`, `stage.completed` | Evidence collection or a named agent stage began or produced a validated result |
| `tool.started`, `tool.completed` | A scoped banking read was dispatched or returned validated data. Tool names are limited to `read_transaction`, `read_transaction_history` and `read_customer_risk`. A failed read can have only a start event. |
| `evidence.collected` | Evidence gathering returned. Reports may still identify unavailable sources. |
| `approval.required` | The report and approval request were committed together. The execution remains open. |
| `workflow.completed`, `workflow.rejected`, `workflow.evidence_requested`, `workflow.failed`, `workflow.cancelled` | Terminal events for this execution. A request for more evidence requires a newer case version for a new run. |

Persist the last processed ID per execution and send it as `Last-Event-ID` on reconnect. Deduplicate by execution ID and sequence. IDs increase with committed revisions and can contain gaps. SSE comments are connection and heartbeat frames. Reads are bounded to 64 events per batch and connections rotate after about 55 seconds. Closing the GET stops observation only. Cancelling the initiating POST while it is running can cancel the workflow and persist its cancellation under the existing start semantics. Recover with AW-14 after network loss, rotation, or a terminal stream with no replayable events. Legacy records can have no journal. Events carry operation labels and states only. They contain no model prompts, reasoning, credentials, tool inputs or tool outputs.
