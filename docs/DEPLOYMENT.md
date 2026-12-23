# Deploying Ligare

**Ligare** is an ASP.NET Core 10 multi-user web server forked from [OKF Todo](https://github.com/dalby-md/OKF-Todo) supporting **SQLite**, **PostgreSQL**, and **SQL Server (MSSQL)**, pluggable **Local / Google / Microsoft Entra ID** authentication, **Personal** and **MultiUser** deployment modes, **PWA** installation, and a remote **Streamable HTTP MCP** server (`/mcp`).

## Quick Start (Docker)

### Option A — SQLite (Personal or Small Team)
```bash
docker compose --profile sqlite up -d --build
```
Open `http://localhost:8080` and create the initial System Admin account.

### Option B — PostgreSQL
```bash
POSTGRES_PASSWORD='YourStrong!Passw0rd' docker compose --profile postgres up -d --build
```

### Option C — SQL Server (MSSQL)
```bash
MSSQL_SA_PASSWORD='YourStrong!Passw0rd' docker compose --profile mssql up -d --build
```

## Running Locally from Source (.NET 10 SDK)

```bash
# SQLite (default)
dotnet run --project Ligare.Web/Ligare.Web.csproj

# PostgreSQL
Database__Provider=Postgres \
Database__ConnectionString="Host=localhost;Port=5432;Database=ligare;Username=ligare;Password=...;" \
dotnet run --project Ligare.Web/Ligare.Web.csproj

# SQL Server (MSSQL)
Database__Provider=SqlServer \
Database__ConnectionString="Server=localhost;Database=Ligare;User Id=sa;Password=...;TrustServerCertificate=True;" \
dotnet run --project Ligare.Web/Ligare.Web.csproj
```

## External Sign-In Providers (Google & Microsoft Entra ID)

Both **Google OAuth** and **Microsoft Entra ID** are configured with boolean `"Enabled": true | false` flags in `appsettings.json` (or `user-secrets` / environment variables).

- **Setup info on `/login.html` (User Settings):** Controlled by a database-backed System Admin toggle in **Settings → General → External sign-in** (`Show info` by default). When enabled and a provider is not yet configured, `/login.html` shows a collapsible setup guide with your host's redirect URI and configuration commands; switch it to **Hide** to hide unconfigured providers from `/login.html`.

For local user secrets, start the app in the Development environment with `ASPNETCORE_ENVIRONMENT=Development dotnet run --project Ligare.Web` in Bash.

### Enabling Google OAuth

1. Open Google Cloud Console → **APIs & Services → Credentials → Create Credentials → OAuth client ID → Web application**.
2. Add the **Authorized redirect URI**:
   - Local development: `http://localhost:5000/signin-google`
   - Production: `https://<your-domain>/signin-google`
3. Configure credentials using `dotnet user-secrets` (local dev) or environment variables (Docker/production):
   ```bash
   dotnet user-secrets init --project Ligare.Web
   dotnet user-secrets set "Auth:Google:Enabled" "true" --project Ligare.Web
   dotnet user-secrets set "Auth:Google:ClientId" "YOUR_GOOGLE_CLIENT_ID" --project Ligare.Web
   dotnet user-secrets set "Auth:Google:ClientSecret" "YOUR_GOOGLE_CLIENT_SECRET" --project Ligare.Web
   ```
   Environment variable equivalents:
   - `Auth__Google__Enabled=true`
   - `Auth__Google__ClientId=...`
   - `Auth__Google__ClientSecret=...`
4. Restart Ligare. The **Continue with Google** button will appear on `/login.html`.

### Enabling Microsoft Entra ID (OIDC)

1. Register a Web application in Microsoft Entra ID (**App registrations → New registration**).
2. Add the **Redirect URI**:
   - Local development: `http://localhost:5000/signin-oidc`
   - Production: `https://<your-domain>/signin-oidc`
3. Configure credentials:
   ```bash
   dotnet user-secrets init --project Ligare.Web
   dotnet user-secrets set "Auth:EntraId:Enabled" "true" --project Ligare.Web
   dotnet user-secrets set "Auth:EntraId:TenantId" "YOUR_TENANT_ID" --project Ligare.Web
   dotnet user-secrets set "Auth:EntraId:ClientId" "YOUR_CLIENT_ID" --project Ligare.Web
   dotnet user-secrets set "Auth:EntraId:ClientSecret" "YOUR_CLIENT_SECRET" --project Ligare.Web
   ```
4. Set `Auth__EntraId__AutoProvisionTenantUsers=true` to allow tenant users to sign in without a separate invite, or `false` to require an invite token when `Auth__RegistrationMode=InviteOnly`.

## Configuration Reference

| Key | Values | Description |
| :--- | :--- | :--- |
| `Deployment__Mode` | `Personal` \| `MultiUser` | `Personal` enforces single-owner mode and hides workspace/team UI. |
| `Database__Provider` | `Sqlite` \| `Postgres` \| `SqlServer` | Selects the EF Core database provider and migration assembly. |
| `Database__ConnectionString` | Connection string | SQLite file path, PostgreSQL connection string, or MSSQL connection string. |
| `Database__AutoMigrateOnStartup` | `true` \| `false` | Set `false` for DBA-managed MSSQL deployments using `dotnet ef migrations bundle`. |
| `Attachments__Storage` | `Database` \| `FileSystem` | Stores attachments in DB blobs (default) or on disk under `Attachments__FileSystemRoot`. |
| `Auth__RegistrationMode` | `SingleUser` \| `InviteOnly` \| `Open` | Controls who can register after the initial admin account is created. |
| `Auth__EnableLocalLogin` | `true` \| `false` | Enables email/password sign-in. |
| `Auth__Google__Enabled` | `true` \| `false` | Enables Google OAuth (`ClientId`, `ClientSecret`). Callback: `/signin-google`. |
| `Auth__EntraId__Enabled` | `true` \| `false` | Enables Microsoft Entra ID OIDC (`TenantId`, `ClientId`, `ClientSecret`). Callback: `/signin-oidc`. |
| `Auth__EntraId__AutoProvisionTenantUsers` | `true` \| `false` | When `true`, valid Entra ID tenant users are provisioned without an invite. |

## Connecting Remote AI Assistants (MCP)

1. Sign in to Ligare and click **MCP Tokens** in the top bar.
2. Create a Personal Access Token (`read,write` or `read`).
3. Configure your MCP client to connect to the Streamable HTTP endpoint:
   - **URL:** `https://<your-host>/mcp`
   - **Header:** `Authorization: Bearer <your-okf_pat-token>`
4. OKF schema & lifecycle docs are exposed as MCP Resources (`okf://todo/index.md`) and at `GET /api/okf/index.md`.

## Windows Server / IIS + Existing MSSQL

1. Install the **.NET 10 ASP.NET Core Hosting Bundle**.
2. Publish: `dotnet publish Ligare.Web/Ligare.Web.csproj -c Release -o C:\inetpub\ligare`.
3. Point an IIS site (No Managed Code app pool) to `C:\inetpub\ligare` with HTTPS binding.
4. Configure `Database__Provider=SqlServer` and `Database__ConnectionString` in `appsettings.Production.json` or IIS environment variables.
