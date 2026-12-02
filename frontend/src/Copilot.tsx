import { useEffect, useRef, useState, type FormEvent } from "react"
import { checked, json, problem, uuid, type Send } from "./api"
import { Citations, type Citation } from "./Knowledge"
import { DateLabel } from "./shared"

const entityTypes = {
  Customer: "Customer", Account: "Bank account", Transaction: "Transaction",
  FraudInvestigation: "Fraud investigation", CreditApplication: "Credit application", ComplianceCase: "Compliance case"
}
export type EntityContext = { entityType: keyof typeof entityTypes; entityId: string }
type Evidence = { entityId: string; amount: number; currency: string; occurredAtUtc: string }
type Result = { evidenceStatus: string; policyStatus: string; advisory: string; suggestedQuestions: string[] }

async function consume(send: Send, context: EntityContext, question: string, signal: AbortSignal,
  onEvent: (event: string, data: unknown) => void) {
  const request = json("POST", { ...context, question })
  const headers = new Headers(request.headers)
  headers.set("Accept", "text/event-stream")
  const response = checked(await send("/api/ai/copilot/stream", { ...request, headers, signal }))
  if (!response.body || !response.headers.get("Content-Type")?.toLowerCase().startsWith("text/event-stream"))
    throw new Error("Invalid stream")
  const reader = response.body.pipeThrough(new TextDecoderStream()).getReader()
  const abort = () => { void reader.cancel().catch(() => undefined) }
  signal.addEventListener("abort", abort, { once: true })
  let buffer = ""
  try {
    while (!signal.aborted) {
      const { done, value } = await reader.read()
      signal.throwIfAborted()
      if (done) throw new Error("Incomplete stream")
      buffer += value
      let separator = buffer.match(/\r?\n\r?\n/)
      while (separator?.index !== undefined) {
        if (separator.index > 65536) throw new Error("Event exceeds the supported size")
        const lines = buffer.slice(0, separator.index).split(/\r?\n/)
        buffer = buffer.slice(separator.index + separator[0].length)
        const event = lines.find(line => line.startsWith("event:"))?.slice(6).trim()
        const data = lines.filter(line => line.startsWith("data:")).map(line => line.slice(5)).join("\n")
        if (event === "error") throw new Error("Copilot stream failed")
        if (event && ["status", "evidence", "citation", "done"].includes(event)) onEvent(event, JSON.parse(data))
        if (event === "done") return
        separator = buffer.match(/\r?\n\r?\n/)
      }
      if (buffer.length > 65536) throw new Error("Event exceeds the supported size")
    }
  } finally {
    signal.removeEventListener("abort", abort)
    await reader.cancel().catch(() => undefined)
    reader.releaseLock()
  }
}

export function Copilot({ send, context }: { send: Send; context?: EntityContext }) {
  return <CopilotPanel key={context ? context.entityType + ":" + context.entityId : "select"} send={send} context={context} />
}

function CopilotPanel({ send, context }: { send: Send; context?: EntityContext }) {
  const active = useRef<AbortController | null>(null)
  const [busy, setBusy] = useState(false)
  const [status, setStatus] = useState("")
  const [error, setError] = useState("")
  const [question, setQuestion] = useState("")
  const [evidence, setEvidence] = useState<Evidence | null>(null)
  const [citations, setCitations] = useState<Citation[]>([])
  const [result, setResult] = useState<Result | null>(null)
  useEffect(() => () => active.current?.abort(), [])

  async function ask(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (active.current) return
    const form = new FormData(event.currentTarget)
    const entity = context ?? { entityType: String(form.get("entityType")) as EntityContext["entityType"],
      entityId: String(form.get("entityId")).trim() }
    if (!uuid.test(entity.entityId) || !question.trim()) {
      setError("Enter a valid entity ID and a question."); return
    }
    const controller = new AbortController()
    active.current = controller
    setBusy(true); setStatus("Connecting..."); setError(""); setResult(null); setEvidence(null); setCitations([])
    try {
      await consume(send, entity, question.trim(), controller.signal, (name, data) => {
        if (name === "status") {
          const stage = (data as { stage: string }).stage
          setStatus(stage === "checking_evidence" ? "Checking entity evidence..." : "Checking policy evidence...")
        }
        if (name === "evidence") setEvidence(data as Evidence)
        if (name === "citation") setCitations(items => [...items, data as Citation])
        if (name === "done") { setResult(data as Result); setStatus("") }
      })
    } catch (error) {
      if (!controller.signal.aborted) { setError(problem(error)); setStatus("") }
    } finally {
      if (active.current === controller) { active.current = null; setBusy(false) }
    }
  }

  return <section className="panel detail" aria-label="Contextual Copilot">
    <h2>Contextual Copilot</h2>
    <p>Ask for policy guidance about the selected entity. Keep customer and account details out of the question.</p>
    <form className="policy-form" onSubmit={event => void ask(event)}>
      {context ? <p>{entityTypes[context.entityType]} ? {context.entityId}</p> : <>
        <label>Entity type<select name="entityType" disabled={busy}>
          {Object.entries(entityTypes).map(([type, label]) => <option key={type} value={type}>{label}</option>)}
        </select></label>
        <label>Entity ID<input name="entityId" required maxLength={36} disabled={busy} /></label>
      </>}
      <label>Contextual question<textarea value={question} onChange={event => setQuestion(event.target.value)} maxLength={1000} required disabled={busy} /></label>
      <div className="actions"><button className="primary" disabled={busy}>Ask Copilot</button>
        {busy && <button type="button" onClick={() => {
          active.current?.abort(); active.current = null; setBusy(false); setStatus("Request cancelled.")
          setEvidence(null); setCitations([])
        }}>Cancel request</button>}</div>
    </form>
    {status && <p role="status">{status}</p>}
    {error && <p role="alert" className="notice">{error}</p>}
    {evidence && <dl aria-label="Authorized synthetic transaction evidence">
      <dt>Transaction reference</dt><dd>{evidence.entityId}</dd>
      <dt>Amount</dt><dd>{evidence.amount} {evidence.currency}</dd>
      <dt>Occurred</dt><dd><DateLabel value={evidence.occurredAtUtc} /></dd>
    </dl>}
    {result && <div>
      {result.evidenceStatus === "unavailable" && <p>Approved entity evidence is unavailable.</p>}
      <p>{result.advisory}</p>
      {result.suggestedQuestions.map(item => <button key={item} type="button" onClick={() => setQuestion(item)}>{item}</button>)}
    </div>}
    <Citations citations={citations} />
  </section>
}
