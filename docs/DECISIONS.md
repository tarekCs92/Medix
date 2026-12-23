# Decisions (ADR-lite)
Format: status · date · decision · why · alternatives. Statuses: `accepted`, `proposed` (needs user confirmation), `superseded by ADR-x`.

## ADR-001 Modular monolith · accepted · 2026-12-14
One API split into modules (Platform, Identity, Catalog, Inventory, Purchasing, Sales, Customers, Treasury, Reporting, Sync). Easier to build/deploy for 1–2 devs; a module can be extracted later.

## ADR-002 .NET 10 LTS + EF Core · accepted · 2026-12-14
LTS support, performance, team skill. Database engine: see ADR-004 (SQL Server; the original PostgreSQL choice is superseded).

## ADR-003 Offline-first via an Edge server per branch · accepted · 2026-12-19
Supersedes "PWA + IndexedDB for the POS screen only" from the original plan. Each branch runs the same API in `Mode=Edge` with a local DB; all branch work happens locally and syncs to Cloud. Why: Egyptian pharmacy internet is unreliable; the whole system (purchasing, counts, shifts), not just POS, must work offline; LAN terminals share one consistent stock; local printing/cash-drawer access. Alternatives: PWA/IndexedDB per browser (data stuck per device, eviction risk, hard multi-terminal consistency); Electron/Tauri app with SQLite per PC (same multi-terminal problem).

## ADR-004 SQL Server on Cloud and Edge · accepted (user decision) · 2026-12-19
Supersedes ADR-002's PostgreSQL choice. Stack = .NET (ASP.NET Core) + SQL Server + EF Core. One provider everywhere = one migrations set. Edge: SQL Server 2025 Express (free, silent install; limits: 50 GB per DB, ~1.4 GB buffer pool, 1 socket/4 cores — enough for one branch). Cloud: needs a paid edition (Azure SQL / Web / Standard), choice pending. Applied: sequential GUIDs (ADR-005), `rowversion` as sync cursor, `nvarchar` for all text, normalized Arabic `search_text` instead of pg_trgm.

## ADR-005 Sequential GUIDs generated in the app · accepted · 2026-12-19
`NewId.Next()` in SharedKernel: random GUID with a 48-bit ms timestamp in bytes 10–15 (the bytes SQL Server sorts first) → offline-safe, no collisions, low index fragmentation. UUIDv7 rejected: SQL Server sorts its timestamp bytes last. Order-sensitive things use explicit columns (outbox `seq`, `occurred_at`).

## ADR-006 Single writer per branch · accepted · 2026-12-19
Branch transactional data is written only on its Edge node; Cloud is read-only for it. Removes conflicts for sales/stock. Only tenant-shared data (products, customers, suppliers, users) can conflict → LWW + conflict log.

## ADR-007 Append-only ledgers, immutable posted documents · accepted · 2026-12-14
Stock, supplier/customer balances and cash are sums of ledger rows. Any number is traceable; sync is insert-only.

## ADR-008 Pharmacy UI: ASP.NET Core MVC (Razor Views) + AdminLTE 4 + jQuery · accepted (user decision) · 2026-12-20
Medix Core screens (POS, inventory, purchasing, reports, settings, platform admin) are server-rendered Razor views in `Medix.Web`, one .NET codebase, no separate SPA build. AdminLTE 4 (MIT, Bootstrap 5.3, ships an RTL CSS) for layout; jQuery 3.8 + jquery-validation(-unobtrusive) for forms and AJAX (POS cart). jQuery 4 rejected for now: unobtrusive validation still calls removed APIs. All assets vendored in `wwwroot/lib` (Edge must work offline, no CDN). Replaces the earlier Ant Design + Refine proposal. The React workspace (`src/frontend`) is parked for the Phase 3 customer site/app.

## ADR-009 Plain handlers, no mediator library · accepted (user decision) · 2026-12-19
No MediatR (commercial licence since 2025) and no `Mediator` package. Each use case = one handler class (`CreateSaleHandler.Handle(cmd, ct)`) registered in DI and injected into its endpoint. Commands/queries stay separate (CQRS style). Cross-cutting concerns are our own code: validation via a Minimal API endpoint filter (FluentValidation), transaction + outbox via a `UnitOfWork` that command handlers call at the end, logging via Serilog request logging.

## ADR-010 Defer Redis · accepted · 2026-12-19
IMemoryCache is enough for MVP; Edge must stay light. Revisit for Cloud scale-out (consider Valkey).

## ADR-011 Printing via a WinForms Print Agent · accepted (user decision) · 2026-12-19
UI stays in the browser (React). Printing = a small .NET WinForms app/exe on the cashier PC that gets called to print and open the cash drawer. Exact invocation is finalized in S5; current design below (alternative: custom URL protocol `medix-print://` launching the exe).
Each cashier PC runs `Medix.PrintAgent`: a .NET 10 WinForms tray app that only prints and opens the cash drawer.
- Agent connects outbound to the Edge server over SignalR (`/hubs/print`) and registers its terminal name + installed printers. Browser sends `POST /api/print` with terminal id; Edge relays the job to that terminal's agent. No browser→localhost calls (avoids Chrome Local Network Access prompts). Works fully offline on the LAN.
- Browser ↔ terminal pairing: chosen once per PC, stored in localStorage.
- Receipt drawn in C# with `PrintDocument` (GDI+, RightToLeft) from receipt JSON → Windows driver renders Arabic correctly, silent print to the configured printer.
- Cash drawer: raw ESC/POS pulse bytes via winspool RAW printing.
- Fallback when no agent is connected: browser `window.print()` of an 80mm HTML receipt.
- Phase 3: Edge pushes online-order slips to the agent for automatic printing.

