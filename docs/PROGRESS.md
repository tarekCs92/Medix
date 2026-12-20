# Progress

## Now
- Phase: **1 · MVP**, S0 done (2026-12-19; UI switched to Razor 2026-12-20), **S1 core done** (2026-12-20; Sync Spike deferred). Next: **Sync Spike** (if reopened) or **S2** (catalog/master drugs).
- Working: `Medix.Web` = Razor UI (AdminLTE 4 RTL, jQuery) + `/api` + `Admin` area (Cloud-only) + `Identity` area (branches, roles, users), SQL Server `MedixDev`, cookie/admin-cookie/JWT auth with per-request `security_stamp` checks, refresh-token rotation & reuse protection, permission policies, 46 passing tests.
- Known gaps: Sync Spike deferred; GitHub branch protection not yet configured.
- Open questions: see end of `docs/PROJECT.md`.

## Log (newest first, one line each)
- 2026-12-20 · S1 core (Sync Spike deferred): Platform `plans`, `subscriptions`, `platform_admins` + `/api/platform` + `Admin` Razor area; Identity `branches`, `roles`, `role_permissions`, `user_roles`, `user_branches`, `refresh_tokens`, per-request security stamp validation (cookie + admin cookie + JWT), permission policies, `Identity` Razor area; tenant isolation/security/admin tests (46/46 passing).
- 2026-12-20 · Medix Core UI moved from React to ASP.NET Core MVC Razor Views + AdminLTE 4 + jQuery (ADR-008); host renamed Medix.Api → Medix.Web; cookie auth for UI, JWT for /api (ADR-015); React workspace parked for Phase 3.
- 2026-12-19 · S0: solution skeleton, EF base (schemas, snake_case, sequential GUIDs, rowversion, audit, tenant filter), Platform.tenants + Identity.users, JWT login, core-web login/shell, unit+integration tests, CI workflow. Docs moved to SQL Server (ADR-004), plain handlers (ADR-009), WinForms print agent (ADR-011).
- 2026-12-19 · Created CLAUDE.md and docs/ (PROJECT, ROADMAP, ARCHITECTURE, SYNC, DECISIONS, UI, database/*). Offline-first moved into MVP via Edge server per branch (ADR-003).
- 2026-12-14 · Original plan and brand pack (Medix-Project-Plan.pdf, Medix-Logo-Pack/).
