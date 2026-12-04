# Requirements traceability

Role codes match [permissions](04-roles-permissions.md). Each row maps one existing operation. The named UI component/action is also the component's visibility predicate. State-specific rules appear in [forms](07-forms-and-validation.md) and [workflows](09-business-workflows.md).

For CU?CR and AW, the role or policy column governs entry. Resource grants govern record reads, writes and linked creation. Match the unavailable state for failed resource checks and missing records. The role and resource checks also apply when entering from a direct link. [Resource authorization](../resource-authorization.md)

| Requirement | Domain | User role/policy | Page | Component and action | Gateway operation | Request | Response | Business rule and acceptance | Status | Gaps |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| ID-01 | identity | public | P01/P03 | Load CSRF | GET `/identity/antiforgery` | - | requestToken, headerName | 200; Preserve session boundary, status and generic messaging | Existing API | G01 |
| ID-02 | identity | public | P01 | Authorize PKCE | GET `/connect/authorize` | - | OAuth redirect or challenge | 302; Preserve session boundary, status and generic messaging | Existing API | G01 |
| ID-03 | identity | public | P03 | Register | POST `/identity/register` | RegisterCommand | - | 202; Preserve session boundary, status and generic messaging | Existing API | G01 |
| ID-04 | identity | public | P01 | Sign in | POST `/identity/login` | LoginCommand | - | 204; Preserve session boundary, status and generic messaging | Existing API | G01 |
| ID-05 | identity | public | P04 | Confirm email | POST `/identity/confirm-email` | ConfirmEmailCommand | - | 204; Preserve session boundary, status and generic messaging | Existing API | G01 |
| ID-06 | identity | public | P05 | Request reset | POST `/identity/forgot-password` | ForgotPasswordCommand | - | 202; Preserve session boundary, status and generic messaging | Existing API | G01 |
| ID-07 | identity | public | P06 | Reset password | POST `/identity/reset-password` | ResetPasswordCommand | - | 204; Preserve session boundary, status and generic messaging | Existing API | G01 |
| ID-08 | identity | public | P02/P01 | Exchange or refresh | POST `/connect/token` | OAuth form | OAuth token response | 200; Preserve session boundary, status and generic messaging | Existing API | G01 |
| ID-09 | identity | auth | P08 | Change password | POST `/identity/change-password` | ChangePasswordRequest | - | 204; Preserve session boundary, status and generic messaging | Existing API | G01 |
| ID-10 | identity | auth | P08 | Revoke sessions | POST `/identity/revoke-sessions` | RevokeSessionsRequest | - | 204; Preserve session boundary, status and generic messaging | Existing API | G01 |
| ID-11 | identity | auth | P08 | Sign out | POST `/identity/logout` | - | - | 204; Preserve session boundary, status and generic messaging | Existing API | G01 |
| ID-12 | identity | auth | P02/P07/P08 | Load profile | GET `/identity/me` | - | UserProfile | 200; Preserve session boundary, status and generic messaging | Existing API | G01 |
| ID-13 | identity | auth | — | Infrastructure validation | GET `/identity/sessions/validate` | - | - | 204; Exercise via protocol, diagnostic or tool test | Outside page workflows | G01 |
| ID-14 | identity | public | — | Protocol metadata | GET `/.well-known/openid-configuration` | - | OIDC discovery | 200; Exercise via protocol, diagnostic or tool test | Outside page workflows | G01 |
| ID-15 | identity | public | — | Protocol signing keys | GET `/.well-known/jwks` | - | JWK set | 200; Exercise via protocol, diagnostic or tool test | Outside page workflows | G01 |
| CU-01 | customers | O | P09 | Create customer | POST `/customers` | CreateCustomer | CustomerDetails | 201; Use actual UUID and version; enforce DTO shape | Existing API | G02 |
| CU-02 | customers | R | P09/P10 | Open customer | GET `/customers/{id:guid}` | - | CustomerDetails | 200; Use actual UUID and version; enforce DTO shape | Existing API | G02 |
| CU-03 | customers | R | P10 | Read eligibility | GET `/customers/{id:guid}/eligibility` | - | CustomerEligibility | 200; Use actual UUID and version; enforce DTO shape | Existing API | G02 |
| CU-04 | customers | O | P10 | Update contact | PUT `/customers/{id:guid}/contact` | UpdateCustomerContact | CustomerDetails | 200; Use actual UUID and version; enforce DTO shape | Existing API | G02 |
| CU-05 | customers | R | P09 | Browse customers and select readable IDs | GET `/customers` | Query parameters | Page<CustomerSummary> | 200 with read-scoped items and total; empty for no matches | Implemented | G07 provisioning |
| AC-01 | accounts | O | P11 | Open account | POST `/accounts` | OpenAccount | AccountDetails | 201; Return saved identity and amount currencies | Existing API | G02/G06 |
| AC-02 | accounts | R | P11/P12 | Read account | GET `/accounts/{id:guid}` | - | AccountDetails | 200; Return saved identity and amount currencies | Existing API | G02/G06 |
| AC-03 | accounts | R | P11 | Browse readable accounts | GET `/accounts` | Query parameters | Page<AccountSummary> | 200 with read-scoped items and total | Implemented | G07 provisioning |
| AC-04 | accounts | R | P10 | Browse a readable customer's accounts | GET `/customers/{customerId:guid}/accounts` | Query parameters | Page<AccountSummary> | 200 with current ownership scope and read-scoped total | Implemented | G07 provisioning |
| TX-01 | transactions | R | P12 | Browse account transactions | GET `/accounts/{accountId:guid}/transactions` | - | Page<TransactionDetails> | 200; Respect account scope, server paging and sort | Existing API | G02/G15 |
| TX-02 | transactions | R | P13 | Read transaction | GET `/transactions/{id:guid}` | - | TransactionDetails | 200; Respect account scope, server paging and sort | Existing API | G02/G15 |
| TX-03 | transactions | S | — | Simulation tooling only | POST `/simulation/transactions` | IngestSimulation | TransactionDetails | 200 / 201; Exercise via protocol, diagnostic or tool test | Outside page workflows | G02/G15 |
| TX-04 | transactions | R | Proposed Transactions directory | Discover readable transactions | GET `/transactions` | Directory query | Page<TransactionSummary> | 200 with exact-grant totals and stable order | SQL and Gateway tests | — |
| TX-05 | transactions | R | P10 | Browse a customer's recorded transactions | GET `/customers/{customerId:guid}/transactions` | Directory query | Page<TransactionSummary> | 200 with exact customer and transaction grants | SQL and Gateway tests | — |
| FR-01 | fraudinvestigation | O | P14 | Open investigation | POST `/investigations` | OpenFraudInvestigation | FraudDetails | 201; Check case state, reviewer and version as applicable | Existing API | G08 |
| FR-02 | fraudinvestigation | R | P14/P15 | Read investigation | GET `/investigations/{id:guid}` | - | FraudDetails | 200; Check case state, reviewer and version as applicable | Existing API | G08 |
| FR-03 | fraudinvestigation | O | P15 | Attach evidence | POST `/investigations/{id:guid}/evidence` | AttachFraudEvidence | FraudDetails | 200; Check case state, reviewer and version as applicable | Existing API | G08 |
| FR-04 | fraudinvestigation | O | P15 | Request review | POST `/investigations/{id:guid}/reviews` | RequestFraudReview | FraudDetails | 200; Check case state, reviewer and version as applicable | Existing API | G08 |
| FR-05 | fraudinvestigation | F | P15 | Record human decision | POST `/investigations/{id:guid}/decisions` | RecordFraudDecision | FraudDetails | 200; Check case state, reviewer and version as applicable | Existing API | G08 |
| FR-06 | fraudinvestigation | R | P14 | Browse granted cases | GET `/investigations` | Search, filters, sort and page | Page<FraudInvestigationSummary> | 200 with exact case read grants | Existing API | G03 |
| FR-07 | fraudinvestigation | R | P13/P14 | Browse cases linked to a transaction | GET `/transactions/{transactionId:guid}/investigations` | Search, filters, sort and page | Page<FraudInvestigationSummary> | 200 with exact case and parent transaction read grants | Existing API | G03 |
| CO-01 | compliance | C | P18 | Open compliance case | POST `/compliance-cases` | OpenComplianceCase | ComplianceDetails | 201; Show persisted case and due date | Existing API | G10 |
| CO-02 | compliance | C | P18/P19 | Read compliance case | GET `/compliance-cases/{id:guid}` | - | ComplianceDetails | 200; Show the full case and review history with an exact case read grant | Existing API | G10 |
| CO-03 | compliance | C | P18 | Browse readable compliance cases | GET `/compliance-cases` | Search, filters, sort and page | Page<ComplianceCaseSummary> | 200 with exact case read grants | Existing API | G02 |
| CO-04 | compliance | C | P10/P18 | Browse a customer's readable compliance cases | GET `/customers/{customerId:guid}/compliance-cases` | Search, filters, sort and page | Page<ComplianceCaseSummary> | 200 with exact case and parent customer read grants | Existing API | G02 |
| CR-01 | creditassessment | O | P16 | Submit credit application | POST `/credit-applications` | SubmitCreditApplication | CreditStatus | 201; Return server-calculated outcome or status only | Existing API | G09 |
| CR-02 | creditassessment | R | P16/P17 | Read credit status | GET `/credit-applications/{id:guid}/status` | - | CreditStatus | 200; Return server-calculated outcome or status only | Existing API | G09 |
| CR-03 | creditassessment | R | P16 | Browse readable credit applications | GET `/credit-applications` | Search, filters, sort and page | Page<CreditApplicationSummary> | 200 with exact application read grants | Existing API | G02 |
| CR-04 | creditassessment | R | P10/P16 | Browse a customer's readable applications | GET `/customers/{customerId:guid}/credit-applications` | Search, filters, sort and page | Page<CreditApplicationSummary> | 200 with exact application and parent customer read grants | Existing API | G02 |
| AI-01 | ai | public | — | Readiness diagnostic | GET `/api/ai` | - | service, status | 200; Exercise via protocol, diagnostic or tool test | Outside page workflows | G11 |
| AI-02 | ai | R | P20 | Send one-shot question | POST `/api/ai/chat` | ChatRequest | BankingSupportAnswer | 200; Use supported stream or session mode and revision | Existing API | G11 |
| AI-03 | ai | R | P20 | Stream answer | POST `/api/ai/chat/stream` | ChatRequest | SSE delta / done / error | 200; Use supported stream or session mode and revision | Existing API | G11 |
| AI-04 | ai | R | P20 | Start saved session | POST `/api/ai/sessions` | - | AgentSession | 201; Use supported stream or session mode and revision | Existing API | G11 |
| AI-05 | ai | R | P20 | Read saved transcript | GET `/api/ai/sessions/{id:guid}` | - | AgentSession | 200; Use supported stream or session mode and revision | Existing API | G11 |
| AI-06 | ai | R | P20 | Send saved turn | POST `/api/ai/sessions/{id:guid}/chat` | SessionChatRequest | SessionChatResponse | 200; Use supported stream or session mode and revision | Existing API | G11 |
| AI-07 | ai | R | P20 | Search own conversations | GET `/api/ai/sessions` | search, offset, limit | ConversationPage | 200; owner-only | Implemented | G11 |
| AI-08 | ai | R | P20 | Rename conversation | PATCH `/api/ai/sessions/{id:guid}` | RenameConversationRequest | ConversationSummary | 200 or 409 on stale revision | Implemented | G11 |
| AI-09 | ai | R | P20 | Delete conversation | DELETE `/api/ai/sessions/{id:guid}` | revision | - | 204 or 409 on stale revision | Implemented | G11 |
| AW-01 | ai | I | P15 | Run analysis | POST `/api/fraud-cases/{id:guid}/analyze` | - | FraudAnalysisResult | 200; Honor scope, checkpoint and human approval state | Existing API | G07/G11 |
| AW-02 | ai | I | P15 | Read analysis | GET `/api/fraud-cases/{id:guid}/analysis` | - | FraudAnalysisResult | 200; Honor scope, checkpoint and human approval state | Existing API | G07/G11 |
| AW-03 | ai | I | P15 | Start workflow | POST `/api/investigations/{id:guid}/start` | - | WorkflowStatus | 200 / 202; Honor scope, checkpoint and human approval state | Existing API | G07/G11 |
| AW-04 | ai | I | — | Compatibility decision | POST `/api/investigations/{id:guid}/decision` | WorkflowApprovalRequest | WorkflowStatus | 200; Exercise via protocol, diagnostic or tool test | Outside page workflows | G07/G11 |
| AW-05 | ai | I | P15 | Read workflow status | GET `/api/investigations/{id:guid}/status` | - | WorkflowStatus | 200; Honor scope, checkpoint and human approval state | Existing API | G07/G11 |
| AW-06 | ai | I | P15 | Read report | GET `/api/investigations/{id:guid}/report` | - | WorkflowReport | 200; Honor scope, checkpoint and human approval state | Existing API | G07/G11 |
| AW-07 | ai | I | P21 | Browse pending approvals | GET `/api/approvals/pending` | - | ApprovalRequestView array | 200; Honor scope, checkpoint and human approval state | Existing API | G07/G11 |
| AW-08 | ai | I | P21 | Read approval | GET `/api/approvals/{id:guid}` | - | ApprovalRequestView | 200; Honor scope, checkpoint and human approval state | Existing API | G07/G11 |
| AW-09 | ai | I | P21 | Approve AI report | POST `/api/approvals/{id:guid}/approve` | ApprovalDecisionRequest | WorkflowStatus | 200; Honor scope, checkpoint and human approval state | Existing API | G07/G11 |
| AW-10 | ai | I | P21 | Reject AI report | POST `/api/approvals/{id:guid}/reject` | ApprovalDecisionRequest | WorkflowStatus | 200; Honor scope, checkpoint and human approval state | Existing API | G07/G11 |
| AW-11 | ai | I | P21 | Request more evidence | POST `/api/approvals/{id:guid}/request-evidence` | ApprovalDecisionRequest | WorkflowStatus | 200; Honor scope, checkpoint and human approval state | Existing API | G07/G11 |
| AW-12 | ai | I | P15 | Find authorized executions | GET `/api/ai/workflow-executions` | case, state, time, offset, limit | WorkflowExecutionPage | 200; exact read scope | Implemented | G07/G11 |
| AW-13 | ai | I | P15 | List case executions | GET `/api/investigations/{id:guid}/executions` | state, time, offset, limit | WorkflowExecutionPage | 200; exact case read grant | Implemented | G07/G11 |
| AW-14 | ai | I | P15 | Read execution | GET `/api/investigations/{id:guid}/executions/{executionId:guid}` | - | WorkflowExecutionDetails | 200; project evidence and approvals to current grants | Implemented | G07/G11 |
| AW-15 | ai | I | P15 | Follow or replay progress | GET `/api/investigations/{id:guid}/executions/{executionId:guid}/events` | Last-Event-ID | SSE WorkflowProgressEvent | 200; recover via detail | Implemented | G07/G11 |
| KB-01 | ai | K | P22 | Index policy | POST `/api/knowledge/documents` | multipart policy upload | KnowledgeUploadResult | 200 / 201; Respect tenant/ACL and render only returned metadata or citations | Existing API | G12 |
| KB-02 | ai | R | P22 | Read indexing result | GET `/api/knowledge/documents/{id:guid}/status` | - | KnowledgeDocumentStatus | 200; Respect tenant/ACL and render only returned metadata or citations | Existing API | G12 |
| KB-03 | ai | R | P22 | Search policy excerpts | POST `/api/knowledge/search` | KnowledgeQuery | KnowledgeSearchHit array | 200; Respect tenant/ACL and render only returned metadata or citations | Existing API | G12 |
| KB-04 | ai | R | P22 | Ask policy question | POST `/api/knowledge/ask` | KnowledgeQuery | KnowledgeAnswer | 200; Respect tenant/ACL and render only returned metadata or citations | Existing API | G12 |
| KB-05 through KB-06 | ai | R | P22 | Browse catalog and history | GET `/api/knowledge/documents` and `/api/knowledge/documents/{id:guid}` | Search, filters and paging | KnowledgeDocumentPage and KnowledgeDocumentDetails | 200; Tenant and ACL scoped | Implemented | G12 |
| KB-07 through KB-10 | ai | K | P22 | Manage catalog lifecycle | PATCH metadata and lifecycle, POST reindex, DELETE document | Current revision and command fields | Updated document, upload result or no content | 200 / 204; Officer and document ACL required | Implemented | G12 |
| AI-10 | ai | R plus entity role and grant | Assistant | Contextual guidance | POST `/api/ai/copilot/stream` | CopilotRequest | Structured SSE | 200; Exact entity read grant | Implemented for policy and approved synthetic evidence | G07 |

