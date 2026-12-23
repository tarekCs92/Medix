# Architecture

Status: Phase 1 MVP (S0–S9) implemented (2026-12-21): SharedKernel, Infrastructure (`OutboxInterceptor`), Platform + Identity (`identity.nodes`) + Catalog + Inventory + Purchasing (`SupplierImport`) + Treasury + Customers (`CustomerImport`) + Sales + Sync (`Medix.Modules.Sync` incl. daily local backup & safe Edge auto-update), `Medix.Web` host (native Windows Service via `Microsoft.Extensions.Hosting.WindowsServices`, security headers, bilingual Razor UI incl. `Areas/Reports`, `Areas/Sync`, `Identity/Migration` center + live header sync pill + `/` dashboard + `/api` + SignalR `/hubs/print`), `src/agent/Medix.PrintAgent`, and `deploy/` Inno Setup + PowerShell installers.

## Topology
```mermaid
flowchart LR
  subgraph Cloud
    API[Medix.Web Mode=Cloud<br/>Razor UI + /api] --- PG[(SQL Server)]
    ADMIN[browser: platform admin area] --> API
    OWNER[browser: owner dashboard / settings] --> API
    SITE[customer site/app: Phase 3, React]
  end
  subgraph Branch["Branch (one per pharmacy branch)"]
    EDGE[Medix.Web Mode=Edge<br/>Windows Service] --- LPG[(SQL Server Express)]
    T1[POS terminal 1<br/>browser + Print Agent] --> EDGE
    T2[POS terminal 2<br/>browser + Print Agent] --> EDGE
    EDGE -. "print jobs (SignalR)" .-> T1
    T1 --- PRN[80mm printer / cash drawer]
  end
  EDGE <-- "sync: push outbox / pull changes (HTTPS)" --> API
```
- **One codebase, two modes.** `Medix.Web` runs as Cloud (all tenants) or Edge (one tenant, one branch). Mode set by config.
- **Single writer per branch.** Branch transactional data (sales, purchases, stock, shifts) is written only on the branch's Edge node. Cloud is read-only for it (reports, dashboards). This removes most sync conflicts.
- Cloud owns: platform data (tenants, plans, master drugs), and is the arbiter for tenant-shared data (products, customers, suppliers, users).
- Single-PC pharmacy: Edge + POS UI on the same machine. Multi-PC: one PC is the Edge server, others open `http://<edge-host>:5080` on the LAN.
- Barcode scanners act as keyboards (no driver). Printing: WinForms Print Agent on each cashier PC, jobs relayed by the Edge server (ADR-011).

## Print Agent (implemented, S5)
```
src/agent/Medix.PrintAgent/   .NET 10 WinForms tray app (Windows only)
  - SignalR client → Edge /hubs/print (register terminal + printers, receive jobs)
  - Receipt renderer: PrintDocument/GDI+ from receipt JSON (80mm, RTL, pharmacy logo)
  - Label renderer: product name, price, Code 128 (hub message `PrintLabels`)
  - Cash drawer: raw ESC/POS via winspool
  - Settings form: Edge URL, terminal name, printer, test print; auto-start with Windows
```

## Backend solution layout
```
src/backend/
  Medix.slnx                   (+ Directory.Build.props, Directory.Packages.props: central versions, warnings as errors)
  src/
    Medix.Web/                 host: Program.cs, mode switch, auth (cookie UI + JWT /api), module registration
                               Razor UI: Controllers/, Views/ (Areas/<Module>/ as modules get screens), wwwroot/lib (vendored AdminLTE, Bootstrap, jQuery)
    Medix.SharedKernel/        base entities, Result, errors, clock, IDs (sequential GUID), tenant context, permissions constants
    Medix.Infrastructure/      EF base DbContext, interceptors (audit, outbox), SQL Server conventions, background jobs
    Modules/
      Medix.Modules.Platform/   tenants, plans, subscriptions, master drugs
      Medix.Modules.Identity/   branches, nodes, users, roles, permissions, auth, document sequences, manager PIN approval, activity log
      Medix.Modules.Catalog/    categories, products, units, barcodes
      Medix.Modules.Inventory/  batches, stock movements/balances, counts, adjustments, shelves, price changes
      Medix.Modules.Purchasing/ suppliers, purchase orders/invoices/returns, supplier file import, supplier payments/ledger
      Medix.Modules.Sales/      sales invoices/returns, payments, delivery orders, POS queries
      Medix.Modules.Customers/  customers, customer ledger/payments, loyalty points, monthly refills
      Medix.Modules.Treasury/   shifts, cash movements
      Medix.Modules.Reporting/  read-only report queries (Dapper/SQL views allowed)
      Medix.Modules.Sync/       outbox/inbox, push/pull endpoints, sync worker (Edge), node auth
  tests/
    Medix.UnitTests/  Medix.IntegrationTests/ (WebApplicationFactory + throwaway SQL Server DB per test class)  Medix.ArchitectureTests/ (planned: module boundaries)
```
Implemented so far: `Medix.SharedKernel`, `Medix.Infrastructure`, `Platform`, `Identity`, `Catalog`, `Inventory`, `Purchasing`, `Treasury`, `Customers`, `Sales`, `Sync`, `Medix.Web`, both test projects, and `src/agent/Medix.PrintAgent`. Tests run on Microsoft.Testing.Platform (global.json) with xUnit v3.

