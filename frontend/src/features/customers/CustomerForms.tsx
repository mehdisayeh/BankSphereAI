import { useState } from "react"
import { json, problem, read, type Send } from "../../shared/api/api"
import { Choices, fields } from "../../shared/banking/Fields"
import { Mutation } from "../../shared/banking/Mutation"
import { Button, Dialog, ErrorState, Input, Select } from "../../shared/ui/components"
import type { Customer, CustomerReference } from "./contracts"

function CountryList({ name, label, countries, required }: { name: string; label: string; countries: string[]; required?: boolean }) {
  return <Select label={label} name={name} multiple required={required} size={5}>
    {countries.map(country => <option key={country}>{country}</option>)}
  </Select>
}

export function CreateCustomer({ send, reference, close, complete }: {
  send: Send; reference: CustomerReference; close: () => void; complete: (customer: Customer) => void
}) {
  const [type, setType] = useState(reference.customerTypes[0])
  const [validation, setValidation] = useState("")
  const today = new Date()
  const birthLimit = (years: number) => {
    const limit = new Date(today)
    limit.setUTCFullYear(limit.getUTCFullYear() - years)
    return limit.toISOString().slice(0, 10)
  }
  const country = (name: string, label: string) => <Choices name={name} label={label} values={reference.countries} required />
  return <Dialog title="Create customer" close={close}>
    <Mutation<Customer> send={send} path="/customers" complete={complete}>{submit => <form className="policy-form" onSubmit={event => {
      event.preventDefault()
      const data = fields(event.currentTarget)
      const formData = new FormData(event.currentTarget)
      const taxResidencyCountries = formData.getAll("taxResidencyCountries")
      if (!taxResidencyCountries.length) { setValidation("Select at least one tax residence."); return }
      setValidation("")
      submit({
        type, segment: data.segment, individual: type === "Individual" ? {
          legalFirstName: data.legalFirstName, legalLastName: data.legalLastName, preferredName: data.preferredName || null,
          dateOfBirth: data.dateOfBirth, placeOfBirth: data.placeOfBirth, countryOfBirth: data.countryOfBirth, nationality: data.nationality,
        } : null,
        corporate: type === "LegalEntity" ? {
          registeredBusinessName: data.registeredBusinessName, registrationNumber: data.registrationNumber,
          incorporationDate: data.incorporationDate, industry: data.corporateIndustry, legalForm: data.legalForm, registrationCountry: data.registrationCountry,
        } : null,
        financial: {
          occupation: data.occupation, employmentStatus: data.employmentStatus, employerName: data.employerName || null,
          industry: data.industry || null, annualIncomeRange: data.annualIncomeRange, sourceOfFunds: data.sourceOfFunds,
          sourceOfWealth: data.sourceOfWealth, expectedAccountActivity: data.expectedAccountActivity,
        },
        residence: { street: data.street, city: data.city, region: data.region || null, postalCode: data.postalCode, country: data.country },
        email: data.email, phone: data.phone || null, onboardingChannel: data.onboardingChannel,
        preferredLanguage: data.preferredLanguage, preferredCommunicationChannel: data.preferredCommunicationChannel,
        taxResidencyCountries, additionalNationalities: formData.getAll("additionalNationalities"),
      })
    }}>
      {validation && <ErrorState>{validation}</ErrorState>}
      <Select label="Customer type" value={type} onChange={event => setType(event.target.value)}>
        {reference.customerTypes.map(value => <option key={value}>{value}</option>)}
      </Select>
      <Choices name="segment" label="Customer segment" values={reference.customerSegments} required />
      <fieldset className="banking-form-group"><legend>{type === "Individual" ? "Personal information" : "Corporate information"}</legend>
        {type === "Individual" ? <>
          <Input name="legalFirstName" label="Legal first name" required /><Input name="legalLastName" label="Legal last name" required />
          <Input name="preferredName" label="Preferred name" /><Input name="dateOfBirth" label="Date of birth" type="date" min={birthLimit(120)} max={birthLimit(18)} required />
          <Input name="placeOfBirth" label="Place of birth" required />{country("countryOfBirth", "Country of birth")}{country("nationality", "Nationality")}
        </> : <>
          <Input name="registeredBusinessName" label="Registered business name" required /><Input name="registrationNumber" label="Registration number" required />
          <Input name="incorporationDate" label="Incorporation date" type="date" min="0001-01-02" max={birthLimit(0)} required /><Input name="corporateIndustry" label="Industry" required />
          <Input name="legalForm" label="Legal form" required />{country("registrationCountry", "Registration country")}
        </>}
      </fieldset>
      <fieldset className="banking-form-group"><legend>Financial profile</legend>
        <Input name="occupation" label="Occupation" required /><Choices name="employmentStatus" label="Employment status" values={reference.employmentStatuses} required />
        <Input name="employerName" label="Employer" /><Input name="industry" label="Employment industry" /><Input name="annualIncomeRange" label="Annual income range" required />
        <Input name="sourceOfFunds" label="Source of funds" required /><Input name="sourceOfWealth" label="Source of wealth" required />
        <Input name="expectedAccountActivity" label="Expected account activity" required />
      </fieldset>
      <fieldset className="banking-form-group"><legend>Residence and contact</legend>
        <Input name="street" label="Street" required /><Input name="city" label="City" required /><Input name="region" label="Region" />
        <Input name="postalCode" label="Postal code" maxLength={20} required />{country("country", "Country of residence")}
        <Input name="email" label="Email" type="email" maxLength={254} required /><Input name="phone" label="Phone" type="tel" maxLength={30} />
        <Input name="onboardingChannel" label="Onboarding channel" required /><Input name="preferredLanguage" label="Preferred language" maxLength={10} required />
        <Input name="preferredCommunicationChannel" label="Preferred communication channel" required />
      </fieldset>
      <CountryList name="taxResidencyCountries" label="Tax residence countries" countries={reference.countries} required />
      <CountryList name="additionalNationalities" label="Additional nationalities" countries={reference.countries} />
      <Button type="submit" variant="primary">Create customer</Button>
    </form>}</Mutation>
  </Dialog>
}

export function UpdateContact({ send, customer, close, complete, refresh }: {
  send: Send; customer: Customer; close: () => void; complete: () => void; refresh: () => void
}) {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState("")
  const [reload, setReload] = useState(false)
  return <Dialog title="Update customer contact" close={() => { if (!busy) close() }}>
    {error && <ErrorState>{error}</ErrorState>}
    {reload ? <Button onClick={refresh}>Reload and review record</Button> : <form className="policy-form" onSubmit={async event => {
      event.preventDefault()
      if (busy) return
      const data = fields(event.currentTarget)
      setBusy(true); setError("")
      try {
        await read(send, "/customers/" + customer.id + "/contact", json("PUT", { email: data.email, phone: data.phone || null, expectedVersion: customer.version }))
        complete()
      } catch (failure) {
        setError(problem(failure))
        setReload(true)
      } finally { setBusy(false) }
    }}>
      <Input name="email" label="Email" type="email" maxLength={254} required defaultValue={customer.contacts.find(value => value.type === "email")?.value} />
      <Input name="phone" label="Phone" type="tel" maxLength={30} defaultValue={customer.contacts.find(value => value.type === "phone")?.value} />
      <Button type="submit" variant="primary" disabled={busy}>Save contact</Button>
    </form>}
  </Dialog>
}
