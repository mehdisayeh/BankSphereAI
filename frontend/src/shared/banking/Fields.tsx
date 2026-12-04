import type { ReactNode } from "react"
import { Select } from "../ui/components"
import { label } from "../shared"

export function Choices({ label: title, name, values, initial, required, placeholder = "All" }: {
  label: string; name: string; values: readonly string[]; initial?: string | null; required?: boolean; placeholder?: string
}) {
  return <Select label={title} name={name} defaultValue={initial ?? ""} required={required}>
    <option value="">{required ? "Select an option" : placeholder}</option>
    {values.map(value => <option key={value} value={value}>{label(value)}</option>)}
  </Select>
}

export function SortFields({ values, query, descending = false }: { values: string[]; query: URLSearchParams; descending?: boolean }) {
  return <>
    <Select label="Sort by" name="sort" defaultValue={query.get("sort") ?? values[0]}>
      {values.map(value => <option key={value} value={value}>{label(value).replace(/^./, initial => initial.toUpperCase())}</option>)}
    </Select>
    <Select label="Sort direction" name="descending" defaultValue={query.get("descending") ?? String(descending)}>
      <option value="false">Ascending</option><option value="true">Descending</option>
    </Select>
  </>
}

export function Facts({ values }: { values: [string, ReactNode][] }) {
  return <dl className="facts">{values.map(([key, value]) => <div key={key}><dt>{key}</dt><dd>{value ?? "Unavailable"}</dd></div>)}</dl>
}
export const money = (amount: number, currency: string) => new Intl.NumberFormat(undefined, { style: "currency", currency, currencyDisplay: "code", maximumFractionDigits: 4 }).format(amount)
export const uuidPattern = "[0-9A-Fa-f]{8}(-[0-9A-Fa-f]{4}){3}-[0-9A-Fa-f]{12}"
export function fields(form: HTMLFormElement) {
  return Object.fromEntries([...new FormData(form)].map(([key, value]) => [key, String(value).trim()]))
}
