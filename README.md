# Ligare

**Ligare** *(Latin: "to bind, connect")* is a keyboard-first, self-hosted, multi-user task workspace server forked from [OKF Todo](https://github.com/dalby-md/OKF-Todo).

## Minimal hosting requirements

Run Ligare as one ASP.NET Core 10 application behind HTTPS with a writable, persistent data directory. SQLite, database-backed attachments and local accounts work out of the box. A self-contained build includes the .NET runtime.

The browser and all 40 MCP tools use ordinary HTTP requests and responses. The host can buffer responses. Ligare needs no WebSockets, SignalR, server-sent events, background worker, container or separate database service. See [minimum host and deployment](docs/DEPLOYMENT.md#minimum-host).

## Features

- **Multi-database support:** **SQLite** out of the box, **PostgreSQL**, and **SQL Server (MSSQL)** with separate EF Core migration assemblies.
- **Flexible deployment & authentication:** `Personal` (single-owner) or `MultiUser` (shared workspaces + RBAC roles `Owner` / `Editor` / `Viewer`), with Local Identity, **Google OAuth**, and **Microsoft Entra ID (OIDC)**.
- **Built-in OAuth setup guidance:** `appsettings.json` keeps simple `Enabled` (`true` / `false`) flags for Google and Entra ID, while **Settings → General → External sign-in** lets System Admins toggle whether setup instructions appear on `/login.html` (on by default).
- **Browser-safe keyboard navigation & searchable help:** Editor-safe `Ctrl/Cmd+S`, `Ctrl+Shift+F`, and `Alt+<key>` shortcuts everywhere, paired with a searchable **Keyboard shortcuts** modal (`?`).
- **Remote AI / MCP integration:** Scoped Personal Access Tokens (`Bearer`) and a Streamable HTTP MCP endpoint (`/mcp`) with **Open Knowledge Format (OKF)** resources (`okf://todo/index.md` and `GET /api/okf/index.md`).
- **Workspace updates:** The visible tab checks for changes every 10 seconds. It refreshes the task lists and leaves the open editor alone. You can install the web app and export a workspace as JSON.

---

## Quick Start

### Run locally (.NET 10 SDK)

```bash
git clone https://github.com/dalby-md/Ligare.git
cd Ligare
dotnet run --project Ligare.Web
```

Open `http://localhost:5000`, create the initial System Admin account, and press **`?`** to explore the keyboard shortcuts.

### Run with Docker Compose

Choose one profile. SQLite needs no database credentials. For PostgreSQL, set `POSTGRES_PASSWORD`. For SQL Server, set `MSSQL_SA_PASSWORD`. Supply the value in your shell environment or in an untracked `.env` file beside `docker-compose.yml`.

```bash
# SQLite profile
docker compose --profile sqlite up -d --build

# PostgreSQL profile
docker compose --profile postgres up -d --build

# SQL Server (MSSQL) profile
docker compose --profile mssql up -d --build
```

---

## Google & Microsoft Entra ID Sign-In

External providers in `Ligare.Web/appsettings.json` use simple boolean `"Enabled": true | false` flags. By default, when a provider is not yet enabled, a collapsible setup guide is shown on `/login.html` and inside **Settings → General → External sign-in** (where a System Admin can toggle **Show info / Hide** at any time, persisted in the database).

### Quick Google OAuth setup

1. In Google Cloud Console (**APIs & Services → Credentials → Create Credentials → OAuth client ID → Web application**), add the redirect URI:
   - Local: `http://localhost:5000/signin-google`
   - Production: `https://<your-domain>/signin-google`
2. Store credentials with `dotnet user-secrets` (recommended so secrets stay out of Git):
   ```bash
   dotnet user-secrets init --project Ligare.Web
   dotnet user-secrets set "Auth:Google:Enabled" "true" --project Ligare.Web
   dotnet user-secrets set "Auth:Google:ClientId" "YOUR_GOOGLE_CLIENT_ID" --project Ligare.Web
   dotnet user-secrets set "Auth:Google:ClientSecret" "YOUR_GOOGLE_CLIENT_SECRET" --project Ligare.Web
   ```
3. Run `ASPNETCORE_ENVIRONMENT=Development dotnet run --project Ligare.Web` in Bash to load user secrets.

See [docs/DEPLOYMENT.md](docs/DEPLOYMENT.md) for Google OAuth, Microsoft Entra ID, SQLite, SQL Server, PostgreSQL, Docker and IIS setup.

---

## Solution Layout

| Project / Folder | Purpose |
| :--- | :--- |
| `Ligare.Web` | ASP.NET Core 10 web server, static SPA (`wwwroot`), auth endpoints, workspace revision checks, `/mcp` endpoint |
| `Ligare.Core` | Shared domain entities, EF Core `AppDbContext`, multi-tenant services, and 40 MCP tools |
| `Ligare.Data.Sqlite` | SQLite EF Core provider extensions & migrations |
| `Ligare.Data.Postgres` | PostgreSQL (Npgsql) EF Core provider extensions & migrations |
| `Ligare.Data.SqlServer` | SQL Server (MSSQL) EF Core provider extensions & migrations |
| `Ligare.Tests` | Domain, database, HTTP and MCP tests with PostgreSQL and SQL Server on Ubuntu and SQLite on Windows |
| `tests/playwright` | Headless and interactive Microsoft Edge tests against the published app |
| `docs/` | Deployment, data model, workstation setup, AI assistant guides, and in-app help |

---

## Tests

```bash
dotnet test Ligare.slnx -c Release
npm ci --prefix tests/playwright
npm --prefix tests/playwright test
```

See [test coverage and prerequisites](docs/testing/ui-tests.md) and [interactive Playwright checks](docs/testing/interactive-repository-check.md).

---

## Documentation

See the [documentation index](docs/README.md) for product requirements, implementation plans and architecture decisions.

- [docs/DEPLOYMENT.md](docs/DEPLOYMENT.md) — Docker, SQLite, PostgreSQL, SQL Server, Google OAuth, Entra ID, IIS, and MCP setup
- [docs/workstation-setup.md](docs/workstation-setup.md) — Local setup and [PowerShell migrations for SQLite, SQL Server and PostgreSQL](docs/workstation-setup.md#adding-ef-core-migrations)
- [docs/DATA_MODEL.md](docs/DATA_MODEL.md) — Multi-tenant workspace & task schema
- [docs/help/using-ligare.md](docs/help/using-ligare.md) — User guide & browser-safe keyboard shortcut map
- [docs/help/mcp-server.md](docs/help/mcp-server.md) — Remote MCP server & Personal Access Tokens
- [docs/what-is-okf.md](docs/what-is-okf.md) — About the Open Knowledge Format (OKF)

## Support

Ask questions in [Discussions](https://github.com/dalby-md/Ligare/discussions), [report a bug or request a feature](https://github.com/dalby-md/Ligare/issues/new/choose), or [report a security vulnerability privately](SECURITY.md).

## License

Ligare is a web adaptation of [OKF Todo](https://github.com/dalby-md/OKF-Todo) and is distributed under the [MIT License](LICENSE). See [third-party notices](THIRD-PARTY-NOTICES.md) for bundled components.
