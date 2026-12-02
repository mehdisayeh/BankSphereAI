import { useEffect, useState } from "react"
import { ApiError, problem, read, type Send } from "./api"

type Load<T> = { key: string; data?: T; error?: string; denied?: boolean }

export function useRead<T>(send: Send, path: string | null, revision: number) {
  const key = path === null ? "" : path + "#" + revision
  const [load, setLoad] = useState<Load<T>>({ key: "" })
  useEffect(() => {
    if (!path) return
    const controller = new AbortController()
    void read<T>(send, path, { signal: controller.signal }).then(
      data => { if (!controller.signal.aborted) setLoad({ key, data }) },
      error => { if (!controller.signal.aborted) setLoad({ key, error: problem(error), denied: error instanceof ApiError && [401, 403, 404].includes(error.status) }) }
    )
    return () => controller.abort()
  }, [send, path, key])
  return load.key === key ? load : { key }
}

export function DateLabel({ value }: { value?: string | null }) {
  return value ? <time dateTime={value} title={value}>{new Date(value).toLocaleString()}</time> : <span>Unknown</span>
}

export function RequestState({ error, retry }: { error?: string; retry: () => void }) {
  return error ? <div role="alert" className="notice">{error} <button type="button" onClick={retry}>Retry</button></div>
    : <p role="status" className="muted">Loading...</p>
}

export function PageControls({ offset, next, move }: { offset: number; next?: number | null; move: (offset: number) => void }) {
  return <div className="paging">
    <button disabled={offset === 0} onClick={() => move(Math.max(0, offset - 25))}>Previous</button>
    <button disabled={next == null} onClick={() => { if (next != null) move(next) }}>Next</button>
  </div>
}

export function label(value: string) {
  return value.replaceAll("_", " ").replace(/([a-z])([A-Z])/g, "$1 $2")
}
