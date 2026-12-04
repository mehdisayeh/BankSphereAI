import { ErrorState, Skeleton } from "./ui/components"

export function DateLabel({ value }: { value?: string | null }) {
  return value ? <time dateTime={value} title={value}>{new Date(value).toLocaleString()}</time> : <span>Unknown</span>
}

export function RequestState({ error, retry }: { error?: string; retry?: () => void }) {
  return error ? <ErrorState retry={retry}>{error}</ErrorState> : <Skeleton />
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
