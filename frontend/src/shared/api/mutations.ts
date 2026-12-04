import { json, read, type Send } from "./api"

// Use only with commands whose contract supports Idempotency-Reconcile.
export function prepareMutation<T>(path: string, method: "POST" | "PUT" | "PATCH" | "DELETE", payload?: unknown) {
  const request = json(method, payload)
  const key = crypto.randomUUID()
  const send = (transport: Send, signal?: AbortSignal, reconcile = false) => {
    const headers = new Headers(request.headers)
    headers.set("Idempotency-Key", key)
    if (reconcile) headers.set("Idempotency-Reconcile", "true")
    return read<T>(transport, path, { ...request, headers, signal })
  }
  return {
    submit: (transport: Send, signal?: AbortSignal) => send(transport, signal),
    reconcile: (transport: Send, signal?: AbortSignal) => send(transport, signal, true),
  }
}
