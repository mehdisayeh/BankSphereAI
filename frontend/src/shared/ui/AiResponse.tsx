import { memo, useId } from "react"
import Markdown from "react-markdown"
import { RouteLink } from "../../app/Shell"
import { uuid } from "../api/api"

export const AiMarkdown = memo(function AiMarkdown({ text }: { text: string }) {
  return <div className="ai-markdown"><Markdown skipHtml disallowedElements={["img", "a"]} unwrapDisallowed>{text}</Markdown></div>
})

export type Citation = { chunkId: string; documentId: string; source: string; version: string; location: string; quote: string }

export function Citations({ citations }: { citations: Citation[] }) {
  const id = useId()
  if (!citations.length) return null
  return <section className="ai-citations" aria-labelledby={id}>
    <h3 id={id}>Policy citations</h3>
    <ol aria-label="Policy citations">{citations.map((item, index) => <li key={item.chunkId + ":" + index}>
      <strong>{item.source} v{item.version} · {item.location}</strong>
      <blockquote>{item.quote}</blockquote>
      {uuid.test(item.documentId) && <RouteLink view="knowledge" id={item.documentId}>Open current document record</RouteLink>}
    </li>)}</ol>
  </section>
}

export function QuestionSuggestions({ questions, select }: { questions: readonly string[]; select: (question: string) => void }) {
  return <div className="actions ai-suggestions" role="group" aria-label="Suggested questions">
    {[...new Set(questions)].map(question => <button key={question} type="button" onClick={() => select(question)}>{question}</button>)}
  </div>
}
