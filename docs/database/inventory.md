# Schema `inventory`
Stock per branch, by batch (lot). All changes go through `stock_movements`.

## inventory.batches · implemented: InitialInventory · sync `branch`
A lot = product + batch number + expiry + selling price, in one branch.
BRANCH +
| column | type | notes |
|---|---|---|
| product_id | uuid | FK catalog.products |
| batch_no | text | `-` when unknown |
| expiry_date | date null | null only if product.track_expiry = false |
| sell_price | numeric(18,2) | per product.price_unit; edited only through `price_changes` |
| price_unit_factor | int | snapshot of price unit factor |
| unit_cost_base | numeric(18,4) | weighted average cost per base unit inside this lot |
| source | text | `purchase` `opening` `adjustment` `transfer` |
| first_received_at | datetimeoffset | |
| is_blocked | bool | recalled/damaged: excluded from FEFO |
Index (branch_id, product_id, batch_no, expiry_date, sell_price), **not unique** since `ShelvesAndPriceChanges`: a price change can bring two lots to the same key (ADR-020). Receiving the same key again adds to the lot and re-averages cost; a different price = new lot (old stock keeps its old price).

## inventory.stock_movements · implemented: InitialInventory · sync `ledger`
LEDGER +
| column | type | notes |
|---|---|---|
| product_id | uuid | denormalized for reports |
| batch_id | uuid | FK batches |
| qty_base | int | signed: + in, − out |
| movement_type | text | `opening` `purchase` `purchase_return` `sale` `sale_return` `adjustment` `count` `transfer_out` `transfer_in` |
| doc_type | text | source document type |
| doc_id | uuid | source document |
| doc_line_id | uuid null | |
| unit_cost_base | numeric(18,4) | cost at the time (COGS for sales) |
| occurred_at | datetimeoffset | |
| note | text null | |
Indexes: (branch_id, batch_id), (branch_id, product_id, occurred_at), (doc_type, doc_id).

## inventory.stock_balances · implemented: InitialInventory · `local` (derived)
| column | type | notes |
|---|---|---|
| branch_id, batch_id | uuid | PK |
| tenant_id, product_id | uuid | |
| qty_base | int | = SUM(movements); CHECK >= 0 unless branch allows negative |
| last_movement_at | datetimeoffset | |
Updated in the same transaction as each movement. Cloud computes its own from pushed movements. Rebuild command available.

## inventory.stock_counts · implemented: AddCountsAndAdjustments · sync `branch`
BRANCH + `number`, `scope text` (`full` `partial` `category` `shelf`), `category_id null`, `shelf null` (`ShelvesAndPriceChanges`), `status` (`draft` `posted` `cancelled`), `started_at`, `posted_at null`, `posted_by null`, `notes`.

## inventory.stock_count_lines · implemented: AddCountsAndAdjustments · LINE (in count message)
`count_id`, `product_id`, `batch_id`, `system_qty_base int` (snapshot at post), `counted_qty_base int`, `diff_qty_base int`.
Posting creates `count` movements for each non-zero diff.

## inventory.adjustments · implemented: AddCountsAndAdjustments · sync `branch`
BRANCH + `number`, `reason` (`damaged` `expired` `lost` `correction` `opening`), `status` (`draft` `posted`), `posted_at`, `notes`.

## inventory.adjustment_lines · implemented: AddCountsAndAdjustments · LINE
`adjustment_id`, `product_id`, `batch_id`, `qty_base int` (signed), `unit_cost_base`.

## inventory.product_locations · implemented: ShelvesAndPriceChanges · sync `branch`
BRANCH + `product_id`, `shelf nvarchar(40)` (upper case, single spaces). One per product per branch; clearing it soft-deletes the row.

## inventory.price_changes · implemented: ShelvesAndPriceChanges · sync `branch`
BRANCH + `number` (`B01-PC26-000001`), `changed_at`, `reason null`. Immutable.

## inventory.price_change_lines · implemented: ShelvesAndPriceChanges · LINE
`product_id`, `batch_id`, `old_price`, `new_price`, `price_unit_factor`, `qty_base` (stock at that moment).

## inventory.shortage_notes · implemented: InventoryShortageNotes · `local`
Items customers asked for and did not find; a working list, not a stock document.
`branch_id`, `product_id null` (not in catalog), `item_name nvarchar(200)`, `request_count int` (asked again while open → +1), `customer_name null`, `customer_phone null`, `notes null`, `status` (`open` `ordered` `done`), `last_requested_at`.

## Rules
- Writes that check stock take the branch stock app lock first, so two cashiers cannot sell the last piece twice (ADR-017).
- Reorder suggestion (`ReorderPlanner`, no table): net sales of the last 30 days → days of cover; reasons `out` / `below_level` / `runs_out` (≤ 7 days); quantity covers N days (default 15), rounded up to the purchase unit.
- FEFO: POS picks the non-blocked, non-expired batch with the nearest expiry; splits across batches if needed.
- Selling expired batches is blocked.
- Near-expiry = expiry_date <= today + branch.settings.nearExpiryDays.

## Later
`transfers` + `transfer_lines` (branch → branch, needs cross-branch pull).
