export type AccountSummary = {
  id: string; accountNumber: string; iban: string | null; bic: string | null; type: string; status: string
  productCode: string; productName: string; currency: string; customerOwnershipType: string | null
}
export type Restriction = { id: string; type: string; reason: string; effectiveAtUtc: string; expiresAtUtc: string | null; removedAtUtc: string | null }
export type Account = Omit<AccountSummary, "customerOwnershipType"> & {
  primaryOwnerId: string; branchId: string; purpose: string; dailyTransactionLimit: number; monthlyTransactionLimit: number
  openedAtUtc: string; activatedAtUtc: string | null; closedAtUtc: string | null; version: number
  owners: { customerId: string; type: string; fromUtc: string; toUtc: string | null }[]
  restrictions: Restriction[]
}
export type Balance = { bookedBalance: number; availableBalance: number; pendingAmount: number; currency: string; asOfUtc: string; source: string; ledgerReference: string }
export type History = { id: string; previousStatus: string; newStatus: string; reason: string; changedBy: string; changedAtUtc: string; action: string | null; restrictionId: string | null; version: number | null }
type Catalog = { source: string; values: { code: string; name: string; type?: string | null; currency?: string | null }[] }
export type AccountReference = {
  accountTypes: string[]; accountStatuses: string[]; currencies: { code: string; fractionDigits: number }[]
  products: Catalog; branches: Catalog
}
export const catalogReady = (catalog: Catalog) => ["configured", "synthetic-development"].includes(catalog.source) && catalog.values.length > 0
export const activeRestriction = (entry: Restriction, now: number) => !entry.removedAtUtc && Date.parse(entry.effectiveAtUtc) <= now &&
  (!entry.expiresAtUtc || Date.parse(entry.expiresAtUtc) > now)

export function canClose(account: Account, balance: Balance | undefined, now: number) {
  if (!balance || balance.source !== "AuthoritativeLedger" || balance.currency !== account.currency) return false
  const age = now - Date.parse(balance.asOfUtc)
  return age >= 0 && age <= 300000 && balance.bookedBalance === 0 && balance.availableBalance === 0 && balance.pendingAmount === 0
}
