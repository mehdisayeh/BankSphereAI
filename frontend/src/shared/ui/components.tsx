import { useId, useLayoutEffect, useRef, type ComponentProps, type ReactNode } from "react"

export function Button({ variant = "secondary", className = "", type = "button", ...props }: ComponentProps<"button"> & {
  variant?: "primary" | "secondary" | "danger"
}) {
  return <button {...props} type={type} className={`${variant} ${className}`} />
}

export function Input({ label, error, id, ...props }: ComponentProps<"input"> & { label: string; error?: string }) {
  const generated = useId()
  const inputId = id ?? generated
  return <label className="field" htmlFor={inputId}>{label}
    <input {...props} id={inputId} aria-invalid={error ? true : undefined}
      aria-describedby={error ? [props["aria-describedby"], inputId + "-error"].filter(Boolean).join(" ") : props["aria-describedby"]} />
    {error && <span className="field-error" id={inputId + "-error"}>{error}</span>}
  </label>
}

export function SearchInput(props: ComponentProps<typeof Input>) {
  return <Input {...props} type="search" />
}

export function DateFilter(props: ComponentProps<typeof Input>) {
  return <Input {...props} type="date" />
}

export function Select({ label, children, ...props }: ComponentProps<"select"> & { label: string }) {
  return <label className="field">{label}<select {...props}>{children}</select></label>
}

export function Card({ className = "", ...props }: ComponentProps<"section">) {
  return <section {...props} className={`panel ${className}`} />
}

export function KpiCard({ label, value, period }: { label: string; value: ReactNode; period: string }) {
  return <Card><h2>{label}</h2><p className="metric">{value}</p><p className="muted">{period}</p></Card>
}

export function StatusBadge({ children, tone = "neutral" }: { children: ReactNode; tone?: "neutral" | "positive" | "attention" | "critical" }) {
  return <span className="state" data-tone={tone}>{children}</span>
}

export function DataTable({ caption, children }: { caption: string; children: ReactNode }) {
  return <div className="table-scroll" tabIndex={0} role="region" aria-label={caption}>
    <table><caption className="visually-hidden">{caption}</caption>{children}</table>
  </div>
}

export function Tabs({ items, selected, select, label }: {
  items: { key: string; label: string; content: ReactNode }[]; selected: string; select: (key: string) => void; label: string
}) {
  const id = useId()
  const active = items.find(item => item.key === selected) ?? items[0]
  return <>
    <div role="tablist" aria-label={label} className="tabs">
      {items.map((item, index) => <button key={item.key} id={id + item.key} role="tab" type="button" aria-selected={item === active}
        tabIndex={item === active ? 0 : -1} aria-controls={id + "-panel"} onClick={() => select(item.key)} onKeyDown={event => {
          const targets: Record<string, number> = {
            ArrowLeft: (index + items.length - 1) % items.length, ArrowRight: (index + 1) % items.length, Home: 0, End: items.length - 1,
          }
          if (!Object.hasOwn(targets, event.key)) return
          event.preventDefault()
          const target = targets[event.key]
          event.currentTarget.parentElement?.querySelectorAll<HTMLButtonElement>('[role="tab"]')[target]?.focus()
          select(items[target].key)
        }}>{item.label}</button>)}
    </div>
    {active && <div key={active.key} id={id + "-panel"} role="tabpanel" aria-labelledby={id + active.key} tabIndex={0}>{active.content}</div>}
  </>
}

export function Dialog({ title, children, close, drawer = false, busy = false }: {
  title: string; children: ReactNode; close: () => void; drawer?: boolean; busy?: boolean
}) {
  const ref = useRef<HTMLDialogElement>(null)
  const titleId = useId()
  useLayoutEffect(() => {
    const launcher = document.activeElement
    const dialog = ref.current
    dialog?.showModal()
    return () => {
      dialog?.close()
      if (launcher instanceof HTMLElement && launcher.isConnected) launcher.focus()
    }
  }, [])
  return <dialog ref={ref} aria-labelledby={titleId} className={drawer ? "drawer" : undefined} onCancel={event => {
    event.preventDefault()
    event.stopPropagation()
    close()
  }}>
    <div className="section-head"><h2 id={titleId}>{title}</h2><Button disabled={busy} onClick={close}>Close</Button></div>
    {children}
  </dialog>
}

export function Drawer(props: Omit<ComponentProps<typeof Dialog>, "drawer">) {
  return <Dialog {...props} drawer />
}

export function ConfirmDialog({ title, children, confirm, close, busy = false }: {
  title: string; children: ReactNode; confirm: () => void; close: () => void; busy?: boolean
}) {
  return <Dialog title={title} close={close} busy={busy}>{children}
    <div className="actions detail"><Button variant="danger" disabled={busy} onClick={confirm}>{busy ? "Submitting..." : "Confirm"}</Button></div>
  </Dialog>
}

export function Dropdown({ label, children }: { label: ReactNode; children: ReactNode }) {
  return <details className="account-menu" onKeyDown={event => {
    if (event.key === "Escape") {
      event.currentTarget.open = false
      event.currentTarget.querySelector("summary")?.focus()
    }
  }}><summary>{label}</summary><div className="menu-panel">{children}</div></details>
}

export function Tooltip({ label, children }: { label: string; children: ReactNode }) {
  const id = useId()
  return <span className="tooltip"><span tabIndex={0} aria-describedby={id}>{children}</span><span id={id} role="tooltip">{label}</span></span>
}

export function Notification({ children, error = false }: { children: ReactNode; error?: boolean }) {
  return <div className="notice" role={error ? "alert" : "status"}>{children}</div>
}

export function Skeleton({ label = "Loading..." }: { label?: string }) {
  return <div role="status" className="loading"><span>{label}</span><div className="skeleton" aria-hidden="true" /></div>
}

export function EmptyState({ children }: { children: ReactNode }) {
  return <Card><p className="muted">{children}</p></Card>
}

export function ErrorState({ children, retry }: { children: ReactNode; retry?: () => void }) {
  return <Notification error>{children}{retry && <> <Button onClick={retry}>Retry</Button></>}</Notification>
}

export function ForbiddenState({ children }: { children: ReactNode }) {
  return <Card><p role="alert">Access denied. Your session does not have permission to open this page.</p>{children}</Card>
}
