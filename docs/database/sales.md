# Schema `sales`
POS cart lives in the UI (and `held_carts`); a sale is written once, already posted.

## sales.sales_invoices · implemented: InitialSales · sync `branch`
BRANCH +
| column | type | notes |
|---|---|---|
| number | text | `B01-S26-000123` |
| shift_id | uuid | FK treasury.shifts (must be open) |
| cashier_id | uuid | user |
| customer_id | uuid null | required if any credit payment |
| source | text | `pos` / `online_order` (Phase 3) |
| issued_at | datetimeoffset | |
| subtotal | numeric(18,2) | before discounts |
| discount_total | numeric(18,2) | |
| tax_total | numeric(18,2) | |
| rounding | numeric(18,2) | to nearest 0.25/0.5 if branch setting |
| total | numeric(18,2) | |
| paid_total | numeric(18,2) | sum of payments (credit included) |
| change_due | numeric(18,2) | cash change returned |
| notes | text null | |
| printed_count | int | `local`-ish counter, not part of message |
| e_receipt_uuid | text null | reserved for Egyptian e-receipt (later) |
| client_request_id | uuid null | `SalesRequestIds`; unique (tenant_id, client_request_id) when set: a resent checkout returns the first invoice |
| loyalty_points_earned, loyalty_points_redeemed | int | `LoyaltyAndDelivery` |
| loyalty_discount | numeric(18,2) | `LoyaltyAndDelivery`; part of `discount_total` paid with points |

## sales.sales_invoice_lines · implemented: InitialSales · LINE
| column | type | notes |
|---|---|---|
| product_id, batch_id, unit_id | uuid | one line = one batch (FEFO split creates several lines) |
| unit_factor | int | snapshot |
| qty | numeric(18,3) | in unit |
| qty_base | int | qty × unit_factor (must be integer) |
| unit_price | numeric(18,2) | per unit |
| discount_amount | numeric(18,2) | line discount + this line's share of the invoice discount |
| tax_rate, tax_amount | numeric | |
| line_total | numeric(18,2) | |
| unit_cost_base | numeric(18,4) | COGS snapshot from batch |
Post writes: `sale` movements (−qty_base), payments, cash movements, customer_ledger for credit part.

## sales.payments · implemented: InitialSales · sync `ledger` (in invoice/return message)
LEDGER + `invoice_id null`, `return_id null`, `method` (`cash` `card` `credit` `wallet` `cod`), `amount numeric(18,2)` (+ received, − refunded), `reference text null` (card approval no.), `shift_id`.
`cod` (`LoyaltyAndDelivery`) = money the courier has not brought. Collecting adds `−cod` and `+cash/card` rows, so SUM stays the invoice total; `cod` never touches the drawer.

## sales.sales_returns · implemented: AddSalesReturns · sync `branch`
BRANCH + `number`, `original_invoice_id null` (null needs `sales.return_no_invoice`), `shift_id`, `cashier_id`, `customer_id null`, `issued_at`, `total`, `refund_method` (`cash` `card` `credit` `cod`: taken off what the courier must collect), `reason null`, `client_request_id null` (`SalesRequestIds`, unique per tenant when set).
Refund = share of what the customer really paid (after discounts and rounding); partial refunds of a line add up to exactly its paid amount. Cash/card refund is capped at the paid part of the invoice (ADR-018).

## sales.sales_return_lines · implemented: AddSalesReturns · LINE
`original_line_id null`, `product_id`, `batch_id`, `unit_id`, `unit_factor`, `qty`, `qty_base`, `unit_price`, `line_total`, `unit_cost_base`, `restock bool`.
Returnable qty = original line qty_base − SUM(previous return lines qty_base). `restock=false` (damaged) → no stock movement.

## sales.delivery_orders · implemented: LoyaltyAndDelivery · sync `branch`
BRANCH + `invoice_id` (unique when not deleted), `customer_id null`, `contact_name null`, `phone`, `address`, `courier_name null`, `delivery_fee numeric(18,2)`, `status` (`preparing` `out` `delivered` `returned`), `notes null`, `dispatched_at`, `closed_at`, `collected_method`, `collected_amount`, `collected_shift_id`.
The fee is not part of the invoice: it enters the drawer as an `income` cash movement when collected. Returning everything while unpaid closes the order as `returned`. Index (branch_id, status, created_at), (branch_id, phone).

## sales.held_carts · implemented: InitialSales, HeldCartPayloadMax (payload was nvarchar(200)) · `local`
`id`, `branch_id`, `user_id`, `label`, `payload nvarchar(max)` (JSON), `created_at`. Parked POS carts; not synced.
