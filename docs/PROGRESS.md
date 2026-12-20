# Progress

## Now
- Phase: **1 · MVP**, S0–S4 done (2026-12-20; Sync Spike deferred; S0–S3 + bilingual UI pushed to `origin/main` at `45e7905`). Next: **S5** (POS, FEFO auto-pick, shifts, WinForms Print Agent).
- Working: `Medix.Web` = bilingual Razor UI (Arabic default RTL / English LTR via `medix.lang` cookie, zero CDN, all assets vendored locally) + `/api` + `Admin`, `Identity`, `Catalog`, `Purchasing`, and `Inventory` areas, SQL Server `MedixDev`, 66 passing tests.
- Known gaps: Sync Spike deferred; treasury cash movement on cash purchase/supplier payment awaits S7 Treasury module; GitHub branch protection not yet configured; S4 changes not committed yet.
- Open questions: see end of `docs/PROJECT.md`.

## Log (newest first, one line each)
- 2026-12-20 · S4: Inventory `stock_counts`, `stock_count_lines`, `adjustments`, `adjustment_lines` (`AddCountsAndAdjustments`), stock by batch, block/unblock, balance rebuild from movements, expiry alerts (branch `nearExpiryDays`), shortages report, opening stock `.xlsx`/`.csv` import & template, bilingual `Inventory` Razor area (zero CDN); 66/66 tests passing.
- 2026-12-20 · Redesigned login pages (`/account/login`, `/admin/login`) with modern split-card layout + show/hide password toggle; added bilingual Arabic (default RTL) / English (LTR) switching via `medix.lang` cookie (`POST /language/set`, vendored `adminlte.min.css`); 62/62 tests passing.
- 2026-12-20 · S3: Shared `LedgerEntity`/`DocumentLineEntity` + `ISharedSqlSession` atomic cross-module transaction; `identity.document_sequences` (`IDocumentNumberGenerator` + `IBranchDirectory`); `Medix.Modules.Inventory` core (`batches`, `stock_movements`, `stock_balances`, `IInventoryPoster`); `Medix.Modules.Purchasing` (`suppliers`, `purchase_invoices`, `purchase_invoice_lines`, `supplier_payments`, `supplier_ledger`, `PurchaseCalculator`); `Purchasing` Razor UI (barcode/keyboard invoice screen); 61/61 tests passing.
- 2026-12-20 · S2: Platform `master_drugs` + `master_drug_barcodes` + MiniExcel `.xlsx`/`.csv` import & template (`Admin` area + `/api/platform/master-drugs`); new `Medix.Modules.Catalog` (`categories`, `products`, `product_units`, `product_barcodes`), Arabic `search_text` search, barcode lookup, "Add from master catalog", pharmacy Excel import & template (`Catalog` Razor area + `/api/catalog`); 56/56 tests passing.
- 2026-12-20 · S1 core (Sync Spike deferred): Platform `plans`, `subscriptions`, `platform_admins` + `/api/platform` + `Admin` Razor area; Identity `branches`, `roles`, `role_permissions`, `user_roles`, `user_branches`, `refresh_tokens`, per-request security stamp validation (cookie + admin cookie + JWT), permission policies, `Identity` Razor area; tenant isolation/security/admin tests (46/46 passing).
- 2026-12-20 · Medix Core UI moved from React to ASP.NET Core MVC Razor Views + AdminLTE 4 + jQuery (ADR-008); host renamed Medix.Api → Medix.Web; cookie auth for UI, JWT for /api (ADR-015); React workspace parked for Phase 3.
- 2026-12-19 · S0: solution skeleton, EF base (schemas, snake_case, sequential GUIDs, rowversion, audit, tenant filter), Platform.tenants + Identity.users, JWT login, core-web login/shell, unit+integration tests, CI workflow. Docs moved to SQL Server (ADR-004), plain handlers (ADR-009), WinForms print agent (ADR-011).
- 2026-12-19 · Created CLAUDE.md and docs/ (PROJECT, ROADMAP, ARCHITECTURE, SYNC, DECISIONS, UI, database/*). Offline-first moved into MVP via Edge server per branch (ADR-003).
- 2026-12-14 · Original plan and brand pack (Medix-Project-Plan.pdf, Medix-Logo-Pack/).
