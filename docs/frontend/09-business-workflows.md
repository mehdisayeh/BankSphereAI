# Business workflows

| Workflow | Participants and entry | Service steps and final outcome | Failure and recovery |
| --- | --- | --- | --- |
| W01 Sign in and initialize | Any provisioned user, P01 | ID-01 → ID-04 sets cookie → ID-02 PKCE → ID-08 tokens → ID-12 effective profile | Reauthenticate on expired or invalid session; serialize refresh |
| W02 Registration and recovery | Public, P03–06 | ID-03/06 accept request; notification supplies proof; ID-05/07 consume proof | Preserve generic outcomes, retry only with valid proof |
| W03 Customer onboarding/update | O, P09; R+O detail editor | CU-01 persists profile, residence, contacts, tax countries and raises CustomerCreated; CU-04 replaces permitted contact data | Domain violations retain form; reload version on conflict |
| W04 Open account | O, P11 | AC-01 checks customer existence, builds account and returns record | Unknown customer linked to ID field; distinguish dependency errors |
| W05 Transaction history and synthetic ingestion | R, P12–13; S test harness | TX-01/02 read service projection; TX-03 persists synthetic input and queues TransactionCreated | Respect replay result; mismatched duplicate rejected; no browser payment or transfer command |
| W06 Automatic investigation | Transactions, Monitoring, Fraud worker | Inbox dedupe and outbox publish suspicious signal; Fraud consumes and creates monitored case where eligible | Application never infers receipt from a transaction response; use broker operational telemetry and eventual lookup after read model exists |
| W07 Fraud discovery and lifecycle | R for discovery and history, O for operations, assigned F for decisions, P14–15 | Discover cases, assign or reassign, add notes and evidence, and escalate when needed. Request human review, record the assigned reviewer's decision, resolve and close. A resolved or closed investigation can reopen. | Check eligible state and exact grants. Refresh version and timeline on 409. An existing active case for the transaction and category can block reopening. |
| W08 Credit intake, assessment and decision | O for submission and document handling, R for status, credit-officer for full details and review, P16–17 | Submit and use the exact application ID. An officer can request more documents or begin assessment and assign an officer. The assigned officer records policy results, a recommendation and an independent reviewer request. The named reviewer records approval or rejection. | Correct cited financial inputs at intake. For document requests attach references and resubmit. Refresh the application and version after each action. |
| W09 Compliance intake and review | C, P18–19 | Open case and begin review to assign the officer. Request evidence when needed, attach references and resume. Record manual screening, KYC, diligence and risk, then record the decision and close. | A decision requires active review, KYC, a document and risk assessment. Approval adds diligence and enhanced diligence at high risk. Reload after 409. |
| W10 Banking assistant | R, P20 | AI-02 structured response or AI-03 SSE; AI-04 through AI-09 owner-bound saved conversation management | Show partial stream and retry manually; reload latest revision after conflict |
| W11 Case AI analysis and approval | I and case grant, P15/P21 | AW-01/02 structured advisory analysis; AW-03 starts checkpoint workflow, AW-05/06 reads state/report, AW-07–11 handles human approval | Use AW-12?14 for history and recovery, AW-15 for observed progress, and explicit approval actions for decisions |
| W12 Policy ingestion and retrieval | K for upload; R with tenant/ACL for reads, P22 | KB-01 parses/redacts/indexes and activates generation; KB-02 confirms status; KB-03/04 retrieve authorized effective content | Prior active revision remains usable on failed replacement; unsupported grounded answers carry no citations |

```mermaid
sequenceDiagram
    participant T as Transactions API
    participant B as RabbitMQ
    participant M as Monitoring worker
    participant F as Fraud consumer
    T->>T: Commit synthetic transaction and outbox
    T-->>B: TransactionCreated.v1
    B-->>M: Consume transaction
    M->>M: Validate, deduplicate, evaluate rules
    opt Rule matched
        M-->>B: SuspiciousTransactionDetected.v1
        B-->>F: Consume signal and open case
        F-->>B: FraudInvestigationCreated.v1
    end
```

Monitoring uses EUR/USD and prioritizes synthetic rapid-transfer ≥2,500 (score 86), unusual-cash ≥3,500 (90), then high-value ≥10,000 (82) under defaults in MonitorTransactions.cs. Redis may supply the cached policy; source defaults apply on cache failure. Inbox/outbox stages are asynchronous and require RabbitMQ and SQL readiness. A submitted transaction, a detected signal and a case creation are distinct milestones.

```mermaid
stateDiagram-v2
    [*] --> Investigating
    Investigating --> AwaitingHumanReview: FR-04
    Escalated --> AwaitingHumanReview: FR-04
    AwaitingHumanReview --> Investigating: FR-05 assigned reviewer
    Investigating --> Escalated: domain only
    Investigating --> Resolved: domain only, decision required
    Escalated --> Resolved: domain only, decision required
    Resolved --> Closed: domain only
    Resolved --> Investigating: reopen domain only
    Closed --> Investigating: reopen domain only
```

Current frontend actions end at the transitions marked FR-04 and FR-05. Show pending for an active submit, processing for returned Running, completion only after explicit result, and failure from the response or terminal state. Canceling browser transport can leave downstream work committed.

For account servicing, load the granted account and its current version. Show the authoritative prerequisites and fetch balance and history separately. Submit one versioned lifecycle command and its idempotency key. Use a reconcile-only call after transport failure. On a committed receipt, refresh account detail and any permitted history and balance projections.

## Administrative changes

Load AD-01 and the selected user's AD-03 detail. Confirm a single account, role, session or exact-grant operation using AD-06–13. Refresh the relevant directory, detail and audit/history on success. If the result is ambiguous, reload state and let the administrator decide whether another command is needed. Changes that invalidate sessions take effect through the live Identity check.
