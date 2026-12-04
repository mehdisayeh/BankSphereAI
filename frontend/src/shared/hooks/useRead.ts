import { useEffect, useState } from "react"
import { ApiError, problem, read, type Send } from "../api/api"

type Load<T> = { key: string; data?: T; error?: string; denied?: boolean; status?: number }

export function useRead<T>(send: Send, path: string | null, revision: number) {
  const key = path === null ? "" : path + "#" + revision
  const [load, setLoad] = useState<Load<T>>({ key: "" })
  useEffect(() => {
    if (!path) return
    const controller = new AbortController()
    void read<T>(send, path, { signal: controller.signal }).then(
      data => { if (!controller.signal.aborted) setLoad({ key, data }) },
      error => { if (!controller.signal.aborted) setLoad({ key, error: problem(error), status: error instanceof ApiError ? error.status : undefined, denied: error instanceof ApiError && [401, 403, 404].includes(error.status) }) }
    )
    return () => controller.abort()
  }, [send, path, key])
  return load.key === key ? load : { key }
}
