import { describe, expect, it, vi } from "vitest"
import { observe } from "../features/investigations/observe"
import type { Send } from "../shared/api/api"
import type { Progress, State } from "../features/investigations/contracts"

const caseId = "case-one"
const id = "execution-one"
const event = (sequence: number, done = false): Progress => ({ caseId, executionId: id, sequence,
  correlationId: "correlation", occurredAtUtc: "2026-12-02T12:00:00Z", type: done ? "workflow.completed" : "stage.started",
  stage: "Transaction", tool: null, terminal: done, state: done ? "Completed" : "Running" })
const frame = (item: Progress) => "id: " + item.sequence + "\r\nevent: " + item.type + "\r\ndata: " + JSON.stringify(item) + "\r\n\r\n"
const stream = (...items: Progress[]) => {
  const bytes = new TextEncoder().encode(": connected\r\n\r\n" + items.map(frame).join(""))
  return new Response(new ReadableStream({ start(controller) {
    for (let offset = 0; offset < bytes.length; offset += 17) controller.enqueue(bytes.slice(offset, offset + 17))
    controller.close()
  } }), { headers: { "Content-Type": "text/event-stream" } })
}
const detail = (state: State) => Response.json({ execution: { status: { state } } })
const now = async () => undefined

describe("workflow SSE", () => {
  it("resumes after EOF with the last processed ID and deduplicates replay", async () => {
    let connections = 0
    const send = vi.fn<Send>(async (path, options) => {
      if (!path.endsWith("/events")) return detail(connections === 1 ? "Running" : "Completed")
      connections++
      expect(new Headers(options?.headers).get("Last-Event-ID")).toBe(connections === 1 ? null : "12")
      return connections === 1 ? stream(event(12)) : stream(event(12), event(10), event(20, true))
    })
    const handlers = { status: vi.fn(), event: vi.fn(), details: vi.fn() }
    await observe(send, caseId, id, 0, new AbortController().signal, handlers, now)
    expect(handlers.event.mock.calls.map(([item]) => item.sequence)).toEqual([12, 20])
    expect(handlers.status).toHaveBeenCalledWith("Reconnecting")
    expect(handlers.status).toHaveBeenLastCalledWith("Finished")
  })

  it("stops reconnecting on lost access", async () => {
    const send = vi.fn<Send>(async () => new Response(null, { status: 404 }))
    await expect(observe(send, caseId, id, 0, new AbortController().signal,
      { status: vi.fn(), event: vi.fn(), details: vi.fn() }, now)).rejects.toMatchObject({ status: 404 })
    expect(send).toHaveBeenCalledTimes(1)
  })

  it("aborts only the observer GET and ends on disconnect", async () => {
    const controller = new AbortController()
    const send = vi.fn<Send>(async (_, options) => {
      expect(options?.signal).toBe(controller.signal)
      expect(options?.method).toBeUndefined()
      return new Promise((_, reject) => {
        controller.signal.addEventListener("abort", () => reject(controller.signal.reason), { once: true })
      })
    })
    const observation = observe(send, caseId, id, 0, controller.signal, { status: vi.fn(), event: vi.fn(), details: vi.fn() }, now)
    controller.abort()
    await observation
    expect(send).toHaveBeenCalledTimes(1)
  })

  it("cancels a connected body reader without a workflow mutation or reconnect", async () => {
    const controller = new AbortController()
    const cancel = vi.fn()
    let markLive!: () => void
    const live = new Promise<void>(resolve => { markLive = resolve })
    const send = vi.fn<Send>(async () => new Response(new ReadableStream({ cancel }),
      { headers: { "Content-Type": "text/event-stream" } }))
    const observation = observe(send, caseId, id, 0, controller.signal,
      { status: state => { if (state === "Live") markLive() }, event: vi.fn(), details: vi.fn() }, now)
    await live
    controller.abort()
    await observation
    expect(cancel).toHaveBeenCalledOnce()
    expect(send.mock.calls.map(([path, options]) => [path, options?.method]))
      .toEqual([["/api/investigations/" + caseId + "/executions/" + id + "/events", undefined]])
  })

  it("recovers a terminal snapshot when a legacy record has no events", async () => {
    const send = vi.fn<Send>(async path => path.endsWith("/events") ? stream() : detail("Cancelled"))
    const handlers = { status: vi.fn(), event: vi.fn(), details: vi.fn() }
    await observe(send, caseId, id, 0, new AbortController().signal, handlers, now)
    expect(handlers.event).not.toHaveBeenCalled()
    expect(handlers.details).toHaveBeenCalledTimes(2)
    expect(handlers.status).toHaveBeenLastCalledWith("Finished")
  })
})
