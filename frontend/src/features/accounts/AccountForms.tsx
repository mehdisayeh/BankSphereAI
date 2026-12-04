import { useState } from "react"
import { uuid, type Send } from "../../shared/api/api"
import { utc } from "../../shared/banking/Directory"
import { Choices, fields, uuidPattern } from "../../shared/banking/Fields"
import { Mutation } from "../../shared/banking/Mutation"
import { Button, Dialog, ErrorState, Input, Select } from "../../shared/ui/components"
import { catalogReady, type Account, type AccountReference } from "./contracts"

export function OpenAccount({ send, reference, customerId, close, complete }: {
  send: Send; reference: AccountReference; customerId?: string; close: () => void; complete: (account: Account) => void
}) {
  const [productCode, setProductCode] = useState("")
  const [validation, setValidation] = useState("")
  const products = reference.products.values.filter(product =>
    (!product.type || reference.accountTypes.includes(product.type)) &&
    (!product.currency || reference.currencies.some(currency => currency.code === product.currency)))
  const product = products.find(entry => entry.code === productCode)
  return <Dialog title="Open account" close={close}>
    {(!catalogReady(reference.products) || !catalogReady(reference.branches) || !products.length) ? <p>Account opening requires an available product and branch catalog.</p> :
      <Mutation<Account> send={send} path="/accounts" complete={complete}>{submit => <form className="policy-form" onSubmit={event => {
        event.preventDefault()
        const data = fields(event.currentTarget)
        if (!product || !uuid.test(data.customerId)) { setValidation("Select a product and enter a valid customer ID."); return }
        const currency = reference.currencies.find(entry => entry.code === (product.currency || data.currency))
        const daily = Number(data.dailyTransactionLimit), monthly = Number(data.monthlyTransactionLimit)
        if (!currency || daily > monthly) { setValidation("Select a currency and enter limits with daily less than or equal to monthly."); return }
        setValidation("")
        submit({
          customerId: data.customerId, productCode: product.code, productName: product.name, type: product.type || data.type,
          currency: currency.code, branchId: data.branchId, purpose: data.purpose,
          dailyTransactionLimit: daily, monthlyTransactionLimit: monthly,
        })
      }}>
        {validation && <ErrorState>{validation}</ErrorState>}
        {(reference.products.source === "synthetic-development" || reference.branches.source === "synthetic-development") && <p>Uses the synthetic development catalog.</p>}
        <Input label="Primary customer ID" name="customerId" pattern={uuidPattern} required defaultValue={customerId} readOnly={!!customerId} />
        <Select label="Account product" name="productCode" value={productCode} onChange={event => setProductCode(event.target.value)} required>
          <option value="">Select a product</option>{products.map(item => <option key={item.code} value={item.code}>{item.name}</option>)}
        </Select>
        {product?.type ? <p>Account type {product.type}</p> : <Choices label="Account type" name="type" values={reference.accountTypes} required />}
        {product?.currency ? <p>Currency {product.currency}</p> : <Choices label="Currency" name="currency" values={reference.currencies.map(item => item.code)} required />}
        <Select label="Branch" name="branchId" required><option value="">Select a branch</option>
          {reference.branches.values.map(branch => <option key={branch.code} value={branch.code}>{branch.name}</option>)}</Select>
        <Input label="Purpose" name="purpose" required />
        <Input label="Daily transaction limit" name="dailyTransactionLimit" type="number" step="0.0001" min="0" required />
        <Input label="Monthly transaction limit" name="monthlyTransactionLimit" type="number" step="0.0001" min="0" required />
        <Button type="submit" variant="primary">Open account</Button>
      </form>}</Mutation>}
  </Dialog>
}

export type LifecycleAction = {
  route: "activation" | "suspension" | "freeze" | "unfreeze" | "closure" | "restrictions" | "restriction-removal"
  label: string; restrictionId?: string
}

export function LifecycleForm({ send, account, action, close, complete, refresh }: {
  send: Send; account: Account; action: LifecycleAction; close: () => void; complete: () => void; refresh: () => void
}) {
  const [validation, setValidation] = useState("")
  return <Dialog title={action.label} close={close}>
    <p>Account {account.accountNumber} · current status {account.status} · version {account.version}</p>
    <Mutation<{ id: string; version: number }> send={send} path={"/accounts/" + account.id + "/" + action.route}
      complete={complete} refresh={refresh}>{submit => <form className="policy-form" onSubmit={event => {
        event.preventDefault()
        const values = fields(event.currentTarget)
        const expiresAtUtc = values.expiresAtUtc ? utc(values.expiresAtUtc) : undefined
        if (expiresAtUtc && Date.parse(expiresAtUtc) <= Date.now()) { setValidation("The expiry must be in the future."); return }
        setValidation("")
        submit({ expectedVersion: account.version, reason: values.reason, restrictionType: values.restrictionType, expiresAtUtc, restrictionId: action.restrictionId })
      }}>
        {validation && <ErrorState>{validation}</ErrorState>}
        {action.route === "activation" ? <p>Activation requires recent customer and compliance eligibility verified by the service.</p> :
          <Input name="reason" label="Rationale" required />}
        {action.route === "restrictions" && <>
          <Input name="restrictionType" label="Restriction type" required />
          <Input name="expiresAtUtc" label="Expires at (UTC, optional)" type="datetime-local" />
        </>}
        {action.restrictionId && <p>Restriction {account.restrictions.find(item => item.id === action.restrictionId)?.type}</p>}
        <Button type="submit" variant={action.route === "closure" ? "danger" : "primary"}>Confirm {action.label.toLowerCase()}</Button>
      </form>}</Mutation>
  </Dialog>
}
