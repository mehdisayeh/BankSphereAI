export type Send = (path: string, options?: RequestInit) => Promise<Response>
export type Page<T> = { items: T[]; nextOffset: number | null }
export const uuid = /^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i

export class ApiError extends Error {
  code?: string
  validationErrors: Record<string, string[]> = {}
  constructor(public status: number, public correlationId: string | null, public retryAfter: string | null) {
    super(({401: "Your session has ended. Sign in again.", 403: "Access denied.", 404: "This record is unavailable.", 400: "Review the submitted fields and try again.", 412: "This record was changed. Review the latest version before trying again.", 409: "This record was changed. Review the latest version before trying again.", 429: "Too many requests. Try again shortly.", 503: "The service is temporarily unavailable."} as Record<number, string>)[status] ?? "The request could not be completed.")
  }
}

export function checked(response: Response) {
  if (!response.ok) throw new ApiError(response.status, response.headers.get("X-Correlation-ID"), response.headers.get("Retry-After"))
  return response
}

export async function ensure(response: Response) {
  if (response.ok || !response.headers.get("Content-Type")?.includes("application/problem+json")) return checked(response)
  const error = new ApiError(response.status, response.headers.get("X-Correlation-ID"), response.headers.get("Retry-After"))
  const body: unknown = await response.json().catch(() => undefined)
  if (body && typeof body === "object") {
    if ("code" in body && typeof body.code === "string") error.code = body.code
    else if ("title" in body && body.title === "monitoring.source_unavailable") error.code = body.title
    if ("errors" in body && body.errors && typeof body.errors === "object") {
      error.validationErrors = Object.fromEntries(Object.entries(body.errors).filter((entry): entry is [string, string[]] =>
        Array.isArray(entry[1]) && entry[1].every(value => typeof value === "string")))
    }
  }
  throw error
}

export async function read<T>(send: Send, path: string, options?: RequestInit): Promise<T> {
  const response = await ensure(await send(path, options))
  return response.status === 204 ? undefined as T : await response.json() as T
}

export function json(method: string, body?: unknown): RequestInit {
  return body === undefined ? { method } : { method, headers: { "Content-Type": "application/json" }, body: JSON.stringify(body) }
}

export function problem(error: unknown) {
  if (!(error instanceof ApiError)) return "Unable to reach the service. Check your connection and try again."
  const wait = error.retryAfter
  const retryTime = wait && !/^\d+$/.test(wait) ? Date.parse(wait) : NaN
  const retry = wait && /^\d+$/.test(wait) ? " Retry in " + wait + " seconds."
    : Number.isFinite(retryTime) ? " Retry after " + new Date(retryTime).toLocaleString() + "." : ""
  const outcomeMessages: Record<string, string> = {
    "idempotency.payload_mismatch": "The original request used a different payload.",
    "idempotency.in_progress": "The original request is still in progress.",
    "idempotency.outcome_missing": "The original outcome is missing or expired.",
    "approval.separation_of_duties": "The workflow requester cannot review their own report.",
    "monitoring.source_unavailable": "The monitoring source is temporarily unavailable.",
    "credit.policy_unavailable": "The financial calculation policy is unavailable. No assessment was recorded.",
    "credit.income_required": "The configured assessment requires nonzero declared income.",
    "credit.separation": "The assessor and reviewer must be different.",
    "compliance.decision_prerequisites": "An active review, KYC, documents and risk assessment are required.",
    "compliance.diligence": "Approval requires due diligence and enhanced diligence for high risk.",
    "fraud.decision_required": "A human decision is required before resolution.",
    "fraud.duplicate_active": "An active investigation already exists for this transaction and category.",
    "fraud.provenance": "Manual investigations require an authorized synthetic transaction.",
    "account.eligibility": "Recent verified customer and compliance eligibility is required.",
    "account.closure_balance": "Closure requires a recent authoritative zero balance.",
    "account.restricted": "Remove active restrictions before activation.",
    "account.transition": "This lifecycle transition is unavailable in the current state.",
    "customer.age": "Individual onboarding requires an age from 18 to 120.",
    "customer.closed": "A closed customer record cannot be edited."
  }
  const message = error.code && Object.hasOwn(outcomeMessages, error.code) ? outcomeMessages[error.code] : error.message
  return message + retry + (error.correlationId ? " Reference " + error.correlationId + "." : "")
}
