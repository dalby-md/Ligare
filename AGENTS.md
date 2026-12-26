# AGENTS.md — Ligare

**Ligare** is an ASP.NET Core 10 multi-user web task workspace server (forked from [OKF Todo](https://github.com/dalby-md/OKF-Todo)), powered by the Open Knowledge Format (OKF).

## Core requirement: minimal hosting

Keep the browser and MCP usable on one ASP.NET Core instance with ordinary HTTPS, local accounts and SQLite on writable persistent storage. Do not require streaming, WebSockets, SignalR, extra public ports, worker services, containers or an external database. Keep alternatives optional. Cover this path in the HTTP and browser tests and document any change to the minimum in [ADR 0004](docs/adr-0004-minimal-hosting.md).

## Architecture

- `Ligare.Core` — Domain entities (`TaskItem`, `TaskList`, `Workspace`, `WorkspaceMember`, `WorkspaceInvite`, `ApiToken`, etc.), `AppDbContext` (EF Core `IdentityDbContext` with global `WorkspaceId` query filters), services, options (`AppOptions.cs`), and 40 MCP tools.
- `Ligare.Data.Sqlite`, `Ligare.Data.Postgres` & `Ligare.Data.SqlServer` — Provider-specific EF Core configuration and migrations. For every schema change, run `.\tools\add-migration.ps1 -Name <Name>` and review the migrations and snapshots for SQLite, SQL Server and PostgreSQL.
- `Ligare.Web` — ASP.NET Core 10 host (`Program.cs`), Minimal API endpoints (`AuthEndpoints`, `BridgeEndpoints`, `WorkspaceAndTokenEndpoints`), workspace revision polling, JSON replies on the Streamable HTTP MCP endpoint (`/mcp`), and static SPA (`wwwroot/`).
- `Ligare.Tests` — Integration tests using `WebApplicationFactory<Program>`.

## Key Conventions

- **Auth providers, System admin settings & Demo Mode:** `Auth:Google:Enabled` and `Auth:EntraId:Enabled` are booleans in config (schemes register at startup whenever credentials exist). Server-wide admin settings (`showExternalAuthInfo`, `loginBanner`, runtime toggles for Local/Google/Entra ID, and `allowSystemAdminLogEntryDeletion`) are stored in the System Admin user's `UserPreferences` and managed in **Settings → System admin** (`PUT /api/auth/settings`). Setting `Demo:UserRetentionDays > 0` activates Demo Mode (Google-only login with disabled preview controls, `UNDERSTOOD` modal, upper expiry warning bar, and automatic deletion of non-admin users and owned workspaces).
- **Browser-safe hotkeys:** Never bind desktop F-keys (`F1`–`F9`) or `Ctrl+Tab`. Prefer modifier shortcuts (`Ctrl/Cmd+S`, `Ctrl+Shift+F`, `Alt+<key>`) that work everywhere, keeping `?` as the only single-key shortcut outside inputs, and keep `docs/help/using-ligare.md` (`## Hotkey map`) in sync with `Ligare.Web/wwwroot/js/app.js`.
- **In-app modals:** Never use native `window.prompt()` or `window.alert()` in web UI code; use `.modal-overlay` dialogs.
- **Verification:** Run `dotnet test Ligare.slnx` and confirm 0 warnings, 0 errors, and all tests passing before finishing any change.
