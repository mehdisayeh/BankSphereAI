import { useRef, useState, type FormEvent } from "react"
import { ApiError, json, problem, read, sessions, sessionPath, type Answer, type Conversation, type Page, type Send, type Session } from "./api"
import { Copilot } from "./Copilot"
import { DateLabel, PageControls, RequestState, useRead } from "./shared"

export function Assistant({ send }: { send: Send }) {
  const [search, setSearch] = useState("")
  const [offset, setOffset] = useState(0)
  const [selection, select] = useState<string | null>(null)
  const [version, setVersion] = useState(0)
  const [issue, setIssue] = useState("")
  const [draft, setDraft] = useState("")
  const [support, setSupport] = useState(false)
  const [busy, setBusy] = useState(false)
  const submitting = useRef(false)
  const list = useRead<Page<Conversation>>(send, sessions + "?" + new URLSearchParams({ search, offset: String(offset) }), version)
  const current = useRead<Session>(send, selection ? sessionPath(selection) : null, version)
  const refresh = () => setVersion(value => value + 1)

  async function mutate(action: () => Promise<void>) {
    if (submitting.current) return
    submitting.current = true
    setBusy(true)
    setIssue("")
    try { await action(); refresh() }
    catch (error) {
      setIssue(problem(error))
      if (error instanceof ApiError && [401, 403, 404].includes(error.status)) select(null)
      refresh()
    } finally { submitting.current = false; setBusy(false) }
  }

  function searchFor(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const value = new FormData(event.currentTarget).get("search")
    setOffset(0)
    setSearch(String(value ?? "").trim())
  }

  const conversation = list.denied ? undefined : current.data
  return <><div className="split">
    <aside className="panel sidebar" aria-label="Saved conversations">
      <div className="section-head"><h2>Conversations</h2><button className="primary" disabled={busy} onClick={() => void mutate(async () => {
        const created = await read<Session>(send, sessions, json("POST"))
        setSearch(""); setOffset(0); select(created.id); setSupport(false); setDraft("")
      })}>New</button></div>
      <form className="search" onSubmit={searchFor}>
        <input key={search} name="search" type="search" placeholder="Search titles" aria-label="Search titles" defaultValue={search} maxLength={120} />
        <button>Search</button>
      </form>
      {list.data ? <>
        {list.data.items.length === 0 ? <p className="muted">{search ? "No matching conversations." : "No saved conversations."}</p> :
          <ul className="conversation-list">{list.data.items.map(item => <li key={item.id}>
            <button disabled={busy} aria-current={selection === item.id ? "true" : undefined} onClick={() => { select(item.id); setIssue(""); setSupport(false); setDraft("") }}>
              <strong>{item.title}</strong><span>{item.summary}</span><DateLabel value={item.lastActivityAtUtc} />
            </button>
          </li>)}</ul>}
      </> : <RequestState error={list.error} retry={refresh} />}
      <PageControls offset={offset} next={list.data?.nextOffset} move={setOffset} />
    </aside>
    <section className="panel transcript" aria-label="Conversation">
      {issue && <p role="alert" className="notice">{issue}</p>}
      {!selection ? <p className="muted">Select a saved conversation or start a new one.</p> :
        !conversation ? <RequestState error={list.denied ? list.error : current.error} retry={refresh} /> : <>
          <div className="section-head"><h2>{conversation.title}</h2><button className="danger" disabled={busy}
            onClick={() => {
              if (!window.confirm("Permanently delete this saved conversation?")) return
              void mutate(async () => {
                await read(send, sessionPath(conversation.id) + "?revision=" + conversation.revision, json("DELETE"))
                select(null); setSupport(false); setDraft(""); setOffset(0)
              })
            }}>Delete</button></div>
          <div className="muted">Expires <DateLabel value={conversation.expiresAtUtc} /></div>
          <form className="search" key={conversation.id + ":" + conversation.revision} onSubmit={event => {
            event.preventDefault()
            const title = String(new FormData(event.currentTarget).get("title") ?? "").trim()
            if (title) void mutate(async () => {
              await read(send, sessionPath(conversation.id), json("PATCH", { title, revision: conversation.revision }))
            })
          }}>
            <input name="title" aria-label="Conversation title" defaultValue={conversation.title} maxLength={120} required />
            <button disabled={busy}>Rename</button>
          </form>
          {conversation.messages.length === 0 && <p className="muted">This conversation has no messages yet.</p>}
          <ol className="messages">{conversation.messages.map((item, index) => <li key={index} className={item.role === "user" ? "user" : "assistant"}>
            <strong>{item.role === "user" ? "You" : "Assistant"}</strong><p>{item.text}</p>
          </li>)}</ol>
          {support && <p role="status" className="notice">The assistant recommends contacting human support.</p>}
          <form className="composer" onSubmit={event => {
            event.preventDefault()
            const form = event.currentTarget
            const message = String(new FormData(form).get("message") ?? "").trim()
            if (message) void mutate(async () => {
              const result = await read<Answer>(send, sessionPath(conversation.id) + "/chat", json("POST", { message, revision: conversation.revision }))
              setDraft("")
              setSupport(result.answer.requiresHumanSupport)
            })
          }}>
            <label htmlFor="message">Message</label>
            <textarea id="message" name="message" maxLength={2048} required rows={3} value={draft} onChange={event => setDraft(event.target.value)} />
            <button className="primary" disabled={busy}>{busy ? "Working..." : "Send message"}</button>
          </form>
        </>}
    </section>
  </div><Copilot send={send} /></>
}
