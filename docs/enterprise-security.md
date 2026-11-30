# Enterprise security configuration and evidence

## Operating configuration

Set Authentication__Mode=Entra on banking APIs, the AI API, MCP and A2A. Use the existing BankSphere OIDC provider for local development. The Entra resource app registration must issue v2 access tokens and publish the delegated banking scope. Register separate permitted application IDs for user delegation and app-only service identities.

| Setting | Meaning |
| --- | --- |
| Authentication__Entra__TenantId | One trusted Entra directory |
| Authentication__Entra__Audience | API application client ID |
| Authentication__Entra__DelegatedScope | Required delegated scope, defaults to Banking.Access |
| Authentication__Entra__UserClients__0 | Approved delegated client ID |
| Authentication__Entra__ServiceClients__0 | Approved app-only client ID |
| Authentication__Entra__Resources__<user-object-id>__Customers__0 | Explicit customer resource grant |
| Authentication__Entra__Resources__<user-object-id>__FraudCases__0 | Explicit case grant |
| Security__KeyVaultUri | Workload-specific Azure Key Vault HTTPS origin |
| Security__ManagedIdentityClientId | Optional user-assigned managed identity for Key Vault |
| ConnectionStrings__security-audit | Dedicated shared audit SQL database |
| Security__AuditKey | Base64-encoded separate HMAC key with at least 32 random bytes |

Resource grant categories are Customers, Accounts, Transactions, FraudCases, ComplianceCases and CreditApplications. Use the Entra object ID for user-scoped approval grants, MCP case grants, A2A case grants and knowledge tenant assignments. Resource values come from trusted provisioning. Related accounts, transactions, and customers require their own grants. Directory roles and arbitrary JWT permission claims do not assign business entitlements.

| Entra application role | Banking capability |
| --- | --- |
| BankingCustomer | Read explicitly assigned customer, account or transaction resources and use own support sessions |
| BankingAdvisor | Scoped reads and permitted contact updates |
| FraudInvestigator | Scoped fraud operations and delegated fraud reads |
| ComplianceOfficer | Scoped compliance and policy operations, with enhanced approval when also assigned the investigator role |
| CreditAnalyst | Scoped credit status reads |
| Administrator | No banking data or approval permissions through this role |
| AIServiceIdentity | Authenticates an approved app-only caller for the dedicated service policy. Banking user routes require delegated authority. |

Entra mode denies banking routes without an explicit resource rule. The existing unscoped create and direct fraud-decision routes require separate provisioning and authorization designs before enabling them in Entra deployments. New investigation approvals require a distinct known initiator and approver. Existing checkpoints without initiator provenance cannot be newly decided using that boundary.

Key Vault secret names use double hyphens for nested configuration, such as Security--AuditKey and ConnectionStrings--security-audit. Use managed identity in deployed workloads and Azure CLI credentials in development. Azure OpenAI continues to use its existing workload identity configuration. Keep MCP/A2A proof secrets distinct from each other and from the audit key. Production Entra requires HTTPS on protected requests, verified SQL TLS, and a working audit sink. Assign peer and downstream HTTPS endpoints before enabling production mode.

## Audit and verification

The append-only interface writes SQL records using a serialized HMAC chain. It records stable operation labels, authenticated actor, resource and case IDs when available, timestamp, authorization outcome, correlation, and relevant model or reference IDs. The audit reader verifies position, prior digest and payload signature. Use it from a restricted audit job with the verifying secret. There is no public audit mutation or verification endpoint.

The security and threat model describes required external anchors, replay-cache deployment limits and infrastructure ownership. [BankSphere AI threat model](threat-models/banksphere-ai.md)

## Regulatory engineering evidence

| Framework | Technical evidence available for review |
| --- | --- |
| GDPR | Scoped access, data minimization, redacted bounded conversation retention, encrypted state, event traceability and controlled retention deletion. |
| DORA | Dependency boundaries, credential controls, failure handling, durable investigation and recovery tests, and audit integrity verification. |
| EU AI Act | Documented agent scope, evidence provenance, human oversight and separation of duties, bounded model work and traceable assessment versions. |

This evidence supports an organizational assessment. Applicability, AI-system classification, lawfulness, retention schedules, operational resilience exercises, and formal conformity are determined by the responsible organization. [GDPR](https://eur-lex.europa.eu/eli/reg/2016/679/oj/eng) · [DORA](https://eur-lex.europa.eu/eli/reg/2022/2554/oj/eng) · [EU AI Act](https://eur-lex.europa.eu/eli/reg/2024/1689/oj/eng)
