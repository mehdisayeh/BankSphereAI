# Compliance policy knowledge

The .NET 9 AI API indexes approved banking policy files in Qdrant. The Compliance Agent can retrieve policy excerpts with the authenticated investigator's tenant and permissions. The investigator workflow still routes and validates banking evidence independently of the policy text.

## Configure and run

1. Install the SDK declared in global.json and start Docker with Linux containers. Run the Aspire AppHost from the repository root. The policy-vectors resource uses a persistent Qdrant volume. Aspire injects its authenticated connection string and waits for it before starting the AI API.
2. Configure the existing BankingAi Azure endpoint and chat deployment settings described in [AI infrastructure](ai-infrastructure.md). Set BankingAi__Knowledge__EmbeddingDeployment to your Azure embedding deployment and set BankingAi__Knowledge__Dimensions to the embedding output size. Local development uses Azure CLI identity. Production uses the configured managed identity with Azure OpenAI access. Set BankingAi__Knowledge__EmbeddingProfile to an identifier that changes when the embedding model or revision changes.
3. Configure subject-to-tenant assignments via BankingAi__Knowledge__TenantBySubject__<JWT-subject>=river-bank or the equivalent trusted application configuration. Use the Identity API token subject for each caller. Bearer authentication and the existing banking policies determine access. Tenant assignments never come from request metadata.
4. Set BankingAi__Knowledge__CatalogDirectory to a private persistent directory backed up together with the Qdrant volume. Keep one AI API writer deployment per catalog and vector collection. The tenant file lease coordinates writers on a filesystem that honors exclusive local opens and atomic rename. Deployments with independent catalogs or unsupported shared filesystems require a coordinated metadata store. Use a distinct collection when vector dimensions change. Reindex policies whose approved excerpts are retained and re-upload older files as needed.

## Exercise the fictional dataset

Set AI to the AI API URL from the Aspire dashboard and TOKEN to a banking token with banking-reader and compliance-officer access. Example in PowerShell using an existing approved synthetic document and a configured subject mapping:

```powershell
$doc = curl.exe -fsS -H "Authorization: Bearer $env:TOKEN" -F "file=@docs/examples/policies/customer-due-diligence.md" -F "source=Customer due diligence procedure" -F "version=1.0" -F "effectiveDate=2025-01-01" -F "classification=Restricted" -F "accessPolicies=compliance-officer,fraud-reviewer" "$env:AI/api/knowledge/documents" | ConvertFrom-Json
$headers = @{ Authorization = "Bearer $env:TOKEN" }
Invoke-RestMethod "$env:AI/api/knowledge/documents/$($doc.document.metadata.documentId)/status" -Headers $headers
$body = @{ query = "What should an investigator do when source-of-funds evidence is missing?" } | ConvertTo-Json
Invoke-RestMethod "$env:AI/api/knowledge/search" -Method Post -Headers $headers -ContentType 'application/json' -Body $body
Invoke-RestMethod "$env:AI/api/knowledge/ask" -Method Post -Headers $headers -ContentType 'application/json' -Body $body
```

Upload accepts UTF-8 Markdown and text, PDF with a text layer, and DOCX body paragraphs. It returns 201 after indexing and 200 with changed=false for unchanged content and metadata. Send the document ID, current revision token from the details endpoint and a new version to replace content. The metadata endpoint can also publish a new version with a changed classification, ACL or effective date using the retained excerpts. Upload requires compliance-officer. Search and ask take query and optional documentId and classification fields. Status returns 404 for inaccessible or unknown documents. Only currently effective versions are retrieved. Restricted documents cannot grant general banking-reader access.

The pipeline applies deterministic redaction for common email, account-like digit sequences and IBAN patterns before embedding. Upload only bank-approved source material that has already passed privacy review. Automated redaction cannot recognize all personal information. Files are limited to 2 MiB and 200,000 extracted characters. Scanned PDFs require OCR upstream.

Retrieval restricts Qdrant requests to the caller's tenant, ACL and effective document generations before combining cosine and keyword matches. The answer agent has no tools and receives policy text as untrusted data. Answers consist of verbatim passages that the server validates against retrieved chunk IDs. A refusal has supported=false and no citations. Common prompt-injection phrases are excluded from model context. Approved content review remains necessary.

An index attempt durably stages its generation and redacted excerpts before it writes to Qdrant. The catalog publishes the generation after Qdrant confirms the upsert. A failed or interrupted replacement leaves the prior indexed generation available if it remains active and effective. Use reindex to retry the staged revision. `Pending` is a staged attempt and can survive a process interruption. `Failed` records an unsuccessful attempt. `RequiresReindex` means the current index uses a different configured profile. Only active, effective generations on the configured profile are eligible for retrieval. A newly uploaded policy can be future-dated. A replacement must already be effective when published.

Deactivation and archival immediately withdraw a document from retrieval. An inactive document can be activated again. Archival is final and starts the deletion retention period. Set `BankingAi__Knowledge__ArchiveRetentionDays` to an approved period of 1?36500 days to enable permanent deletion. Deletion removes tracked Qdrant generations before removing the catalog file and its history. If vector deletion fails, the archived record remains available for a retry. The application retention setting governs the live catalog and index. Backup retention is managed by their operators.

The existing tenant JSON files load with defaults for the new fields. A subsequent write persists the expanded format atomically. Existing IDs and Qdrant generations are preserved during rollout. Legacy documents lack retained excerpts. An explicit revision-checked re-upload of the same version and content can populate those excerpts. The catalog stores redacted excerpts for the current and staged versions and retains metadata history for superseded versions. The original source file is managed by the policy owner.

The automated HTTP smoke test uses deterministic embeddings and chat. To exercise it with a disposable Qdrant instance on localhost, set `BANKSPHERE_QDRANT_SMOKE_GRPC_PORT` to the gRPC port and run:

```powershell
dotnet test tests/Unit/BankSphere.AI.Tests --filter FullyQualifiedName~KnowledgeHttpWorkflowEnforcesTenantAndReturnsValidatedCitations
```

The test creates and removes its own collection. It expects a local Qdrant instance without an API key. Use the authenticated Aspire example above to exercise Azure and the deployed service configuration.
