import { createContext, useContext, useEffect, useRef, useState, type ReactNode } from "react"
import { ApiError, problem, type Send } from "../api/api"
import { prepareMutation } from "../api/mutations"
import { Button, ErrorState, Notification } from "../ui/components"

type Entry = { command: ReturnType<typeof prepareMutation<unknown>>; running: boolean }
export const MutationMemory = createContext<Map<string, Entry> | null>(null)

export function Mutation<T>({ send, path, complete, refresh, reconcileOnly, children }: {
  send: Send; path: string; complete: (result: T) => void; refresh?: () => void; reconcileOnly?: boolean
  children: (submit: (payload: unknown) => void) => ReactNode
}) {
  const local = useRef(new Map<string, Entry>())
  const memory = useContext(MutationMemory) ?? local.current
  const mounted = useRef(true)
  const [busy, setBusy] = useState(false)
  const [pending, setPending] = useState(() => memory.get(path))
  const [failure, setFailure] = useState<{ message: string; conflict: boolean; terminal: boolean }>()
  useEffect(() => {
    mounted.current = true
    return () => { mounted.current = false }
  }, [])

  async function execute(entry: Entry, reconcile: boolean) {
    if (entry.running || memory.get(path)?.running) return
    entry.running = true
    memory.set(path, entry)
    setBusy(true); setFailure(undefined)
    try {
      const result = await (reconcile ? entry.command.reconcile(send) : entry.command.submit(send))
      memory.delete(path)
      if (mounted.current) {
        setPending(undefined)
        complete(result as T)
      }
    } catch (error) {
      const status = error instanceof ApiError ? error.status : undefined
      const code = error instanceof ApiError ? error.code : undefined
      const ambiguous = status === undefined || status >= 500 || status === 408 || status === 499 ||
        code === "idempotency.in_progress" || reconcile && status === 429
      if (!ambiguous) memory.delete(path)
      if (mounted.current) {
        setPending(ambiguous ? entry : undefined)
        setFailure({
          message: problem(error),
          conflict: [409, 412].includes(status ?? 0) && !ambiguous,
          terminal: status === 403 || status === 404 || reconcile && !ambiguous,
        })
      }
    } finally {
      entry.running = false
      if (mounted.current) setBusy(false)
    }
  }

  return <>
    {failure && <ErrorState>{failure.message}</ErrorState>}
    {busy && <Notification>{pending ? "Checking the original outcome..." : "Submitting..."}</Notification>}
    {pending && !busy && <>
      <Notification>The outcome is unresolved. Check the original submission before making another change.</Notification>
      <Button onClick={() => void execute(pending, true)}>Check original outcome</Button>
    </>}
    {failure?.conflict && refresh && <Button onClick={refresh}>Reload and review record</Button>}
    {reconcileOnly && !pending && !busy && !failure && <Notification>No unresolved outcome is available.</Notification>}
    {!reconcileOnly && <fieldset className="mutation-fields" disabled={busy || !!pending || !!failure?.terminal || !!(failure?.conflict && refresh)}>
      {children(payload => {
        const previous = memory.get(path)
        if (previous) { setPending(previous); return }
        void execute({ command: prepareMutation(path, "POST", payload), running: false }, false)
      })}
    </fieldset>}
  </>
}
