export type CustomerSummary = {
  id: string; customerNumber: string; displayName: string; type: string; segment: string; status: string; kycStatus: string
}
export type Individual = { legalFirstName: string; legalLastName: string; preferredName: string | null; dateOfBirth: string; placeOfBirth: string; countryOfBirth: string; nationality: string }
export type Corporate = { registeredBusinessName: string; registrationNumber: string; incorporationDate: string; industry: string; legalForm: string; registrationCountry: string }
export type Financial = { occupation: string; employmentStatus: string; employerName: string | null; industry: string | null; annualIncomeRange: string; sourceOfFunds: string; sourceOfWealth: string; expectedAccountActivity: string }
export type Customer = Omit<CustomerSummary, "displayName"> & {
  individual: Individual | null; corporate: Corporate | null; financial: Financial; createdAtUtc: string; version: number
  onboardingChannel: string; language: string; communicationChannel: string
  contacts: { type: string; value: string; verified: boolean }[]
  addresses: { type: string; street: string; city: string; region: string | null; postalCode: string; country: string; fromUtc: string; toUtc: string | null }[]
  documents: { id: string; type: string; country: string; issueDate: string; expiryDate: string; verified: boolean }[]
  taxResidencyCountries: string[]; additionalNationalities: string[]
}
export type CustomerReference = {
  customerTypes: string[]; customerSegments: string[]; customerStatuses: string[]; kycStatuses: string[]
  employmentStatuses: string[]; countries: string[]
}
