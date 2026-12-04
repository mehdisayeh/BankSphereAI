import { useEffect, useRef, useState, type FormEvent } from "react"
import { aiStream } from "../../shared/api/aiStream"
import { problem, type Send } from "../../shared/api/api"
import { AiMarkdown, QuestionSuggestions } from "../../shared/ui/AiResponse"

export const assistantQuestions = [
  "How do I report a suspicious transaction?",
  "What should I do if I lose my bank card?",
  "How do I raise a banking complaint?",
]

export function QuickQuestion({ send }: { send: Send }) {
  const stream = useRef<AbortController | null>(null)
  const composer = useRef<HTMLTextAreaElement>(null)
  const [draft, setDraft] = useState("")
  const [prompt, setPrompt] = useState("")
  const [answer, setAnswer] = useState("")
  const [status, setStatus] = useState("")
  const [issue, setIssue] = useState("")
  const [busy, setBusy] = useState(false)
  useEffect(() => () => stream.current?.abort(), [])

  async function ask(event: FormEvent) {
    event.preventDefault()
    const message = draft.trim()
    if (!message || stream.current) return
    const controller = new AbortController()
    stream.current = controller
    setPrompt(message); setAnswer(""); setIssue(""); setBusy(true); setStatus("Waiting for response")
    try {
      await aiStream(send, "/api/ai/chat/stream", { message }, controller.signal, (name, data) => {
        if (name === "delta" && data && typeof data === "object" && "text" in data && typeof data.text === "string") {
          const text = data.text
          setAnswer(value => value + text)
          setStatus("Receiving response")
        }
      })
      if (!controller.signal.aborted) setStatus("Response complete")
    } catch (error) {
      if (!controller.signal.aborted) {
        setStatus("Response interrupted")
        setIssue(problem(error))
      }
    } finally {
      if (stream.current === controller) { stream.current = null; setBusy(false) }
    }
  }

  return <section className="panel transcript">
    <h2>Quick question</h2>
    <p className="muted">Each question starts a fresh request. Use Saved conversations to keep a transcript.</p>
    {prompt && <ol className="messages">
      <li className="user"><strong>You</strong><p>{prompt}</p></li>
      {answer && <li className="assistant"><strong>Assistant</strong>
        {busy ? <p>{answer}</p> : <AiMarkdown text={answer} />}
      </li>}
    </ol>}
    <p role="status" className="muted">{status}</p>
    {issue && <p role="alert" className="notice">{issue}</p>}
    {!busy && <QuestionSuggestions questions={assistantQuestions} select={value => { setDraft(value); composer.current?.focus() }} />}
    <form className="composer" onSubmit={event => void ask(event)}>
      <label htmlFor="quick-question">Question</label>
      <textarea id="quick-question" ref={composer} value={draft} maxLength={2048} required rows={3}
        readOnly={busy} onChange={event => setDraft(event.target.value)} />
      <div className="actions"><button className="primary" disabled={busy}>Send question</button>
        {busy && <button type="button" onClick={() => {
          stream.current?.abort(); stream.current = null; setBusy(false)
          setStatus("Response stopped. Any partial answer remains visible."); composer.current?.focus()
        }}>Stop response</button>}
      </div>
    </form>
  </section>
}
