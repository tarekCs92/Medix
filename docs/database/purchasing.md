# Schema `purchasing`

## purchasing.suppliers · implemented: InitialPurchasing · sync `shared`
BASE + `name`, `phone null`, `address null`, `contact_person null`, `tax_reg_no null`, `payment_terms_days int null`, `notes null`, `is_active`.
Opening balance = a `supplier_ledger` row of type `opening`.

## purchasing.purchase_invoices · implemented: InitialPurchasing · sync `branch`
BRANCH +
| column | type | notes |
|---|---|---|
| number | text | internal, e.g. `B01-P26-000045` |
| supplier_id | uuid | |
| supplier_invoice_no | text null | |
| invoice_date | date | |
| due_date | date null | |
| status | text | `draft` `posted` `cancelled` |
| payment_type | text | `cash` `credit` |
| subtotal | numeric(18,2) | sum of qty × unit_cost |
| lines_discount | numeric(18,2) | |
| invoice_discount | numeric(18,2) | spread over lines by value when posting |
| tax_total | numeric(18,2) | |
| total | numeric(18,2) | |
| paid_amount | numeric(18,2) | cash paid now |
| posted_at, posted_by | null until posted | |
| notes | text null | |
Draft is editable; only posted invoices sync (draft stays local).

## purchasing.purchase_invoice_lines · implemented: InitialPurchasing · LINE
| column | type | notes |
|---|---|---|
| product_id, unit_id | uuid | |
| unit_factor | int | snapshot |
| qty | numeric(18,3) | paid quantity in unit |
| bonus_qty | numeric(18,3) | free quantity (بونص) |
| unit_cost | numeric(18,4) | price per unit before discount |
| discount_pct / discount_amount | numeric | line discount |
| tax_rate | numeric(5,2) | |
| line_total | numeric(18,2) | net after discounts (incl. share of invoice discount) |
| batch_no, expiry_date | text, date | |
| sell_price | numeric(18,2) | per price unit (default from master drug official price) |
| batch_id | uuid null | set on post |
Post: `unit_cost_base = line_total / ((qty + bonus_qty) × unit_factor)` → bonus lowers the real cost.
Post writes: batch (create/merge) + `purchase` movement + supplier_ledger (+invoice total, −paid_amount) + cash movement if paid.

## purchasing.purchase_returns · implemented: AddPurchaseReturns · sync `branch`
BRANCH + `number`, `supplier_id`, `original_invoice_id null`, `return_date`, `status` (`draft` `posted`), `total`, `settlement` (`cash` `credit_note`), `posted_at`, `notes`.

## purchasing.purchase_return_lines · implemented: AddPurchaseReturns · LINE
`product_id`, `batch_id`, `unit_id`, `unit_factor`, `qty`, `unit_cost`, `line_total`, `reason text null`.
Post: `purchase_return` movement (−) + supplier_ledger (−total) or cash in.

## purchasing.supplier_payments · implemented: InitialPurchasing · sync `branch`
BRANCH + `number`, `supplier_id`, `amount`, `method` (`cash` `bank` `cheque`), `reference null`, `paid_at`, `shift_id null`, `notes`.
Writes supplier_ledger (−amount) and, if cash, a treasury cash movement.

## purchasing.supplier_ledger · implemented: InitialPurchasing · sync `ledger`
LEDGER + `supplier_id`, `entry_type` (`opening` `invoice` `return` `payment` `adjustment`), `amount numeric(18,2)` (+ = we owe more), `doc_type`, `doc_id`, `occurred_at`.
Supplier balance = SUM(amount) across all branches (cloud) or own branch (edge view).
