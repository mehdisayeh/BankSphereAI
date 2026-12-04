import { useContext, useState, type ReactNode } from "react"
import type { Send } from "../api/api"
import { label } from "../shared"
import { Button, Dialog, EmptyState, ErrorState, Input, Select, StatusBadge } from "../ui/components"
import { utc } from "./Directory"
import { Facts, uuidPattern } from "./Fields"
import { Mutation, MutationMemory } from "./Mutation"

export type Field = {
  name: string; label: string; kind?: "number" | "utc" | "boolean" | "text"
  options?: readonly string[] | readonly { code: string; name: string }[]
  initial?: string | number; min?: number; max?: number; step?: string; pattern?: string; maxLength?: number
}
export type WorkflowAction = {
  route: string; title: string; reconcileOnly?: boolean; fields?: Field[]; hint?: string
  render?: ReactNode; validate?: (input: Record<string, FormDataEntryValue>, form: FormData) => string | undefined
  payload?: (input: Record<string, unknown>, form: FormData) => object
}
export type Receipt = { id: string; version: number }

export const reason: Field = { name: "reason", label: "Reason", maxLength: 2000 }
export const rationale: Field = { name: "rationale", label: "Rationale", maxLength: 2000 }
export const uuidField = (name: string, label: string): Field => ({ name, label, pattern: uuidPattern })

export function WorkflowField({ field }: { field: Field }) {
  const options = field.options ?? (field.kind === "boolean" ? [{ code: "true", name: "Yes" }, { code: "false", name: "No" }] : undefined)
  if (options) return <Select label={field.label} name={field.name} defaultValue={field.initial ?? ""} required>
    <option value="">Select an option</option>
    {options.map(item => typeof item === "string" ? <option key={item} value={item}>{label(item)}</option>
      : <option key={item.code} value={item.code}>{item.name}</option>)}
  </Select>
  return <Input label={field.label} name={field.name} defaultValue={field.initial} required pattern={field.pattern}
    type={field.kind === "utc" ? "datetime-local" : field.kind === "number" ? "number" : "text"}
    min={field.min} max={field.max} step={field.step} maxLength={field.maxLength ?? 250} />
}

export function WorkflowEditor({ send, path, action, version, subject, close, complete, refresh }: {
  send: Send; path: string; action: WorkflowAction; version?: number; subject?: string
  close: () => void; complete: (receipt: Receipt) => void; refresh?: () => void
}) {
  const [validation, setValidation] = useState("")
  return <Dialog title={action.title} close={close}>
    {subject && <p>{subject}{version === undefined ? "" : " · version " + version}</p>}
    {action.hint && <p className="muted">{action.hint}</p>}
    <Mutation<Receipt> send={send} path={path + action.route} complete={complete} refresh={refresh} reconcileOnly={action.reconcileOnly}>
      {submit => <form className="policy-form" onSubmit={event => {
        event.preventDefault()
        const form = new FormData(event.currentTarget)
        const entries = Object.fromEntries([...form].map(([key, value]) => [key, typeof value === "string" ? value.trim() : value]))
        const invalid = action.fields?.find(field => !entries[field.name])
        const error = invalid ? invalid.label + " is required." : action.validate?.(entries, form)
        setValidation(error ?? "")
        if (error) return
        const data = Object.fromEntries((action.fields ?? []).map(field => {
          const value = String(entries[field.name])
          return [field.name, field.kind === "number" ? Number(value) : field.kind === "utc" ? utc(value)
            : field.kind === "boolean" ? value === "true" : value]
        }))
        submit({ ...(action.payload ? action.payload(data, form) : data), ...(version === undefined ? {} : { expectedVersion: version }) })
      }}>
        {validation && <ErrorState>{validation}</ErrorState>}
        {action.fields?.map(field => <WorkflowField key={field.name} field={field} />)}
        {action.render}
        <Button type="submit" variant="primary">Confirm {action.title.toLowerCase()}</Button>
      </form>}
    </Mutation>
  </Dialog>
}

export function WorkflowActions({ send, path, record, actions, refresh, notify }: {
  send: Send; path: string; record: { number: string; version: number }; actions: WorkflowAction[]; refresh: () => void; notify: (message: string) => void
}) {
  const [selected, setSelected] = useState<WorkflowAction>()
  const memory = useContext(MutationMemory)
  const pending = [...(memory?.keys() ?? [])].filter(key => key.startsWith(path + "/") && !key.slice(path.length + 1).includes("/"))
    .map(key => ({ route: key.slice(path.length), title: "Check " + label(key.slice(path.length + 1)) + " outcome", reconcileOnly: true }))
  const available = [...actions.filter(action => !pending.some(entry => entry.route === action.route)), ...pending]
  return <>
    {available.length > 0 && <div className="banking-toolbar">
      {available.map(action => <Button key={action.route} onClick={() => setSelected(action)}>{action.title}</Button>)}
    </div>}
    {selected && <WorkflowEditor send={send} path={path} action={selected} subject={record.number} version={record.version}
      close={() => setSelected(undefined)} refresh={() => { setSelected(undefined); refresh() }}
      complete={() => { notify("Case change confirmed."); setSelected(undefined); refresh() }} />}
  </>
}

export function EntryList<T extends { id: string }>({ items, empty, values }: {
  items: readonly T[]; empty: string; values: (item: T) => [string, ReactNode][]
}) {
  return items.length ? <ul className="records">{items.map(item => <li key={item.id}><Facts values={values(item)} /></li>)}</ul>
    : <EmptyState>{empty}</EmptyState>
}

export function RiskBadge({ value }: { value: string }) {
  return <StatusBadge tone={value === "Critical" || value === "High" ? "critical" : value === "Medium" ? "attention" : "neutral"}>{label(value)}</StatusBadge>
}