P23/P24, shell navigation, cancel, theme, dialog controls and reset-filter affordances are client interactions. Their acceptance is keyboard access, safe routing, focus restoration and no unintended API mutation. For G01–G15, the [gap register](14-backend-gap-analysis.md) provides owners, authorization boundaries and prerequisites. Proposed actions remain gated until scoped contract and workflow tests pass.

Client-facing API operations outside page workflows are ID-13 (infrastructure session validation), ID-14/15 (protocol metadata), TX-03 (simulation tooling), AI-01 (diagnostic), and AW-04 (compatibility). Protocol libraries may consume discovery and signing keys. Health and development manifests remain operational only.

| Operational API | Page | Form and action | Gap |
| --- | --- | --- | --- |
| FR-08 | P15 | Paginated timeline with exact read grant | G08 |
| FR-09 to FR-14 | P15 | F23 to F25. Assignment, notes, escalation, resolution, closure, reopen | G08 |
| CR-05 | P17 | Full officer view of financials, evidence and decision history | G09 |
| CR-06 to CR-13 | P17 | F26 to F30. Assessment start, document request and intake, resubmission, calculation, recommendation, review and decision | G09 |
| CO-05 to CO-13 | P19 | F31 to F34. Review, evidence request, screening, KYC, diligence, document, risk, decision and closure | G10 |

