# Forms and validation

Names below are DTO properties shown in camel case. Labels should read naturally with the suggested controls. Text uses a single-line input unless labeled rationale, description or message, which use a textarea. Use dates, decimal inputs, selects and GUID fields as identified. Required fields are listed unless marked optional. Provenance, generated IDs, statuses, balances and versions are read-only. Where a form needs a record without a search API, accept a UUID and use the appropriate authorized read when available.

| Form / action / page | Sections and controls | Constraints and submission |
| --- | --- | --- |
| F01 Sign in / ID-04 / P01 | Email, password, optional authenticator code | CSRF token and cookie; use password/autocomplete semantics; 204 proceeds to PKCE |
| F02 Register / ID-03 / P03 | Display name, email, password | CSRF; use Identity password rules, 202 generic result |
| F03 Confirm / ID-05 / P04 | Email and token | Keep token opaque; 204 then login |
| F04 Forgot / ID-06 / P05 | Email | 202 generic result |
| F05 Reset / ID-07 / P06 | Email, token, new password | Identity password rules, 204 then login |
| F06 Change password / ID-09 / P08 | Current password, new password | Require both, server enforces policy, 204 and recheck session |
| F07 Revoke / ID-10 / P08 | Optional sessionId | Blank revokes all per service contract; confirm before send, then recheck session |
| F08 Create customer / CU-01 / P09 | Type, segment, individual or corporate profile, financial profile, residence, email, optional phone, onboarding channel, language and communication channel, repeated tax residency and optional additional nationalities | Exactly matching profile for selected type; at least one tax country; use ISO country inputs; preserve conditional field values locally but send only selected branch |
| F09 Change contact / CU-04 / P10 | Email, optional phone, hidden expectedVersion | Prefill from details; omit blank optional value; refetch on conflict |
| F10 Open account / AC-01 / P11 | Customer ID, type (Current, Savings, Business), product code/name, currency, branch ID, purpose, daily/monthly limits | Nonempty customer ID; customer must exist; use currency and decimal guards; daily limit must be no greater than monthly limit |
| F11 Open investigation / FR-01 / P14 | Transaction ID, case type/category, severity (Low, Medium, High, Critical), priority, detection source/time, risk score/level, description, suspected fraud amount, estimated exposure and review due time | Priority 1–5, score 0–100, category max 80, description max 2000, detected time not future and review due future. Account/customer/currency derive from transaction |
| F12 Evidence / FR-03 / P15 | Type, source, description, reference, sha256, hidden expectedVersion | 64 hexadecimal digits, immutable reference, description max 2000, active case |
| F13 Request review / FR-04 / P15 | Reviewer identity, reason, expectedVersion | No user directory lookup; require Investigating or Escalated, reason max 2000 |
| F14 Record decision / FR-05 / P15 | Classification (FraudConfirmed, FalsePositive, Inconclusive), rationale, existing evidence reference, expectedVersion | Assigned reviewer and pending review; rationale max 2000; confirm decision |
| F15 Submit credit / CR-01 / P16 | Customer ID, loan product/purpose, requested amount/currency, term, employment type, monthly income/expenses/debt payments/housing, submission channel; repeat income sources, debts, obligations and documents | Send all four arrays. At least one income source and one document are required. Requested amount must be positive and term must be 1?600 months. Income total and debt-payment total must equal line items. Keep affordability, scoring and decision on server. Confirm submission |
| F16 Open compliance / CO-01 / P18 | Customer ID, type (Onboarding, PeriodicKyc, EnhancedDueDiligence, TransactionReview), jurisdiction, reason, screening source, UTC due time | Server validates case fields and due date; confirm creation of case |
| F17 Chat / AI-02,03,06 / P20 | Message textarea, mode; saved request carries revision | Nonblank UTF-8 and configured MaxMessageBytes. Stream cancellable locally. Reload stale saved revision and reconcile before repeat |
| F18 Approval / AW-09–11 / P21 | Decision choice as distinct action; hidden checkpointVersion | Confirm decision, retain inputs and reopen latest approval on 409; show expired outcome on 410 |
| F19 Knowledge query / KB-03,04 / P22 | Query textarea, optional document ID and classification (Internal, Restricted) | Search and Ask use same shape and separate output. No publication changes |
| F20 Policy upload / KB-01 / P22 | One file, source, version, effective date, classification, accessPolicies, optional document ID | Multipart, one field named file; date yyyy-MM-dd; policies comma-delimited; file up to 2 MiB, extracted text max 200,000; UTF-8 text/Markdown, text-layer PDF, DOCX. Confirm policy metadata and ACL |
| F21 Record lookup / P09,11,14,16,18,20,22 | Record UUID | Nonempty GUID; route to detail or invoke scoped GET, with accessible not-found message |
| F22 Transaction filters / TX-01, TX-04–05 | Identifier search, account, customer, type, direction, status, currency, amount and UTC date ranges, sort and page size | Ordered inclusive ranges, nonnegative amounts, date descending and 25/page defaults. Reset page on change. |
| F23 Fraud assignment / P15 | Investigator subject, team, reason, expectedVersion | Active investigation. Reason max 2000. Repeat for reassignment. |
| F24 Fraud note / P15 | Content, visibility label, expectedVersion | Active investigation. Content max 2000. Notes are case-scoped and the visibility label does not confer separate access. |
| F25 Fraud transition / P15 | Reason for escalation, closure and reopen. Code and summary for resolution. Include expectedVersion. | Escalate from Investigating. Resolve an Investigating or Escalated case after a human decision. Close a Resolved case. Reopen a Resolved or Closed case. Confirm lifecycle actions. |
| F26 Credit assessment start / P17 | Officer subject, reason, expectedVersion | Submitted application. Reason max 2000. |
| F27 Credit document handling / P17 | Request reason, or document type and protected reference, and expectedVersion. Resubmit with expectedVersion. | Request from Submitted or Assessing. Attach and resubmit from AwaitingDocuments. Use an operator for intake. |
| F28 Credit calculations / P17 | 1 to 100 risk factors with code, rationale and attached evidence reference, plus expectedVersion | Assigned officer and Assessing. Display service results and policy version. |
| F29 Credit recommendation or review / P17 | Recommendation, rationale and attached evidence reference, or independent reviewer subject and reason. Include expectedVersion. | Assigned officer and Assessing. Record assessment before recommendation, then request review. |
| F30 Credit decision / P17 | Explicit approve/reject, rationale and attached evidence reference, plus expectedVersion | Assigned reviewer and AwaitingHumanReview. Confirm and display saved decision rationale. |
| F31 Compliance start, evidence and close / P19 | expectedVersion for start and close, reason for evidence request, type and protected reference for attachment | Start in Open or AwaitingEvidence. Request in UnderReview. Attach before a terminal decision. Close after Approved or Rejected. |
| F32 Compliance screening / P19 | Type, source, protected reference, explicit match flag, disposition, expectedVersion | Pre-decision case. Type is sanctions, pep or adverse-media. Record an existing result. |
| F33 Compliance KYC, diligence and risk / P19 | Findings, evidence and future UTC next review for KYC. Enhanced flag, reason, source of funds and evidence for diligence. Classification, code and rationale for risk. Include expectedVersion. | Pre-decision case. High-risk approval requires enhanced diligence. |
| F34 Compliance decision / P19 | Explicit approve/reject, rationale and expectedVersion | UnderReview with KYC, document and risk assessment. Approval requires diligence and enhanced diligence for High risk. Confirm decision. |

