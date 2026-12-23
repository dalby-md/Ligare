# Deploying OKF Todo Web

OKF Todo Web is an ASP.NET Core 10 multi-user web server fork of [dalby-md/OKF-Todo](https://github.com/dalby-md/OKF-Todo) supporting **SQL Server (MSSQL)** and **SQLite**, pluggable **Local / Google / Microsoft Entra ID** authentication, **Personal** and **MultiUser** deployment modes, **PWA** installation, and a remote **Streamable HTTP MCP** server (`/mcp`).

## Quick Start (Docker)

### Option A — SQLite (Personal or Small Team)
```bash
docker compose --profile sqlite up -d --build
```
Open `http://localhost:8080` and create the initial System Admin account.

### Option B — SQL Server (MSSQL)
```bash
MSSQL_SA_PASSWORD='YourStrong!Passw0rd' docker compose --profile mssql up -d --build
```

## Running Locally from Source (.NET 10 SDK)

```bash
# SQLite (default)
dotnet run --project OkfTodo.Web/OkfTodo.Web.csproj

# SQL Server (MSSQL)
Database__Provider=SqlServer \
Database__ConnectionString="Server=localhost;Database=OkfTodo;User Id=sa;Password=...;TrustServerCertificate=True;" \
dotnet run --project OkfTodo.Web/OkfTodo.Web.csproj
```

## Configuration Reference

| Key | Values | Description |
| :--- | :--- | :--- |
| `Deployment__Mode` | `Personal` \| `MultiUser` | `Personal` enforces single-owner mode and hides workspace/team UI. |
| `Database__Provider` | `Sqlite` \| `SqlServer` | Selects the EF Core database provider and migration assembly. |
| `Database__ConnectionString` | Connection string | SQLite file path or MSSQL connection string. |
| `Database__AutoMigrateOnStartup` | `true` \| `false` | Set `false` for DBA-managed MSSQL deployments using `dotnet ef migrations bundle`. |
| `Attachments__Storage` | `Database` \| `FileSystem` | Stores attachments in DB blobs (default) or on disk under `Attachments__FileSystemRoot`. |
| `Auth__RegistrationMode` | `SingleUser` \| `InviteOnly` \| `Open` | Controls who can register after the initial admin account is created. |
| `Auth__EnableLocalLogin` | `true` \| `false` | Enables email/password sign-in. |
| `Auth__Google__Enabled` | `true` \| `false` | Enables Google OAuth (`ClientId`, `ClientSecret`). Callback: `/signin-google`. |
| `Auth__EntraId__Enabled` | `true` \| `false` | Enables Microsoft Entra ID OIDC (`TenantId`, `ClientId`, `ClientSecret`). Callback: `/signin-oidc`. |
| `Auth__EntraId__AutoProvisionTenantUsers` | `true` \| `false` | When `true`, valid Entra ID tenant users are provisioned without an invite. |

## Connecting Remote AI Assistants (MCP)

1. Sign in to OKF Todo Web and click **MCP Tokens** in the top bar.
2. Create a Personal Access Token (`read,write` or `read`).
3. Configure your MCP client to connect to the Streamable HTTP endpoint:
   - **URL:** `https://<your-host>/mcp`
   - **Header:** `Authorization: Bearer <your-okf_pat-token>`
4. OKF schema & lifecycle docs are exposed as MCP Resources (`okf://todo/index.md`) and at `GET /api/okf/index.md`.

## Windows Server / IIS + Existing MSSQL

1. Install the **.NET 10 ASP.NET Core Hosting Bundle**.
2. Publish: `dotnet publish OkfTodo.Web/OkfTodo.Web.csproj -c Release -o C:\inetpub\okf-todo-web`.
3. Point an IIS site (No Managed Code app pool) to `C:\inetpub\okf-todo-web` with HTTPS binding.
4. Configure `Database__Provider=SqlServer` and `Database__ConnectionString` in `appsettings.Production.json` or IIS environment variables.
