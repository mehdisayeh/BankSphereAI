import { useState, type FormEvent } from "react"
import { json, problem, read, type Page, type Send } from "./api"
import { DateLabel, PageControls, RequestState, useRead } from "./shared"

const documents = "/api/knowledge/documents"
const classifications = ["Internal", "Restricted"]
const lifecycles = ["Active", "Inactive", "Archived"] as const
const indexStates = ["Indexed", "Pending", "Failed", "RequiresReindex"]
type Metadata = { documentId: string; source: string; version: string; effectiveDate: string; classification: string; accessPolicies: string[] }
type Indexed = { metadata: Metadata; contentHash: string; chunkCount: number; indexedAtUtc: string }
type Document = { metadata: Metadata; revision: string; lifecycle: typeof lifecycles[number]; indexState: string;
  indexed: Indexed | null; archivedAtUtc: string | null; deleteEligibleAtUtc: string | null; canReindex: boolean }
type Details = { document: Document; history: Indexed[]; pendingMetadata: Metadata | null }
export type Citation = { chunkId: string; documentId: string; source: string; version: string; location: string; quote: string }
type Hit = { chunkId: string; metadata: Metadata; location: string; text: string }
type Answer = { supported: boolean; answer: string; citations: Citation[] }

export function Citations({ citations }: { citations: Citation[] }) {
  return citations.length > 0 && <ul aria-label="Policy citations">{citations.map((item, index) => <li key={item.chunkId + ":" + index}>
    <strong>{item.source} v{item.version} ? {item.location}</strong><blockquote>{item.quote}</blockquote>
  </li>)}</ul>
}

function MetadataFields({ metadata }: { metadata?: Metadata }) {
  return <>
    <label>Version<input name="version" maxLength={40} required /></label>
    <label>Effective date<input name="effectiveDate" type="date" defaultValue={metadata?.effectiveDate} required /></label>
    <label>Classification<select name="classification" defaultValue={metadata?.classification}>
      {classifications.map(value => <option key={value}>{value}</option>)}
    </select></label>
    <label>Access policies, comma separated<input name="accessPolicies" defaultValue={metadata?.accessPolicies.join(",") ?? "compliance-officer"} required /></label>
  </>
}

function Filter({ name, title, values }: { name: string; title: string; values: readonly string[] }) {
  return <label>{title}<select name={name}><option value="">All</option>{values.map(value =>
    <option key={value}>{value}</option>)}</select></label>
}