See [operational API contracts](02-api-contracts.md#operational-banking-workflows-g08-g09-and-g10) for endpoint paths and grants.

| Capability | Frontend | Contracts | Acceptance |
| --- | --- | --- | --- |
| G06 Account servicing | P11/P12 and F35 | AC-05–13 | Exact read/write grants, booked/available amounts with provenance, versioned account commands and lifecycle history. Provision approved evidence and projections to enable dependent operations. |
| G06 Reference selectors | Banking forms and filters | GET `/reference-data/{service}` for the six owning services | Values match domain validators. Configured, synthetic-development and unavailable catalogs have distinct provenance. |
| G14 Ambiguous mutation outcome | Covered create and workflow forms | `Idempotency-Key`, `Idempotency-Reconcile`, `Idempotency-Replayed` | Authorized reconcile-only recovery, atomic outcome and mutation, stable replay, payload conflict and expiry handling. |

## Operations monitoring and dashboard

| Gap | Backend implementation | Verification |
| --- | --- | --- |
| G04 | Transactions alert projection, scoped alert directory/detail and monitoring metrics | SQL integration coverage for out-of-order delivery, duplicate, hidden cases and write-only grants |
| G05 | Service-owned snapshots and period charts through the Gateway | SQL integration coverage for scoped counts, empty data, separate currencies and source unavailability |

## Final additions

The [F06 readiness report](18-f06-readiness.md) records which implementation and test evidence applies to F01–F06 and which requirements still need live deployment acceptance.

| Page | Source | Acceptance |
| --- | --- | --- |
| P25 | TX-04 and TX-02 | Scoped global directory and permission-checked detail |
| P26 | Monitoring alert list/detail | Observed coverage and authorized links |
| P27 | AW-12 through AW-15 | Retained execution, replay and authorized evidence |
| P28–30 | AD-01 through AD-13 | Independent duties, protected subjects and exact grant mode |
| P31 | AD-14 and operational audit | Independently scoped source queries and committed evidence |
