export type Money = { amount: number; currency: { code: string } }
export type CreditStatus = {
  id: string; applicationNumber: string; customerId: string; status: string; productId: string; purpose: string
  requestedAmount: number; currency: string; termMonths: number; submittedAtUtc: string | null
  reviewedAtUtc: string | null; assignedOfficer: string | null; version: number
}
export type CreditSummary = {
  id: string; applicationNumber: string; customerId: string; status: string; loanProductId: string; loanPurpose: string
  requestedAmount: number; currency: string; termMonths: number; submittedAtUtc: string | null; assignedCreditOfficerId: string | null
}
type Evidence = { id: string; type: string; protectedReference: string }
export type Factor = { id: string; code: string; rationale: string; evidenceReference: string }
export type CreditDetails = {
  id: string; applicationNumber: string; customerId: string; loanProductId: string; loanPurpose: string; requestedAmount: Money
  requestedTermMonths: number; status: string; submissionChannel: string; createdAtUtc: string; updatedAtUtc: string
  submittedAtUtc: string | null; reviewedAtUtc: string | null; assignedCreditOfficerId: string | null; version: number
  financial: {
    employmentType: string; declaredMonthlyIncome: Money; declaredMonthlyExpenses: Money
    existingMonthlyDebtPayments: Money; housingExpenses: Money
  }
  incomeSources: { id: string; type: string; monthlyAmount: number; currencyCode: string; evidenceReference: string }[]
  existingDebts: { id: string; lenderReference: string; outstandingAmount: number; monthlyPayment: number; currencyCode: string }[]
  obligations: { id: string; type: string; monthlyAmount: number; currencyCode: string }[]
  collateral: (Evidence & { declaredValue: number; currencyCode: string })[]
  documents: (Evidence & { addedAtUtc: string; actor: string | null })[]
  assessments: { id: string; assessor: string; policyVersion: string; debtToIncomeRatio: number; disposableMonthlyIncome: number
    currencyCode: string; assessedAtUtc: string; riskFactors: Factor[] }[]
  recommendations: { id: string; recommendation: string; rationale: string; evidenceReference: string; actor: string; atUtc: string }[]
  reviewRequests: { id: string; reviewer: string; reason: string; requestedAtUtc: string; completedAtUtc: string | null }[]
  decisionHistory: { id: string; status: string; rationale: string; evidenceReference: string; actor: string; atUtc: string }[]
  statusHistory: { id: string; previousStatus: string; newStatus: string; actor: string; reason: string; atUtc: string }[]
}
export type CreditReference = {
  statuses: string[]; recommendations: string[]
  products: { source: string; values: { code: string; name: string; currency?: string | null }[] }
}
export const referencePath = "/reference-data/creditassessment"
export const creditStatuses = ["Draft", "Submitted", "AwaitingDocuments", "Assessing", "AwaitingHumanReview", "Approved", "Rejected", "Withdrawn"]
