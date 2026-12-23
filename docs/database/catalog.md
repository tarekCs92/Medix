# Schema `catalog`
The pharmacy's own product list (copied from master drugs or added manually). Tenant-wide, sync `shared`.

## catalog.categories · implemented: InitialCatalog · sync `shared`
BASE + `name_ar`, `name_en null`, `parent_id uuid null`, `sort int`.

## catalog.products · implemented: InitialCatalog · sync `shared`
BASE +
| column | type | notes |
|---|---|---|
| master_drug_id | uuid null | FK platform.master_drugs; null = pharmacy-only item |
| code | text | unique per tenant (internal SKU) |
| name_ar, name_en | text | at least one required |
| generic_name | text null | active ingredient, used for exact generics search |
| therapeutic_class | text(120) null | optional class for therapeutic alternatives (`AddProductTherapeuticClass`) |
| manufacturer | text null | |
| category_id | uuid null | |
| product_type | text | `drug` `cosmetic` `supplement` `device` `other` |
| requires_prescription | bool | |
| is_returnable | bool | `ProductReturnable`, default true; false (e.g. fridge items) → a customer return needs `sales.return_no_invoice` or a manager |
| track_expiry | bool | default true |
| tax_rate | numeric(5,2) | default 0 (most medicines exempt; cosmetics may be 14) |
| price_unit_id | uuid | unit that batch `sell_price` refers to (normally the pack) |
| default_sale_unit_id | uuid | unit pre-selected in POS |
| reorder_level_base | int | 0 = no alert |
| is_active | bool | |
| alternative_search_count | int | default 0; incremented on alternatives lookup (`AddProductAlternativeSearchStats`) |
| last_alternative_searched_at | datetimeoffset null | UTC timestamp of last alternatives lookup (`AddProductAlternativeSearchStats`) |
Indexes: unique (tenant_id, code); (tenant_id, alternative_search_count, last_alternative_searched_at). Search: `search_text nvarchar(400)` = normalized Arabic+English names + generic (see README "Arabic search"), indexed; POS on Edge searches an in-memory index.

## catalog.product_units · implemented: InitialCatalog · sync `shared` (in product message)
BASE +
| column | type | notes |
|---|---|---|
| product_id | uuid | FK |
| name | text | علبة / شريط / قرص / زجاجة ... |
| factor | int | base units per this unit; base unit factor = 1 |
| is_base | bool | exactly one per product |
| is_sellable, is_purchasable | bool | |
| sort | int | |
Unique (product_id, factor). Example: box 30, strip 10, tablet 1. Changing factors after stock exists is blocked.

## catalog.product_barcodes · implemented: InitialCatalog · sync `shared` (in product message)
BASE + `product_id`, `unit_id`, `barcode text`.
Unique (tenant_id, barcode) WHERE NOT is_deleted. Scanning a barcode selects both product and unit.

## Pricing rule
- Batch `sell_price` = price of `price_unit`. Price for another unit = `sell_price * unit.factor / price_unit.factor`, rounded per branch setting `priceRounding`.
- POS may override price only with `sales.price_override`.

## Later
`product_branch_settings` (per-branch reorder level, shelf location).