export function Knowledge({ send, canWrite }: { send: Send; canWrite: boolean }) {
  const [offset, setOffset] = useState(0)
  const [filters, setFilters] = useState("")
  const [selected, select] = useState<string | null>(null)
  const [revision, setRevision] = useState(0)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState("")
  const [notice, setNotice] = useState("")
  const list = useRead<Page<Document>>(send, documents + "?limit=25&offset=" + offset + filters, revision)
  const detailPath = selected ? documents + "/" + selected : null
  const details = useRead<Details>(send, detailPath, revision)
  const data = details.data
  const document = data?.document
  const refresh = () => setRevision(value => value + 1)

  async function mutate(action: () => Promise<void>, success: string) {
    setBusy(true); setError(""); setNotice("")
    try { await action(); setNotice(success) }
    catch (error) { setError(problem(error)) }
    finally { setBusy(false); refresh() }
  }

  function upload(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = event.currentTarget
    const data = new FormData(form)
    if (data.get("replace") && document) {
      data.set("documentId", document.metadata.documentId)
      data.set("revision", document.revision)
    }
    data.delete("replace")
    void mutate(async () => {
      const result = await read<{ document: Indexed }>(send, documents, { method: "POST", body: data })
      select(result.document.metadata.documentId)
      form.reset()
    }, "Policy upload completed.")
  }

  return <>
    <div className="split">
      <section className="panel sidebar">
        <h2>Policy documents</h2>
        <form className="policy-form" onSubmit={event => {
          event.preventDefault()
          const query = new URLSearchParams()
          new FormData(event.currentTarget).forEach((value, key) => { if (String(value).trim()) query.set(key, String(value).trim()) })
          setFilters(query.size ? "&" + query : ""); setOffset(0); select(null)
        }}>
          <label>Search source or version<input name="search" type="search" maxLength={150} /></label>
          <Filter title="Classification" name="classification" values={classifications} />
          <Filter title="Lifecycle" name="lifecycle" values={lifecycles} />
          <Filter title="Indexing status" name="indexState" values={indexStates} />
          <label>Sort<select name="sort"><option value="source">Source</option><option value="effectiveDate">Newest effective date</option></select></label>
          <button>Apply filters</button>
        </form>
        {list.data ? list.data.items.length ? <ul className="conversation-list">{list.data.items.map(item => <li key={item.metadata.documentId}>
          <button disabled={busy} aria-current={selected === item.metadata.documentId ? "true" : undefined}
            onClick={() => select(item.metadata.documentId)}>
            <strong>{item.metadata.source}</strong><span>v{item.metadata.version} ? {item.lifecycle} ? {item.indexState}</span>
          </button>
        </li>)}</ul> : <p>No matching documents.</p> : <RequestState error={list.error} retry={refresh} />}
        <PageControls offset={offset} next={list.data?.nextOffset} move={setOffset} />
      </section>
      <section className="panel">
        <h2>Document details</h2>
        {error && <p role="alert" className="notice">{error}</p>}
        {notice && <p role="status">{notice}</p>}
        {selected ? document && data ? <>
          <h3>{document.metadata.source}</h3>
          <dl>
            <dt>Version</dt><dd>{document.metadata.version}</dd>
            <dt>Effective date</dt><dd>{document.metadata.effectiveDate}</dd>
            <dt>Classification</dt><dd>{document.metadata.classification}</dd>
            <dt>Access policies</dt><dd>{document.metadata.accessPolicies.join(", ")}</dd>
            <dt>Lifecycle</dt><dd>{document.lifecycle}</dd>
            <dt>Indexing status</dt><dd>{document.indexState}</dd>
            {document.indexed && <><dt>Last indexed</dt><dd><DateLabel value={document.indexed.indexedAtUtc} /> ? {document.indexed.chunkCount} chunks</dd></>}
            {data.pendingMetadata && <><dt>Staged version</dt><dd>{data.pendingMetadata.version}</dd></>}
            {document.archivedAtUtc && <><dt>Archived</dt><dd><DateLabel value={document.archivedAtUtc} /></dd></>}
            {document.deleteEligibleAtUtc && <><dt>Retention ends</dt><dd><DateLabel value={document.deleteEligibleAtUtc} /></dd></>}
          </dl>
          <h3>Revision history</h3>
          {data.history.length ? <ul>{data.history.map(item => <li key={item.metadata.version}>
            {item.metadata.source} v{item.metadata.version} ? {item.metadata.classification} ? effective {item.metadata.effectiveDate}
          </li>)}</ul> : <p>No previous indexed revisions.</p>}
          {canWrite && detailPath && <div className="actions">
            {document.lifecycle !== "Archived" && <>
              {lifecycles.filter(value => value !== document.lifecycle).map(lifecycle => <button key={lifecycle} disabled={busy}
                onClick={() => {
                  if (lifecycle === "Archived" && !window.confirm("Archive this document?")) return
                  void mutate(async () => { await read(send, detailPath + "/lifecycle", json("PATCH", { revision: document.revision, lifecycle })) }, "Lifecycle updated.")
                }}>{lifecycle === "Active" ? "Activate" : lifecycle === "Inactive" ? "Deactivate" : "Archive"}</button>)}
              <button disabled={busy || !document.canReindex} onClick={() => void mutate(async () => {
                await read(send, detailPath + "/reindex?revision=" + document.revision, json("POST"))
              }, "Index rebuilt.")}>{document.indexState === "Failed" || document.indexState === "Pending" ? "Retry indexing" : "Reindex"}</button>
            </>}
            {document.deleteEligibleAtUtc && Date.parse(document.deleteEligibleAtUtc) <= Date.now() &&
              <button className="danger" disabled={busy} onClick={() => {
                if (!window.confirm("Permanently delete this archived document and its revision history?")) return
                void mutate(async () => {
                  await read(send, detailPath + "?revision=" + document.revision, json("DELETE")); select(null); setOffset(0)
                }, "Document deleted.")
              }}>Delete</button>}
          </div>}
          {canWrite && detailPath && document.lifecycle !== "Archived" && document.indexState === "Indexed" && document.canReindex &&
            <details key={document.revision}>
              <summary>Update policy metadata</summary>
              <form className="policy-form" onSubmit={event => {
                event.preventDefault()
                const fields = new FormData(event.currentTarget)
                void mutate(async () => {
                  await read(send, detailPath + "/metadata", json("PATCH", {
                    revision: document.revision, version: fields.get("version"), effectiveDate: fields.get("effectiveDate"),
                    classification: fields.get("classification"),
                    accessPolicies: String(fields.get("accessPolicies")).split(",").map(value => value.trim()).filter(Boolean)
                  }))
                }, "Policy metadata updated.")
              }}>
                <MetadataFields metadata={document.metadata} />
                <button disabled={busy}>Save as new version</button>
              </form>
            </details>}
        </> : <RequestState error={details.error} retry={refresh} /> : <p>Select a document.</p>}
        {canWrite && <form className="policy-form" key={document?.revision ?? "new"} onSubmit={upload}>
          <h3>Upload policy</h3>
          <label>File<input name="file" type="file" accept=".txt,.md,.pdf,.docx" required /></label>
          <label>Source<input name="source" maxLength={150} defaultValue={document?.metadata.source} required /></label>
          <MetadataFields metadata={document?.metadata} />
          {document && document.lifecycle !== "Archived" && <label><input name="replace" type="checkbox" /> Replace selected document</label>}
          <button className="primary" disabled={busy}>{busy ? "Working..." : "Upload"}</button>
        </form>}
      </section>
    </div>
    <PolicyLookup key={revision} send={send} document={document} />
  </>
}

