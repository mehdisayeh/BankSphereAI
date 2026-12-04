import { useState } from "react"
import type { Send } from "../../shared/api/api"
import { Button, Input } from "../../shared/ui/components"
import { uuidField, WorkflowEditor, WorkflowField, type Field, type Receipt, type WorkflowAction } from "../../shared/banking/Workflow"
import type { CreditReference } from "./contracts"

export function RepeatedFields({ title, name, fields, minimum = 0 }: { title: string; name: string; fields: Field[]; minimum?: number }) {
  const [count, setCount] = useState(minimum)
  return <section className="banking-form-group" aria-label={title}>
    <h3>{title}</h3>
    {Array.from({ length: count }, (_, index) => <fieldset className="banking-form-group" key={index}>
      <legend>{title} {index + 1}</legend>
      {fields.map(field => <WorkflowField key={field.name} field={{ ...field, name: name + "." + field.name }} />)}
    </fieldset>)}
    <div className="actions">
      <Button onClick={() => setCount(value => value + 1)}>Add {title.toLowerCase()} row</Button>
      <Button disabled={count <= minimum} onClick={() => setCount(value => value - 1)}>Remove last {title.toLowerCase()} row</Button>
    </div>
  </section>
}

export function readRows(form: FormData, name: string, fields: Field[]) {
  const columns = fields.map(field => form.getAll(name + "." + field.name))
  return (columns[0] ?? []).map((_, index) => Object.fromEntries(fields.map((field, column) => {
    const value = String(columns[column][index]).trim()
    return [field.name, field.kind === "number" ? Number(value) : value]
  })))
}

const amount = (name: string, label: string): Field => ({ name, label, kind: "number", min: 0, step: "0.0001" })
const evidence: Field = { name: "evidenceReference", label: "Evidence reference" }
const type: Field = { name: "type", label: "Type" }
export const documentFields = [type, { name: "protectedReference", label: "Protected document reference" }]
const repeaters = [
  { title: "Income source", name: "incomeSources", minimum: 1, fields: [type, amount("monthlyAmount", "Monthly amount"), evidence] },
  { title: "Existing debt", name: "existingDebts", fields: [{ name: "lenderReference", label: "Lender reference" }, amount("outstandingAmount", "Outstanding amount"), amount("monthlyPayment", "Monthly payment")] },
  { title: "Obligation", name: "obligations", fields: [type, amount("monthlyAmount", "Monthly amount")] },
  { title: "Document", name: "documents", minimum: 1, fields: documentFields },
]

export function SubmitCredit({ send, reference, customerId, close, complete }: {
  send: Send; reference: CreditReference; customerId?: string; close: () => void; complete: (receipt: Receipt) => void
}) {
  const action: WorkflowAction = {
    route: "", title: "Submit credit application",
    fields: [
      { ...uuidField("customerId", "Customer ID"), initial: customerId },
      { name: "loanProductId", label: "Credit product", options: reference.products.values },
      { name: "loanPurpose", label: "Loan purpose" }, { ...amount("requestedAmount", "Requested amount"), min: 0.0001 },
      { name: "currency", label: "Currency code", pattern: "[A-Z]{3}" },
      { name: "termMonths", label: "Term (months)", kind: "number", min: 1, max: 600, step: "1" },
      { name: "employmentType", label: "Employment type" }, amount("monthlyIncome", "Declared monthly income"),
      amount("monthlyExpenses", "Monthly expenses"), amount("monthlyDebtPayments", "Monthly debt payments"),
      amount("housingExpenses", "Housing expenses"), { name: "submissionChannel", label: "Submission channel" },
    ],
    render: <>{repeaters.map(group => <RepeatedFields key={group.name} {...group} />)}</>,
    validate: (input, form) => {
      if (customerId && input.customerId !== customerId) return "Use the customer that opened this form."
      const product = reference.products.values.find(entry => entry.code === input.loanProductId)
      if (product?.currency && product.currency !== input.currency) return "Use the selected product's currency."
      const total = (group: typeof repeaters[number], column: string) => readRows(form, group.name, group.fields)
        .reduce((sum, item) => sum + Math.round(Number(item[column]) * 10000), 0)
      if (total(repeaters[0], "monthlyAmount") !== Math.round(Number(input.monthlyIncome) * 10000) ||
          total(repeaters[1], "monthlyPayment") !== Math.round(Number(input.monthlyDebtPayments) * 10000))
        return "Itemized income and debt payments must match the declared totals."
    },
    payload: (input, form) => ({ ...input, ...Object.fromEntries(repeaters.map(group => [group.name, readRows(form, group.name, group.fields)])) }),
  }
  return <WorkflowEditor send={send} path="/credit-applications" action={action} close={close} complete={complete} />
}

export function CreditDocumentIntake({ send, initial }: { send: Send; initial?: Receipt }) {
  const [record, setRecord] = useState<Receipt | undefined>(initial)
  const [action, setAction] = useState<WorkflowAction>()
  return <details className="detail">
    <summary>Document intake for a known application</summary>
    <form className="filters" onSubmit={event => {
      event.preventDefault()
      const fields = new FormData(event.currentTarget)
      setRecord({ id: String(fields.get("id")), version: Number(fields.get("version")) })
    }}>
      <Input name="id" label="Application ID" defaultValue={initial?.id} pattern={uuidField("id", "").pattern} required />
      <Input name="version" label="Current version from authorized receipt" defaultValue={initial?.version} type="number" min={1} required />
      <Button type="submit">Use known application</Button>
    </form>
    {record && <>
      <p>Application {record.id} · version {record.version}</p>
      <div className="actions">
        <Button onClick={() => setAction({ route: "/documents", title: "Attach credit document", fields: documentFields })}>Attach credit document</Button>
        <Button onClick={() => setAction({ route: "/resubmission", title: "Resubmit credit application" })}>Resubmit credit application</Button>
      </div>
      {action && <WorkflowEditor send={send} path={"/credit-applications/" + record.id} version={record.version}
        subject={record.id} action={action} close={() => setAction(undefined)}
        refresh={() => { setAction(undefined); setRecord(undefined) }} complete={receipt => { setRecord(receipt); setAction(undefined) }} />}
    </>}
  </details>
}
