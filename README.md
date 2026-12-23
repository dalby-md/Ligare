# Ligare

**Ligare** *(Latin: "to bind, connect")* is a keyboard-first, self-hosted, multi-user task workspace server — powered by the **Operational Knowledge Framework (OKF)** and forked from [__UPSTREAM_LIGARE__](https://github.com/__UPSTREAM_LIGARE__).

It runs as an **ASP.NET Core 10** web application with:
- **Multi-database support:** **SQLite** out of the box, **PostgreSQL**, and **SQL Server (MSSQL)** with separate EF Core migration assemblies.
- **Flexible deployment & authentication:** `Personal` (single-owner) or `MultiUser` (shared workspaces + RBAC roles `Owner` / `Editor` / `Viewer`), with Local Identity, **Google OAuth**, and **Microsoft Entra ID (OIDC)**.
- **Built-in OAuth setup guidance:** `appsettings.json` keeps simple `Enabled` (`true` / `false`) flags for Google and Entra ID, while **Settings → General → External sign-in** lets System Admins toggle whether setup instructions appear on `/login.html` (on by default).
- **Browser-safe keyboard navigation & searchable help:** Single-key shortcuts outside inputs (`C`, `S`, `X`, `.`, `E`, `/`, `?`) plus editor-safe `Ctrl/Cmd+S` and `Alt+<key>` shortcuts, paired with a searchable **Keyboard shortcuts** modal (`?`).
- **Remote AI / MCP integration:** Scoped Personal Access Tokens (`Bearer`) and a Streamable HTTP MCP endpoint (`/mcp`) with OKF resources (`okf://todo/index.md` and `GET /api/okf/index.md`).
- **PWA & live updates:** Installable Progressive Web App with SignalR workspace updates and JSON export.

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

```bash
# SQLite profile
docker compose --profile sqlite up -d --build

# PostgreSQL profile
POSTGRES_PASSWORD='YourStrong!Passw0rd' docker compose --profile postgres up -d --build

# SQL Server (MSSQL) profile
MSSQL_SA_PASSWORD='YourStrong!Passw0rd' docker compose --profile mssql up -d --build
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
3. Restart `dotnet run --project Ligare.Web`.

See [docs/DEPLOYMENT.md](docs/DEPLOYMENT.md) for full Google OAuth, Microsoft Entra ID, SQL Server, Docker, and IIS instructions.

---

## Solution Layout

| Project / Folder | Purpose |
| :--- | :--- |
| `Ligare.Web` | ASP.NET Core 10 web server, static SPA (`wwwroot`), auth endpoints, SignalR hub, `/mcp` endpoint |
| `Ligare.Core` | Shared domain entities, EF Core `AppDbContext`, multi-tenant services, and 40 MCP tools |
| `Ligare.Data.Sqlite` | SQLite EF Core provider extensions & migrations |
| `Ligare.Data.Postgres` | PostgreSQL (Npgsql) EF Core provider extensions & migrations |
| `Ligare.Data.SqlServer` | SQL Server (MSSQL) EF Core provider extensions & migrations |
| `Ligare.Tests` | End-to-end ASP.NET Core integration tests (`WebApplicationFactory`) |
| `docs/` | Deployment, data model, workstation setup, AI assistant guides, and in-app help |

---

## Tests

```bash
dotnet test Ligare.slnx
```

---

## Documentation

- [docs/DEPLOYMENT.md](docs/DEPLOYMENT.md) — Docker, SQLite, SQL Server, Google OAuth, Entra ID, IIS, and MCP setup
- [docs/workstation-setup.md](docs/workstation-setup.md) — Local development prerequisites and EF Core migration workflow
- [docs/DATA_MODEL.md](docs/DATA_MODEL.md) — Multi-tenant workspace & task schema
- [docs/help/using-ligare.md](docs/help/using-ligare.md) — User guide & browser-safe keyboard shortcut map
- [docs/help/mcp-server.md](docs/help/mcp-server.md) — Remote MCP server & Personal Access Tokens
- [docs/what-is-okf.md](docs/what-is-okf.md) — About the Operational Knowledge Framework (OKF)

## License

MIT — forked from [__UPSTREAM_LIGARE__](https://github.com/__UPSTREAM_LIGARE__). See [LICENSE](LICENSE) and [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