Each module project: `Domain/` (entities), `Features/` (one file per use case: request, validator, handler), `Infrastructure/` (DbContext, EF configs, Migrations), `Contracts/` (the only public API for other modules), and `<Module>Module.cs` (DI registration + `Map<Module>Endpoints`). Modules reference only SharedKernel and other modules' `Contracts`.

## Module dependencies (allowed calls through Contracts)
- Sales → Catalog (product/unit lookup), Inventory (FEFO pick, post movements), Customers (credit, loyalty, refills), Treasury (cash movements), Identity (`IManagerApproval`, `IActivityLog`)
- Purchasing → Catalog, Inventory (create batch, post movements), Treasury
- Inventory → Catalog
- Customers → Catalog (names and units of refill items)
- Everything → Identity (current user/branch/permissions), Platform (tenant/subscription)
- Sync → all (generic entity registry), nobody → Sync except via outbox interceptor

## Cross-cutting
| Concern | Choice |
|---|---|
| API style | Minimal APIs, `MapGroup("/api/<module>")` per module, OpenAPI |
| Use-case dispatch | Plain handler classes injected into endpoints, no mediator library (ADR-009) |
| Validation | FluentValidation |
| Errors | RFC 7807 ProblemDetails, `Result<T>` in application layer |
| Auth | JWT access (15 min) + refresh tokens; permission policies; Edge issues its own tokens for offline login |
| Tenancy | `ITenantContext` from token; EF global filter on `tenant_id`; Edge pins one tenant |
| Transactions | One DbContext transaction per command; cross-module posting via a shared connection/transaction (same DB) |
| Audit | Interceptor sets created_/updated_ fields; full audit log later |
| Background jobs | Hosted services first; Hangfire when scheduling is needed (expiry alerts, nightly reports) |
| Cache | IMemoryCache; Redis/Valkey deferred (ADR-010) |
| Logging | Serilog → console + rolling file (Edge) / Seq or cloud sink (Cloud) |
| Files | Local disk (Edge), S3-compatible storage (Cloud) for logos/prescriptions |
| Real-time | SignalR (Phase 3 online orders; sync status in UI) |

## Web UI (Medix Core screens, in `Medix.Web`)
- ASP.NET Core MVC + Razor Views, AdminLTE 4 RTL, jQuery 3.8, Readex Pro, all served from `wwwroot` (no CDN, works offline on Edge). See ADR-008, `docs/UI.md`.
- Layouts: `Views/Shared/_Layout.cshtml` (navy sidebar, header with pharmacy + user menu), `_AuthLayout.cshtml` (login/error).
- Controllers call module handlers directly (same plain handlers as the API). Each module's screens go in `Areas/<Module>/` when that module gets UI.
- MVC filters: `RequestValidationFilter` runs FluentValidation on JSON bodies (same rules as `/api`), `BusinessExceptionFilter` turns `BusinessRuleException` into 409/4xx with an Arabic message.
- Interactive screens (POS cart, search-as-you-type): jQuery AJAX to MVC actions returning partial views or JSON, antiforgery header added by `wwwroot/js/site.js`.
- Platform admin (tenants, plans, master drugs) = an `Admin` area in the same app, Cloud mode only.
- Same UI on Cloud and Edge; Edge hides cloud-only parts (pharmacy code on login, admin area).

## Parked: React workspace (`src/frontend`, Phase 3)
npm workspaces with `core-web` (S0 login prototype), `ui` (brand tokens), `api-client` (orval → TanStack Query). Not used by Medix Core; kept as the base for the Phase 3 customer site/app, which talks to `/api` with JWT.

## Edge packaging (implemented, S9)
- Self-contained .NET `win-x64` publish hosted natively as Windows Service `MedixEdge` (`Microsoft.Extensions.Hosting.WindowsServices`); scripts + Inno Setup `.iss` definitions in `deploy/`.
- `deploy/install-edge.ps1`: silent SQL Server Express (`MEDIX`) check/install, random 48-byte JWT signing key, firewall rule for port 5080, service registration with auto-restart.
- Auto-update: `AutoUpdateWorker` downloads staged `.zip` from Cloud `/api/sync/releases/*`, verifies SHA-256, blocks apply while shifts are open; `deploy/apply-update.ps1` handles atomic swap + health-check rollback.
- Daily local `BACKUP DATABASE` (`.bak` + `.sha256`, no `COMPRESSION` for Express) via `DatabaseBackupWorker` + retention pruning; restore path = reinstall + bootstrap from Cloud.

## Cloud hosting (proposal)
Start: Azure App Service + Azure SQL Database, or a Windows VPS with SQL Server Web edition from the host (cheapest licence). Offsite DB backups. Decide before Phase 2.

## Versions
.NET 10 LTS · ASP.NET Core MVC (Razor) · EF Core 10 · SQL Server 2022+ (Edge: 2025 Express) · AdminLTE 4.10 · Bootstrap 5.3 · jQuery 3.8 · Bootstrap Icons. Phase 3 (parked): React 19 · TypeScript · Vite · TanStack Query.