## ADR-013 npm workspaces instead of pnpm · accepted · 2026-12-19
npm ships with Node, nothing extra to install on dev machines or CI. Applies only to the parked React workspace (`src/frontend`, Phase 3); Medix Core UI needs no Node (ADR-008).

## ADR-014 Tests on real SQL Server, Microsoft.Testing.Platform · accepted · 2026-12-19
No Docker on dev machines, so no Testcontainers: integration tests create a throwaway DB (`MedixTest_<guid>`) on the local SQL Server (or `MEDIX_TEST_SQL`; CI uses a SQL Server service container) and drop it after. .NET 10 SDK requires opting into MTP (`global.json` "test.runner") for xUnit v3.

## ADR-015 Cookie sign-in for the UI, JWT bearer for /api · accepted · 2026-12-20
One default policy scheme picks per request: paths under `/api` use JWT bearer (sync, Print Agent, Phase 3 apps), everything else uses the `medix.auth` cookie (HttpOnly, SameSite=Lax, Secure follows the request because Edge serves the LAN over http, 12 h sliding). The cookie never opens `/api`, so JSON endpoints need no CSRF tokens; UI forms and jQuery AJAX go to MVC actions that require the antiforgery token (global filter). Both share the same claims and the same `SignInHandler`.

## ADR-012 Docs language split · accepted · 2026-12-19
Docs Claude reads often (CLAUDE.md, ARCHITECTURE, SYNC, database/*, DECISIONS, UI) in English to save tokens; PROJECT and ROADMAP in Arabic for the team.

## ADR-016 Native Edge Windows Service, Express-safe local backups, and safe auto-update · accepted (user decision) · 2026-12-21
Approved adding `Microsoft.Extensions.Hosting.WindowsServices` (`10.0.16`) so `Medix.Web` runs natively as the `MedixEdge` Windows Service (`ContentRootPath = AppContext.BaseDirectory` when hosted as a service). Daily local backups use `BACKUP DATABASE ... WITH INIT` without `COMPRESSION` (SQL Server Express compatibility) plus a `.sha256` sidecar and retention pruning. Edge auto-updates download from Cloud `/api/sync/releases/*` (strict filename allowlist against path traversal), verify SHA-256, and refuse to apply while any shift is open.

## ADR-017 App locks for stock, shifts and request ids · accepted · 2026-12-23
Read-then-write checks (stock left, one open shift, already posted?) take `sp_getapplock` inside the shared transaction (`ISharedSqlSession.AcquireLockAsync`), not serializable isolation: short, named, no deadlock-prone range locks. Sales and returns carry a `client_request_id` made by the screen; a resend (double click, dropped LAN) returns the first document. `ExpectedTotal` makes the server refuse (409) a total the cashier did not see.

## ADR-018 Refund what was paid · accepted · 2026-12-23
Invoice discount and rounding are spread over the lines without losing a piaster, and a refund is the line's paid share, never list price. Cash/card refunds are capped at the paid part of the invoice; the unpaid credit part goes back to the customer's account.

## ADR-019 Single-writer guard in the numbering service · accepted · 2026-12-23
ADR-006 was only a convention. Every posted document asks `IDocumentNumberGenerator` for a number, so the check lives there and new modules get it for free.

## ADR-020 Prices change in place on the batch, with a record · accepted · 2026-12-23
Official prices change often. Splitting lots or re-receiving stock would invent movements, so `ChangePricesHandler` edits `batches.sell_price` and writes an immutable `price_changes` document (old, new, stock). It runs under the exclusive stock lock, all or nothing, and refuses (409) a line whose old price is no longer the current one. Two lots may now share a key, so the batch index is no longer unique; receiving picks one of them. Posted sales keep their own price.

## ADR-021 Supplier files become drafts, never posted documents · accepted · 2026-12-23
Import reads xlsx/csv, guesses the columns, and matches items by barcode → learned match → exact name; a similar name is only a suggestion the user must confirm. The result is a normal draft invoice checked against the paper before posting. Mappings and matches are `local`: they are helpers, and re-learning after a reinstall is cheap.

## ADR-022 Manager PIN on the cashier's screen, and an explicit activity log · accepted · 2026-12-23
An action above the cashier's permissions is approved by sending a manager id + PIN with the same request; it covers that request only. The PIN is separate from the password (4–6 digits, hashed, lockout after 5 failures) and is checked before the transaction so failures are counted. The owner's log is its own append-only table written by the handlers, not a generic row audit: it answers "who gave a discount and who approved", and syncs to the Cloud.

## ADR-023 Loyalty points are kept per branch · accepted · 2026-12-23
An offline branch cannot see what another branch redeemed, so a tenant-wide balance could be spent twice. Points are an append-only ledger per customer and branch. Credit earns nothing; a return takes back its share of earned points and gives back its share of redeemed ones. Redeemed points count as a discount outside the cashier's discount limit.

## ADR-024 Cash on delivery is a payment method that settles later · accepted · 2026-12-23
A delivery sale is a normal posted invoice, so stock leaves at once. Unpaid money sits in a `cod` payment row; collecting it reverses that row and adds the real method in the shift of whoever receives it. Until then a return can only reduce what is to be collected. The fee is income, not an invoice line, so sales and profit stay about goods. Couriers are names, not users.
