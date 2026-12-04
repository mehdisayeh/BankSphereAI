import { Input } from "../ui/components"
import { uuidPattern } from "./Fields"

export function RangeFields({ query, label, from = "fromUtc", to = "toUtc", endLabel = "inclusive" }: {
  query: URLSearchParams; label: string; from?: string; to?: string; endLabel?: "inclusive" | "exclusive"
}) {
  return <>
    <Input label={label + " from (UTC, inclusive)"} name={from} type="datetime-local" defaultValue={query.get(from)?.slice(0, 16)} />
    <Input label={label + " to (UTC, " + endLabel + ")"} name={to} type="datetime-local" defaultValue={query.get(to)?.slice(0, 16)} />
  </>
}
export function IdFilter({ query, name, label }: { query: URLSearchParams; name: string; label: string }) {
  return <Input label={label} name={name} defaultValue={query.get(name) ?? ""} pattern={uuidPattern} />
}
export function invalidRange(query: URLSearchParams, from = "fromUtc", to = "toUtc", exclusive = false) {
  const start = query.get(from), end = query.get(to)
  return !!(start && end && (exclusive ? start >= end : start > end))
}