function PolicyLookup({ send, document }: { send: Send; document?: Document }) {
  const [hits, setHits] = useState<Hit[] | null>(null)
  const [answer, setAnswer] = useState<Answer | null>(null)
  const [error, setError] = useState("")
  const [busy, setBusy] = useState(false)

  async function run(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const data = new FormData(event.currentTarget)
    const action = (event.nativeEvent as SubmitEvent).submitter?.getAttribute("value") ?? "search"
    const body = { query: String(data.get("query")), documentId: data.get("scope") ? document?.metadata.documentId : undefined }
    setBusy(true); setHits(null); setAnswer(null); setError("")
    try {
      if (action === "ask") setAnswer(await read(send, "/api/knowledge/ask", json("POST", body)))
      else setHits(await read(send, "/api/knowledge/search", json("POST", body)))
    } catch (error) { setError(problem(error)) }
    finally { setBusy(false) }
  }

  return <section className="panel detail">
    <h2>Policy search and questions</h2>
    <form className="policy-form" onSubmit={event => void run(event)}>
      <label>Search terms or policy question<textarea name="query" maxLength={1200} required /></label>
      {document && <label><input name="scope" type="checkbox" /> Search selected document only</label>}
      <div className="actions"><button value="search" disabled={busy}>Semantic search</button>
        <button value="ask" disabled={busy}>Ask policy question</button></div>
    </form>
    {busy && <p role="status">Checking policy evidence...</p>}
    {error && <p role="alert" className="notice">{error}</p>}
    {hits && (hits.length ? <ul>{hits.map(hit => <li key={hit.chunkId}><strong>{hit.metadata.source} v{hit.metadata.version} ? {hit.location}</strong>
      <blockquote>{hit.text}</blockquote></li>)}</ul> : <p>No matching policy excerpts.</p>)}
    {answer && <><p>{answer.answer}</p><Citations citations={answer.citations} /></>}
  </section>
}
