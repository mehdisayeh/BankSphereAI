export type Send = (path: string, options?: RequestInit) => Promise<Response>
export type Page<T> = { items: T[]; nextOffset: number | null }
export type Conversation = {
  id: string; title: string; summary: string; revision: number
  createdAtUtc: string; lastActivityAtUtc: string; expiresAtUtc: string
}
export type Session = Omit<Conversation, "summary"> & { messages: { role: string; text: string }[] }
export type Answer = { answer: { answer: string; requiresHumanSupport: boolean }; revision: number }
export const states = ["Running", "AwaitingApproval", "NeedsMoreEvidence", "Completed", "Rejected", "Failed", "Cancelled"] as const
export type State = typeof states[number]
export type Execution = {
  status: { executionId: string; caseId: string; state: State; revision: number; route: string | null; failure: string | null; updatedAtUtc: string; currentStep?: string }
  caseVersion: number; startedAtUtc: string | null; correlationId: string | null
}
export type Details = {
  execution: Execution
  stages: { stage: string; conclusion: string; modelVersion: string; evidenceIds: string[] }[]
  evidence: { id: string; kind: string }[]
  approvals: { id: string; status: string; recommendation: string; createdAtUtc: string; expiresAtUtc: string; decidedBy: string | null; decidedAtUtc: string | null }[]
  report: null | {
    route: string; nextStep: string; policyVersion: string; draftedAtUtc: string; unavailableSources: string[]
    policyAssessment: null | { riskLevel: string; findings: string[]; recommendation: string }
  }
}
export type Progress = {
  sequence: number; caseId: string; executionId: string; correlationId: string | null
  occurredAtUtc: string; type: string; stage: string | null; tool: string | null; terminal: boolean; state: State
}
export const uuid = /^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i
export const terminal = (state: State) => state !== "Running" && state !== "AwaitingApproval"
export const sessions = "/api/ai/sessions"
export const sessionPath = (id: string) => sessions + "/" + encodeURIComponent(id)
export const executionsPath = (caseId: string) => "/api/investigations/" + encodeURIComponent(caseId) + "/executions"
export const executionPath = (caseId: string, id: string) => executionsPath(caseId) + "/" + encodeURIComponent(id)

export class ApiError extends Error {
  constructor(public status: number, public correlationId: string | null, public retryAfter: string | null) {
    super(({401: "Your session has ended. Sign in again.", 403: "Access denied.", 404: "This record is unavailable.", 409: "This record was changed. Review the latest version before trying again.", 429: "Too many requests. Try again shortly.", 503: "The service is temporarily unavailable."} as Record<number, string>)[status] ?? "The request could not be completed.")
  }
}

export function checked(response: Response) {
  if (!response.ok) throw new ApiError(response.status, response.headers.get("X-Correlation-ID"), response.headers.get("Retry-After"))
  return response
}

export async function read<T>(send: Send, path: string, options?: RequestInit): Promise<T> {
  const response = checked(await send(path, options))
  return response.status === 204 ? undefined as T : await response.json() as T
}

export function json(method: string, body?: unknown): RequestInit {
  return body === undefined ? { method } : { method, headers: { "Content-Type": "application/json" }, body: JSON.stringify(body) }
}

export function problem(error: unknown) {
  if (!(error instanceof ApiError)) return "Unable to reach the service. Check your connection and try again."
  const wait = error.retryAfter
  const retry = wait && /^\d+$/.test(wait) ? " Retry in " + wait + " seconds." : ""
  return error.message + retry + (error.correlationId ? " Reference " + error.correlationId + "." : "")
}
