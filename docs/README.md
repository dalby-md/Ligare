# Ligare documentation

## Setup and use

- [Minimal hosting](adr-0004-minimal-hosting.md) — core requirement and design decisions for the browser and MCP
- [DEPLOYMENT.md](DEPLOYMENT.md) — Docker, SQLite, PostgreSQL, SQL Server (MSSQL), IIS, Demo Mode, and remote MCP setup
- [google-auth.md](google-auth.md) — Google OAuth sign-in setup, subdomains, consent screen publishing, and troubleshooting
- [entra-auth.md](entra-auth.md) — Microsoft Entra ID (OIDC) app registration, secret handling, provisioning, and troubleshooting
- [workstation-setup.md](workstation-setup.md) — Local .NET 10 development setup and EF Core migrations for all three providers
- [DATA_MODEL.md](DATA_MODEL.md) — Multi-tenant workspace, auth, and task data model
- [help/using-ligare.md](help/using-ligare.md) — In-app user guide and browser-safe keyboard shortcut map
- [help/mcp-server.md](help/mcp-server.md) — Remote Streamable HTTP MCP server and Personal Access Tokens
- [help/okf-layer.md](help/okf-layer.md) — Open Knowledge Format (OKF) layer
- [ai-assistants.md](ai-assistants.md) — Connecting AI assistants (Claude, Codex, Antigravity) to Ligare over MCP
- [what-is-okf.md](what-is-okf.md) — Background on the Open Knowledge Format

## Development and architecture

- [Product requirements](PRD.md) and [implementation plan](IMPLEMENTATION_PLAN.md)
- [Task bodies and embedded images](adr-0001-task-bodies-and-images.md)
- [Automatic database migrations](adr-0002-automatic-database-migrations.md)
- [PWA specification](pwa-spec.md) — installable, online-first app-shell PWA recommendations
- [Email sending and related issues](mails.md) — design notes, hosting/DNS considerations, and security issues (not yet implemented)
- [Test coverage and release checks](testing/ui-tests.md)
- [Domain documentation](agents/domain.md), [issue tracker](agents/issue-tracker.md) and [triage labels](agents/triage-labels.md)
- [Release downloads](../tools/downloads-weekly.ps1) grouped by the week each release was published
