import { ensure, json, type Send } from "./api"

export async function aiStream(send: Send, path: string, body: unknown, signal: AbortSignal,
  onEvent: (name: string, data: unknown) => void) {
  const request = json("POST", body)
  const headers = new Headers(request.headers)
  headers.set("Accept", "text/event-stream")
  const response = await ensure(await send(path, { ...request, headers, signal }))
  if (!response.body || !response.headers.get("Content-Type")?.toLowerCase().startsWith("text/event-stream"))
    throw new Error("Invalid stream")
  const reader = response.body.pipeThrough(new TextDecoderStream()).getReader()
  const abort = () => { void reader.cancel().catch(() => undefined) }
  signal.addEventListener("abort", abort, { once: true })
  let buffer = ""
  try {
    while (true) {
      signal.throwIfAborted()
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
        if (event === "error") throw new Error("AI stream failed")
        if (event && data) onEvent(event, JSON.parse(data))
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