New passwords require 14?256 characters, at least five unique characters, lowercase, uppercase, digit and non-alphanumeric characters. Shared Guard.Text defaults to 250 characters where called without an override. Use service-owned ISO currency rules and convert date-time inputs to UTC before sending. Shared DTO declarations and enum members are indexed in [API contracts](02-api-contracts.md). Avoid duplicate submissions by disabling the active submit control, preserve values after rejection and focus the first invalid field. On ambiguous write failure, route to reconciliation or known-ID lookup before user-initiated retry. Use the server response to decide success.

Use the owner’s reference endpoint for enum filters and selection controls. Provide labels from catalog names and submit catalog codes. Show a catalog-unavailable state when the service reports it. Synthetic values are development-only.

| Form | Fields | Validation and confirmation |
| --- | --- | --- |
| F35 Account lifecycle / AC-07–13 / P12 | Hidden `expectedVersion`. Suspension, freeze, unfreeze, closure and restrictions require a reason. Add restriction takes type and optional future UTC expiry. Remove restriction takes the selected restriction ID. | Require current version and role. Activate after server eligibility verification. Confirm state-changing actions, including closure. Maximum reason and type length is 250. Refresh on version conflict. |

## Administration forms

Use AD-02 validation for user search. Derive role and grant options from AD-04 and AD-10. Require a selected manageable user for mutations, show the selected target and operation in confirmation, and serialize status and lockout fields as JSON booleans. Submit one action at a time and reload after uncertain outcomes. Validate audit IDs and time bounds using the current source contract. See [administration and audit](02-api-contracts.md#administration-and-audit).
