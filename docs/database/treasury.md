# Schema `treasury`

## treasury.shifts · implemented: InitialTreasury · sync `branch`
BRANCH +
| column | type | notes |
|---|---|---|
| number | text | |
| user_id | uuid | cashier owning the shift |
| terminal_name | text null | |
| opened_at | datetimeoffset | |
| opening_cash | numeric(18,2) | |
| closed_at, closed_by | null until closed | |
| expected_cash | numeric(18,2) null | opening + SUM(cash movements) at close |
| counted_cash | numeric(18,2) null | |
| difference | numeric(18,2) null | counted − expected |
| status | text | `open` `closed` |
| notes | text null | |
One open shift per user per branch. Synced when opened and again when closed.

## treasury.cash_movements · implemented: InitialTreasury · sync `ledger`
LEDGER + `shift_id`, `type` (`sale` `sale_return` `customer_payment` `supplier_payment` `purchase_cash` `expense` `income` `deposit`), `method` (`cash` `card`), `amount numeric(18,2)` (+ in, − out), `doc_type`, `doc_id`, `occurred_at`, `note`.

## Later
`expense_categories`, `expenses` (مصروفات وإيرادات أخرى).
