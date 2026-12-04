import { expect, it, vi } from "vitest"
import { ApiError, problem, read, type Send } from "../shared/api/api"
import { prepareMutation } from "../shared/api/mutations"

it("maps field errors and correlation from a Problem Details response", async () => {
  const send: Send = async () => Response.json({ errors: { email: ["Invalid address."] } }, {
    status: 400, headers: { "Content-Type": "application/problem+json", "X-Correlation-ID": "ref-1" },
  })
  const error = await read(send, "/identity/register").catch((failure: unknown) => failure)
  expect(error).toBeInstanceOf(ApiError)
  expect(error).toMatchObject({ validationErrors: { email: ["Invalid address."] } })
  expect(problem(error)).toContain("Reference ref-1")
})

it("retains the original serialized payload and key for explicit reconciliation", async () => {
  const payload = { revision: 1 }
  const mutation = prepareMutation("/api/example", "PATCH", payload)
  payload.revision = 2
  const send = vi.fn<Send>()
  send.mockRejectedValueOnce(new Error("network"))
  send.mockResolvedValueOnce(new Response(null, { status: 204 }))
  await expect(mutation.submit(send)).rejects.toThrow("network")
  expect(send).toHaveBeenCalledTimes(1)
  await mutation.reconcile(send)
  const initial = send.mock.calls[0][1]
  const reconcile = send.mock.calls[1][1]
  expect(reconcile?.body).toBe('{"revision":1}')
  expect(new Headers(reconcile?.headers).get("Idempotency-Key")).toBe(new Headers(initial?.headers).get("Idempotency-Key"))
  expect(new Headers(initial?.headers).has("Idempotency-Reconcile")).toBe(false)
  expect(new Headers(reconcile?.headers).get("Idempotency-Reconcile")).toBe("true")
})
