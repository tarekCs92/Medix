# Medix: instructions for AI agents (Antigravity / Gemini and others)

The project's working guide is **`CLAUDE.md`** in this folder. It applies to you exactly as if it were written for you.

Before any task:
1. Read `CLAUDE.md` in full (domain hard rules, stack, conventions, doc map, commands, language).
2. Read the "Now" section of `docs/PROGRESS.md`.
3. Open only the docs and source files the task needs (doc map in `CLAUDE.md`); do not rescan the whole codebase.

Extra rules from the owner:
- Reply in Egyptian Arabic. Code, identifiers, commits and the English docs stay in English.
- Decisions already taken are final unless the owner reopens them: SQL Server; plain handlers with no MediatR/Mediator; Medix Core UI = ASP.NET Core MVC Razor + AdminLTE 4 RTL + jQuery 3.8 with assets vendored in `wwwroot`; WinForms Print Agent for printing; `src/frontend` (React) is parked for Phase 3, do not touch it.
- Ask before adding a library, changing a decision, or changing a schema in a way the docs don't already plan.
- Update the docs in the same change as the code ("Doc maintenance" in `CLAUDE.md`).
- A task is done only when `dotnet build src/backend` and `dotnet test src/backend` both pass (tests need a local SQL Server, default instance `.`).
- Never commit or push unless asked. Never print the dev login credentials in chat.
