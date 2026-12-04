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
export const terminal = (state: State) => state !== "Running" && state !== "AwaitingApproval"
export const executionsPath = (caseId: string) => "/api/investigations/" + encodeURIComponent(caseId) + "/executions"
export const executionPath = (caseId: string, id: string) => executionsPath(caseId) + "/" + encodeURIComponent(id)
