import { ApiError, read, type Send } from "../../shared/api/api"
import { executionPath, terminal, type Details, type Progress } from "./contracts"
import { consumeProgress } from "./progress"

export type Observation = "Connecting" | "Live" | "Reconnecting" | "Finished"

function wait(ms: number, signal: AbortSignal) {
  return new Promise<void>((resolve, reject) => {
    const abort = () => { clearTimeout(timer); reject(signal.reason) }
    const timer = setTimeout(() => { signal.removeEventListener("abort", abort); resolve() }, ms)
    signal.addEventListener("abort", abort, { once: true })
    if (signal.aborted) abort()
  })
}

function backoff(error: unknown, failures: number) {
  if (error instanceof ApiError && error.retryAfter) {
    const raw = error.retryAfter
    const delay = /^\d+$/.test(raw) ? Number(raw) * 1000 : Date.parse(raw) - Date.now()
    if (Number.isFinite(delay) && delay > 0) return Math.min(2147483647, Math.max(1000, delay))
  }
  return Math.min(15000, 500 * 2 ** failures)
}

export async function observe(send: Send, caseId: string, id: string, startAfter: number, signal: AbortSignal, handlers: {
  status: (status: Observation) => void; event: (event: Progress) => void; details: (details: Details) => void
}, delay = wait) {
  const path = executionPath(caseId, id)
  let cursor = startAfter
  let failures = 0
  let terminalRecovered = false
  let terminalSeen = false
  while (!signal.aborted) {
    let issue: unknown
    try {
      if (!terminalSeen) {
        terminalSeen = await consumeProgress(send, path + "/events", caseId, id, cursor, signal, event => {
          failures = 0
          cursor = event.sequence
          handlers.event(event)
        }, () => handlers.status("Live"))
      }
      signal.throwIfAborted()
      const details = await read<Details>(send, path, { signal })
      signal.throwIfAborted()
      handlers.details(details)
      if (terminalSeen || (terminal(details.execution.status.state) && terminalRecovered)) {
        handlers.status("Finished")
        return
      }
      terminalRecovered = terminal(details.execution.status.state)
    } catch (error) {
      if (signal.aborted) return
      if (error instanceof ApiError && ![408, 429, 500, 502, 503, 504].includes(error.status)) throw error
      issue = error
    }
    handlers.status("Reconnecting")
    await delay(backoff(issue, ++failures), signal)
  }
}
