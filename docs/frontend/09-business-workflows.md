# Business workflows

| Workflow | Participants and entry | Service steps and final outcome | Failure and recovery |
| --- | --- | --- | --- |
| W01 Sign in and initialize | Any provisioned user, P01 | ID-01 → ID-04 sets cookie → ID-02 PKCE → ID-08 tokens → ID-12 effective profile | Reauthenticate on expired or invalid session; serialize refresh |
| W02 Registration and recovery | Public, P03–06 | ID-03/06 accept request; notification supplies proof; ID-05/07 consume proof | Preserve generic outcomes, retry only with valid proof |
| W03 Customer onboarding/update | O, P09; R+O detail editor | CU-01 persists profile, residence, contacts, tax countries and raises CustomerCreated; CU-04 replaces permitted contact data | Domain violations retain form; reload version on conflict |
| W04 Open account | O, P11 | AC-01 checks customer existence, builds account and returns record | Unknown customer linked to ID field; distinguish dependency errors |
| W05 Transaction history and synthetic ingestion | R, P12–13; S test harness | TX-01/02 read service projection; TX-03 persists synthetic input and queues TransactionCreated | Respect replay result; mismatched duplicate rejected; no browser payment or transfer command |
| W06 Automatic investigation | Transactions, Monitoring, Fraud worker | Inbox dedupe and outbox publish suspicious signal; Fraud consumes and creates monitored case where eligible | Application never infers receipt from a transaction response; use broker operational telemetry and eventual lookup after read model exists |
| W07 Fraud discovery and manual review | R for discovery, O and assigned F for review, P14–15 | FR-06–07 discover granted manual and monitored cases. FR-01 gets transaction facts; FR-03 evidence; FR-04 requests review; FR-05 records decision | Validate version, assigned subject and attached evidence; refresh on 409 |
| W08 Credit intake and discovery | O for intake, R for directory and status, P16–17 | CR-03 and CR-04 list granted applications. CR-01 checks customer eligibility and declared totals before submitting. CR-02 reports status | Fix cited financial inputs. Human review is tracked under G09. |
| W09 Compliance intake | C, P18–19 | CO-01 persists case; CO-02 reads status and due date | Fix invalid jurisdiction or dates; no review/decision operations exposed |
| W10 Banking assistant | R, P20 | AI-02 structured response or AI-03 SSE; AI-04–06 owner-bound saved conversation | Show partial stream and retry manually; reload latest revision after conflict |
| W11 Case AI analysis and approval | I and case grant, P15/P21 | AW-01/02 structured advisory analysis; AW-03 starts checkpoint workflow, AW-05/06 reads state/report, AW-07–11 handles human approval | Poll with backoff, handle expired requests and stale revisions, stop at terminal state |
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
