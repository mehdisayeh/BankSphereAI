import { useState, type ReactNode } from "react"
import { Copilot, type EntityContext } from "../../features/copilot/Copilot"
import type { Send } from "../api/api"
import { Button, Card, Drawer, Tabs } from "../ui/components"

export function RecordTabs({ tab, select, items }: {
  tab?: string | null; select: (key: string) => void; items: { key: string; label: string; content: ReactNode }[]
}) {
  return <Card><Tabs label="Record sections" items={items} selected={tab ?? "overview"} select={select} /></Card>
}

export function RecordCopilot({ send, context }: { send: Send; context: EntityContext }) {
  const [open, setOpen] = useState(false)
  return <>
    <Button onClick={() => setOpen(true)}>Open contextual Copilot</Button>
    {open && <Drawer title="Contextual Copilot" close={() => setOpen(false)}>
      <p className="muted">{context.entityType === "Transaction" ? "Transaction evidence is limited to approved synthetic records."
        : context.entityType === "FraudInvestigation" ? "Fraud evidence is available only for an authorized synthetic transaction."
          : "This context provides policy guidance. Operational evidence is unavailable."}</p>
      <Copilot send={send} context={context} inDrawer />
    </Drawer>}
  </>
}
