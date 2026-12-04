import { createContext, useContext, useState, type FormEvent, type ReactNode } from "react"
import type { Send } from "../api/api"
import { useRead } from "../hooks/useRead"
import { RequestState } from "../shared"
import { Button, Card, DataTable, EmptyState, ErrorState } from "../ui/components"

export type NumberedPage<T> = { items: T[]; pageNumber: number; pageSize: number; totalCount: number }
type DirectoryState = { query: URLSearchParams; page: number }
export const DirectoryMemory = createContext<Map<string, DirectoryState> | null>(null)

export function Directory<T extends { id: string }>({ send, path, title, columns, row, filters, validate, initial, revision = 0 }: {
  send: Send; path: string; title: string; columns: string[]; row: (item: T) => ReactNode
  filters?: (query: URLSearchParams) => ReactNode; validate?: (query: URLSearchParams) => string | undefined; revision?: number; initial?: URLSearchParams
}) {
  const memory = useContext(DirectoryMemory)
  const memoryKey = initial ? path + "#" + initial : path
  const [state, setState] = useState(() => memory?.get(memoryKey) ?? { query: initial ?? new URLSearchParams(), page: 1 })
  const [error, setError] = useState("")
  const [reset, setReset] = useState(0)
  const [attempt, setAttempt] = useState(0)
  const params = new URLSearchParams(state.query)
  params.set("pageNumber", String(state.page))
  params.set("pageSize", "25")
  const result = useRead<NumberedPage<T>>(send, path + (path.includes("?") ? "&" : "?") + params, revision + attempt)
  function change(query: URLSearchParams, page: number) {
    const next = { query, page }
    memory?.set(memoryKey, next)
    setState(next)
  }
  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const query = new URLSearchParams()
    for (const [name, raw] of new FormData(event.currentTarget)) {
      if (typeof raw !== "string" || !raw.trim()) continue
      query.set(name, ["fromUtc", "toUtc", "dueFromUtc", "dueToUtc"].includes(name) ? utc(raw) : raw.trim())
    }
    const invalid = validate?.(query)
    setError(invalid ?? "")
    if (!invalid) change(query, 1)
  }

  return <Card className="banking-directory">
    {filters && <form className="filters" key={reset} onSubmit={submit}>
      {filters(state.query)}
      <Button variant="primary" type="submit">Apply filters</Button>
      <Button onClick={() => { change(new URLSearchParams(), 1); setReset(value => value + 1); setError("") }}>Reset filters</Button>
    </form>}
    {error && <ErrorState>{error}</ErrorState>}
    {!result.data ? <RequestState error={result.error} retry={result.denied ? undefined : () => setAttempt(value => value + 1)} /> : <>
      {result.data.items.length ? <DataTable caption={title}>
        <thead><tr>{columns.map(column => <th scope="col" key={column}>{column}</th>)}</tr></thead>
        <tbody>{result.data.items.map(item => <tr key={item.id}>{row(item)}</tr>)}</tbody>
      </DataTable> : <EmptyState>No matching records.</EmptyState>}
      <nav className="paging" aria-label={title + " pagination"}>
        <Button disabled={state.page <= 1} onClick={() => change(state.query, state.page - 1)}>Previous</Button>
        <span role="status">Page {state.page} · {result.data.totalCount} matching records</span>
        <Button disabled={state.page >= 100000 || state.page * result.data.pageSize >= result.data.totalCount}
          onClick={() => change(state.query, state.page + 1)}>Next</Button>
      </nav>
    </>}
  </Card>
}

export function utc(value: string) {
  return new Date(value + "Z").toISOString()
}
