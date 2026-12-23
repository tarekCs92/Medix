# Database: conventions & index

Engine: **SQL Server** on Cloud and Edge (ADR-004). Edge = SQL Server 2025 Express; dev = SQL Server 2022 Developer/LocalDB, so avoid 2025-only features (native `json` type, vectors). EF Core 10 + `Microsoft.EntityFrameworkCore.SqlServer`, `EFCore.NamingConventions` (snake_case). One SQL schema per module. One migrations folder per module DbContext (`Infrastructure/Migrations`), history table `<schema>.__ef_migrations_history`. DB collation `Arabic_100_CI_AI`.

## Status legend (set on every table)
- `planned`: designed only.
- `implemented: <MigrationName>`: exists in code. Keep columns here identical to the entity.

## Logical types used in these docs → SQL Server
| doc type | SQL Server | notes |
|---|---|---|
| uuid | uniqueidentifier | sequential GUID generated in app (`NewId.Next()`, ADR-005) |
| text | nvarchar(n) | always Unicode (Arabic); length set in EF config, `max` only for notes |
| json | nvarchar(max) | JSON text; EF Core JSON columns / `ISJSON` check |
| datetimeoffset | datetimeoffset(3) | always UTC (+00:00) |
| date | date | expiry, supplier invoice date |
| bool | bit | |
| int / bigint | int / bigint | |
| numeric(p,s) | decimal(p,s) | |

## Standard column sets
**BASE**: tenant-owned, syncable rows
| column | type | notes |
|---|---|---|
| id | uuid | PK (clustered), sequential GUID from app |
| tenant_id | uuid | FK platform.tenants; EF global filter |
| created_at / updated_at | datetimeoffset | UTC; updated_at = LWW comparator |
| created_by / updated_by | uuid null | identity.users.id |
| is_deleted | bool | soft delete (deletes must sync); unique indexes filtered `WHERE is_deleted = 0` |
| origin_node_id | uuid null | node that created the row (null = cloud) |
| row_version | rowversion | concurrency token; on Cloud also the pull cursor (SYNC.md) |

**BRANCH** = BASE + `branch_id uuid` (FK identity.branches).
**LEDGER** = insert-only: `id, tenant_id, branch_id, created_at, created_by, origin_node_id, row_version` (no updated_*, no is_deleted).
**LINE** = child rows of a document: `id, tenant_id, branch_id, <parent>_id, line_no`; synced inside the parent's message.

## Types
- Money `decimal(18,2)`; unit costs `decimal(18,4)`; percentages `decimal(5,2)`.
- Quantities in base units `int` (`*_base` suffix). Quantities in a chosen unit `decimal(18,3)` + `unit_id` + `unit_factor` snapshot.
- Enums stored as `nvarchar` text with CHECK constraint (readable in sync payloads and SQL).

## Arabic search
Searchable tables get `search_text nvarchar(400)`, built in the app on save: lower-case, remove tashkeel and tatweel, unify أ/إ/آ→ا, ى→ي, ة→ه, digits ٠-٩→0-9. Queries normalize the input the same way and use `LIKE`. POS on Edge searches an in-memory index of products for speed. Full-Text Search later if Cloud needs it.

## Sync class per table
`platform` · `shared` · `branch` · `ledger` · `local`, meaning in `docs/SYNC.md`.

## Module index
| Schema | File | Tables |
|---|---|---|
| platform | [platform.md](platform.md) | plans, tenants, subscriptions, master_drugs, master_drug_barcodes |
| identity | [identity.md](identity.md) | branches, nodes, users, roles, role_permissions, user_roles, user_branches, refresh_tokens, document_sequences, activity_log |
| catalog | [catalog.md](catalog.md) | categories, products, product_units, product_barcodes |
| inventory | [inventory.md](inventory.md) | batches, stock_movements, stock_balances, stock_counts(+lines), adjustments(+lines), product_locations, price_changes(+lines), shortage_notes |
| purchasing | [purchasing.md](purchasing.md) | suppliers, purchase_invoices(+lines), purchase_returns(+lines), purchase_orders(+lines), supplier_import_profiles, supplier_item_matches, supplier_payments, supplier_ledger |
| sales | [sales.md](sales.md) | sales_invoices(+lines), sales_returns(+lines), payments, delivery_orders, held_carts |
| customers | [customers.md](customers.md) | customers, customer_payments, customer_ledger, loyalty_ledger, customer_refills |
| treasury | [treasury.md](treasury.md) | shifts, cash_movements |
| sync | [sync.md](sync.md) | outbox, inbox, state, conflicts |

Later (Phase 3+): storefront (storefront_settings, orders, order_lines, prescriptions, addresses), transfers, audit_logs, insurance, e-receipt.

## ER overview
```mermaid
erDiagram
  TENANT ||--o{ BRANCH : has
  TENANT ||--o{ PRODUCT : owns
  MASTER_DRUG ||--o{ PRODUCT : "copied into"
  PRODUCT ||--o{ PRODUCT_UNIT : "sold in"
  PRODUCT ||--o{ PRODUCT_BARCODE : has
  BRANCH ||--o{ BATCH : stocks
  PRODUCT ||--o{ BATCH : "lots of"
  BATCH ||--o{ STOCK_MOVEMENT : "changed by"
  SUPPLIER ||--o{ PURCHASE_INVOICE : issues
  PURCHASE_INVOICE ||--o{ PURCHASE_INVOICE_LINE : has
  PURCHASE_INVOICE_LINE ||--o| BATCH : creates
  SHIFT ||--o{ SALES_INVOICE : contains
  SALES_INVOICE ||--o{ SALES_INVOICE_LINE : has
  SALES_INVOICE_LINE }o--|| BATCH : "sold from"
  CUSTOMER ||--o{ SALES_INVOICE : buys
  CUSTOMER ||--o{ CUSTOMER_LEDGER : balance
  SUPPLIER ||--o{ SUPPLIER_LEDGER : balance
```

## Core invariants
- `stock_balances.qty_base = SUM(stock_movements.qty_base)` per (branch, batch); a nightly job verifies and alerts.
- Customer/supplier balance = SUM of their ledger; loyalty points = SUM per customer and branch.
- Every posted document writes its movements/ledger rows in the same transaction as the document.
