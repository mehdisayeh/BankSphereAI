import { useEffect, useRef, useState, type FormEvent } from "react"
import { problem, uuid, type Send } from "../../shared/api/api"
import { RouteLink } from "../../app/Shell"
import { aiStream } from "../../shared/api/aiStream"
import { AiMarkdown, Citations, QuestionSuggestions, type Citation } from "../../shared/ui/AiResponse"
import { StatusBadge } from "../../shared/ui/components"
import { DateLabel } from "../../shared/shared"

const entityTypes = {
  Customer: "Customer", Account: "Bank account", Transaction: "Transaction",
  FraudInvestigation: "Fraud investigation", CreditApplication: "Credit application", ComplianceCase: "Compliance case"
}
export type EntityContext = { entityType: keyof typeof entityTypes; entityId: string }
type Evidence = { entityType: string; entityId: string; amount: number; currency: string; occurredAtUtc: string }
type Result = { evidenceStatus: string; policyStatus: string; advisory: string; suggestedQuestions: string[] }

const suggestions: Record<EntityContext["entityType"], string> = {
  Customer: "What policy governs customer due diligence?",
  Account: "When does policy require review of an account restriction?",
  Transaction: "What checks does policy recommend for an unusual transaction?",
  FraudInvestigation: "What evidence should an investigator review before escalation?",
  CreditApplication: "What documentation does the credit review policy require?",
  ComplianceCase: "When does policy require enhanced due diligence?",
}

export function Copilot({ send, context, inDrawer = false }: { send: Send; context?: EntityContext; inDrawer?: boolean }) {
  return <CopilotPanel key={context ? context.entityType + ":" + context.entityId : "select"} send={send} context={context} inDrawer={inDrawer} />
}

function CopilotPanel({ send, context, inDrawer }: { send: Send; context?: EntityContext; inDrawer: boolean }) {
  const composer = useRef<HTMLTextAreaElement>(null)
  const [entityType, setEntityType] = useState<EntityContext["entityType"]>(context?.entityType ?? "Customer")
  const active = useRef<AbortController | null>(null)
  const [busy, setBusy] = useState(false)
  const [status, setStatus] = useState("")
  const [error, setError] = useState("")
  const [question, setQuestion] = useState("")
  const [evidence, setEvidence] = useState<Evidence | null>(null)
  const [citations, setCitations] = useState<Citation[]>([])
  const [result, setResult] = useState<Result | null>(null)
  useEffect(() => () => active.current?.abort(), [])

  function clearReply() {
    setStatus(""); setError(""); setResult(null); setEvidence(null); setCitations([])
  }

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
    clearReply(); setBusy(true); setStatus("Connecting...")
    try {
      await aiStream(send, "/api/ai/copilot/stream", { ...entity, question: question.trim() }, controller.signal, (name, data) => {
        if (name === "status") {
          const stage = (data as { stage: string }).stage
          setStatus(stage === "checking_evidence" ? "Checking entity evidence..." : "Checking policy evidence...")
        }
        if (name === "evidence") {
          const item = data as Evidence
          if (item?.entityType === "Transaction" && uuid.test(item.entityId) &&
            (entity.entityType === "FraudInvestigation" || (entity.entityType === "Transaction" &&
              item.entityId.toLowerCase() === entity.entityId.toLowerCase()))) setEvidence(item)
        }
        if (name === "citation") setCitations(items => [...items, data as Citation])
        if (name === "done") {
          const answer = data as Result
          if (answer.evidenceStatus !== "available") setEvidence(null)
          setResult(answer); setStatus("Advisory response ready.")
        }
      })
    } catch (error) {
      if (!controller.signal.aborted) { setError(problem(error)); setStatus(""); setEvidence(null); setCitations([]) }
    } finally {
      if (active.current === controller) { active.current = null; setBusy(false) }
    }
  }

  return <section className={inDrawer ? "ai-copilot" : "panel detail ai-copilot"} aria-label="Contextual Copilot">
    {!inDrawer && <h2>Contextual Copilot</h2>}
    <p>Advisory policy guidance. Keep customer and account details out of the question.</p>
    <form className="policy-form" onSubmit={event => void ask(event)}>
      {context ? <p>{entityTypes[context.entityType]} · <code>{context.entityId}</code></p> : <>
        <label>Entity type<select name="entityType" disabled={busy} value={entityType}
          onChange={event => { clearReply(); setEntityType(event.target.value as EntityContext["entityType"]) }}>
          {Object.entries(entityTypes).map(([type, label]) => <option key={type} value={type}>{label}</option>)}
        </select></label>
        <label>Entity ID<input name="entityId" required maxLength={36} disabled={busy} onChange={clearReply} /></label>
      </>}
      {!busy && !result && <QuestionSuggestions questions={[suggestions[entityType]]}
        select={value => { setQuestion(value); composer.current?.focus() }} />}
      <label>Contextual question<textarea ref={composer} value={question} onChange={event => setQuestion(event.target.value)} maxLength={1000} required readOnly={busy} /></label>
      <div className="actions"><button className="primary" disabled={busy}>Ask Copilot</button>
        {busy && <button type="button" onClick={() => {
          active.current?.abort(); active.current = null; setBusy(false); setStatus("Request cancelled.")
          setEvidence(null); setCitations([]); composer.current?.focus()
        }}>Cancel request</button>}</div>
    </form>
    {status && <p role="status">{status}</p>}
    {error && <p role="alert" className="notice">{error}</p>}
    {evidence && <dl aria-label="Authorized synthetic transaction evidence">
      <dt>Transaction reference</dt><dd><RouteLink view="transaction" id={evidence.entityId}><code>{evidence.entityId}</code></RouteLink></dd>
      <dt>Amount</dt><dd>{evidence.amount} {evidence.currency}</dd>
      <dt>Occurred</dt><dd><DateLabel value={evidence.occurredAtUtc} /></dd>
    </dl>}
    {result && <div>
      {!evidence && <p>Approved entity evidence is unavailable.</p>}
      {result.evidenceStatus === "available" && evidence && <StatusBadge tone="positive">Approved synthetic evidence available</StatusBadge>}
      <p className="muted">{result.policyStatus === "supported" ? "Policy sources support this response."
        : result.policyStatus === "insufficient_evidence" ? "Insufficient policy evidence." : "Policy evidence is unavailable."}</p>
      <AiMarkdown text={result.advisory} />
      {result.suggestedQuestions.length > 0 && <QuestionSuggestions questions={result.suggestedQuestions}
        select={value => { setQuestion(value); composer.current?.focus() }} />}
    </div>}
    <Citations citations={citations} />
  </section>
}
