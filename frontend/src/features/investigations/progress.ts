import { checked, type Send } from "../../shared/api/api"
import type { Progress } from "./contracts"

const eventTypes = new Set([
  "workflow.started", "workflow.resumed", "stage.started", "stage.completed", "tool.started", "tool.completed",
  "evidence.collected", "approval.required", "workflow.completed", "workflow.rejected",
  "workflow.evidence_requested", "workflow.failed", "workflow.cancelled"
])

export async function consumeProgress(send: Send, path: string, caseId: string, executionId: string,
  initialCursor: number, signal: AbortSignal, receive: (event: Progress) => void, connected: () => void) {
  const response = checked(await send(path, { headers: { Accept: "text/event-stream",
    ...(initialCursor ? { "Last-Event-ID": String(initialCursor) } : {}) }, signal }))
  if (!response.body || !response.headers.get("Content-Type")?.toLowerCase().startsWith("text/event-stream")) {
    throw new Error("Invalid event response")
  }

  if (signal.aborted) { await response.body.cancel(); return false }
  connected()
  const reader = response.body.pipeThrough(new TextDecoderStream()).getReader()
  const abort = () => { void reader.cancel().catch(() => undefined) }
  signal.addEventListener("abort", abort, { once: true })
  let cursor = initialCursor
  let pending = ""
  let id = ""
  let type = ""
  let data: string[] = []
  let dataLength = 0
  try {
    while (!signal.aborted) {
      const chunk = await reader.read()
      if (signal.aborted || chunk.done) return false
      pending += chunk.value
      let newline = pending.indexOf("\n")
      while (newline >= 0) {
        const line = pending.slice(0, newline).replace(/\r$/, "")
        pending = pending.slice(newline + 1)
        if (!line) {
          const sequence = /^\d+$/.test(id) ? Number(id) : NaN
          if (data.length && eventTypes.has(type) && Number.isSafeInteger(sequence) && sequence > cursor) {
            const event = JSON.parse(data.join("\n")) as Progress
            if (event.sequence !== sequence || event.type !== type || event.caseId !== caseId || event.executionId !== executionId) {
              throw new Error("Event identity mismatch")
            }
            cursor = sequence
            receive(event)
            if (event.terminal) return true
          }
          id = ""; type = ""; data = []; dataLength = 0
        } else {
          const colon = line.indexOf(":")
          const field = line.slice(0, colon < 0 ? undefined : colon)
          const value = colon < 0 ? "" : line.slice(colon + 1).replace(/^ /, "")
          if (field === "id") id = value
          if (field === "event") type = value
          if (field === "data") { dataLength += value.length + 1; data.push(value) }
        }
        if (dataLength > 65536 || line.length > 65536) throw new Error("Event exceeds the supported size")
        newline = pending.indexOf("\n")
      }
      if (pending.length > 65536) throw new Error("Event line exceeds the supported size")
    }
    return false
  } finally {
    signal.removeEventListener("abort", abort)
    await reader.cancel().catch(() => undefined)
    reader.releaseLock()
  }
}
