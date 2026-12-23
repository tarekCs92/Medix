# Medix — working guide for Claude

Medix = multi-tenant pharmacy platform for Egypt. Two products:
- **Medix Core** (CURRENT FOCUS): pharmacy ERP/POS: batch+expiry inventory, purchasing, barcode POS, returns, customer credit, shifts, reports. **Offline-first**: every branch runs a local Edge server that keeps working with no internet and syncs with the Cloud when online.
- **Medix** (Phase 3, later): customer site/app. Each pharmacy gets a branded page + QR; customers order from the pharmacy's real (synced) stock.

Brand name is **Medix** (repo folder is "Medex"). Source docs: `Medix-Project-Plan.pdf`, `Medix-Logo-Pack/`.

## Where we are
Read the "Now" section of `docs/PROGRESS.md` first. Update it at the end of every work session.

## Doc map: read ONLY what the task needs
| Need | File |
|---|---|
| Product scope, users, business (Arabic) | `docs/PROJECT.md` |
| Medix Core plan, sprints, checklist (Arabic) | `docs/ROADMAP.md` |
| What to build next in Core, by priority (Arabic) | `docs/IMPROVEMENT_PLAN.md` |
| System design, solution layout, modules, stack | `docs/ARCHITECTURE.md` |
| Offline/Edge sync protocol | `docs/SYNC.md` |
| DB conventions + table index | `docs/database/README.md` |
| Tables of one module | `docs/database/<module>.md` |
| Why a choice was made | `docs/DECISIONS.md` |
| Colors, font, RTL, POS UX rules | `docs/UI.md` |

Trust these docs. Do not re-scan the whole codebase to rediscover what they already say; open only the files you are changing.

## Doc maintenance (mandatory, same change as the code)
1. Schema change (table/column/index/enum/migration) → update `docs/database/<module>.md`, set the table's status (`planned` / `implemented: <MigrationName>`).
2. New or changed technical decision → add/edit an ADR in `docs/DECISIONS.md` (max ~10 lines).
3. Roadmap item started/finished → tick it in `docs/ROADMAP.md` + one dated line in `docs/PROGRESS.md`.
4. Sync behaviour change → `docs/SYNC.md`. New module/project/endpoint group → `docs/ARCHITECTURE.md`.
5. Style: terse tables and bullets, no padding. Mark planned vs implemented. Dates absolute (YYYY-MM-DD).

## Domain hard rules (never break)
- Every tenant table has `tenant_id`; EF global query filter; cross-tenant isolation tests.
- Stock changes ONLY through append-only `inventory.stock_movements`; `stock_balances` is a derived cache.
- Quantities stored as integer **base units** (smallest unit); products have units with `factor` to base.
- Selling price and cost live on the **batch** (lot), not only on the product.
- Posted documents are immutable; corrections go through returns/adjustments/reversals.
- IDs are sequential GUIDs generated in the app (`NewId.Next()`, SQL Server-friendly order): offline-safe, no identity ints.
- **Single writer per branch**: a branch's transactional data is written only on that branch's Edge node.
- Timestamps `datetimeoffset` in UTC; display in Africa/Cairo. Money `decimal(18,2)`, costs `decimal(18,4)`. All text `nvarchar`.

## Stack (details in ARCHITECTURE.md)
.NET 10 LTS (ASP.NET Core, Minimal APIs, EF Core 10) · SQL Server (cloud + edge; Express on edge) · plain handlers, no mediator lib · ASP.NET Core MVC + Razor Views (AdminLTE 4 RTL, jQuery 3.8, assets vendored in wwwroot) for all Medix Core screens · cookie auth for UI, JWT for /api · xUnit · WinForms Print Agent. React workspace `src/frontend` is parked for Phase 3.

## Conventions
- Code, identifiers, commits, DB names: English. UI: Arabic-first RTL, English second.
- DB: snake_case, one SQL schema per module (`catalog.products`).
- Backend modules talk through public contracts / in-process events, never through another module's DbContext or tables.
- Layout: `src/backend` (Medix.slnx; host + UI = `src/Medix.Web`), `src/frontend` (parked React, Phase 3), `.github/workflows/ci.yml`.

## Commands (PowerShell/bash, from repo root)
| Task | Command |
|---|---|
| Build backend | `dotnet build src/backend` |
| Test backend (needs local SQL Server or env `MEDIX_TEST_SQL`) | `dotnet test src/backend` |
| Run app (UI at http://localhost:5080, migrates + seeds `MedixDev`, API docs at /scalar) | `dotnet run --project src/backend/src/Medix.Web` |
| Add migration (example: Identity) | `dotnet ef migrations add <Name> --project src/backend/src/Modules/Medix.Modules.Identity --startup-project src/backend/src/Medix.Web --context IdentityDbContext --output-dir Infrastructure/Migrations` |
| Parked React (Phase 3): install / typecheck / build | `cd src/frontend; npm install; npm run typecheck; npm run build` |
Dev login: pharmacy code, user and password are the `Seed` values in `src/backend/src/Medix.Web/appsettings.Development.json`.

## Language
The user writes Egyptian Arabic: answer in Egyptian Arabic. Docs Claude reads often are English (cheaper in tokens); product and plan docs are Arabic.
