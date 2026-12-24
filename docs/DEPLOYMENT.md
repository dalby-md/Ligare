# Deploying Ligare

**Ligare** is an ASP.NET Core 10 multi-user web server forked from [OKF Todo](https://github.com/dalby-md/OKF-Todo) supporting **SQLite**, **PostgreSQL**, and **SQL Server (MSSQL)**, pluggable **Local / Google / Microsoft Entra ID** authentication, **Personal** and **MultiUser** deployment modes, **PWA** installation, and a remote **Streamable HTTP MCP** server (`/mcp`).

## Minimum host

Run one instance of Ligare. The host must be able to start the ASP.NET Core application, serve HTTPS and preserve writable storage across deployments. Use a self-contained build for the host's operating system and CPU if the runtime is unavailable. IIS still needs the ASP.NET Core Module. A static file host cannot run Ligare.

1. Choose a persistent directory outside `wwwroot`. Give the app write access and back up the directory. SQLite defaults to `data/ligare.db` and stores attachments in the database. Keep the data when replacing application files. Set `Database__ConnectionString` to an absolute `Data Source=...` path if the deployment replaces the application directory.
2. Allow ordinary HTTP methods and forward the `Authorization` header. Protect the public address with HTTPS. Response buffering is fine, including on `POST /mcp`. No WebSocket upgrade, SSE, background job, extra public port or sticky session is required for this single instance.
3. Restrict access during setup. The first account becomes System Admin. Create it before opening the site to others. The default allows open registration. Set `Auth__RegistrationMode=InviteOnly` for a private team.
4. Check `/health/ready`, sign in, create a task and confirm a second visible browser session sees the list change. Use a read-only token to check `tools/list` and `task_list_lists` at `/mcp`.

Docker, external sign-in, PostgreSQL and SQL Server are optional.

### Backups and recovery

Schedule backups of the selected SQLite, SQL Server or PostgreSQL database and test a restore before upgrading. Preserve `data/preferences` under the application root even when the database runs elsewhere. If `Attachments__Storage=FileSystem`, include `Attachments__FileSystemRoot` (default `data/attachments`) in the same backup and restore it alongside the database. Keep these directories out of any deployment cleanup.

**Export JSON** downloads selected workspace data. It omits attachment files and embedded images and cannot restore a database.

### Self-contained IIS example

For a 32-bit Windows host, publish on your development machine from the repository root.

```powershell
dotnet publish Ligare.Web/Ligare.Web.csproj -c Release -r win-x86 --self-contained true
```

Deploy the contents of `Ligare.Web/bin/Release/net10.0/win-x86/publish/` to the site's own directory. Ligare publishes with `OutOfProcess` hosting. If IIS shares one application pool between several ASP.NET Core sites, check that every site uses out-of-process hosting. Use the runtime identifier your provider specifies. See [Simply.com's deployment guide](https://www.simply.com/en/support/faq/asp/361-deploy-net-with-self-contained-deployment-scd/) and [shared pool guidance](https://www.simply.com/en/support/faq/asp/827-multiple-asp-net-core-5-apps-on-the-same-web-hosting/).

## Quick Start (Docker)

Choose one profile. SQLite needs no database credentials. For PostgreSQL, set `POSTGRES_PASSWORD`. For SQL Server, set `MSSQL_SA_PASSWORD`. Supply the value in your shell environment or in an untracked `.env` file beside `docker-compose.yml`.

Use a unique password for a new database. For an existing volume, supply the database's current password before restarting Compose. Changing an environment variable alone does not reset a stored password. If you previously used the example credentials, change the password in the database and update the environment to match.

### Option A — SQLite (Personal or Small Team)
```bash
docker compose --profile sqlite up -d --build
```
Open `http://localhost:8080` and create the initial System Admin account.

### Option B — PostgreSQL
Use a locale with Unicode case conversion so case-insensitive search handles Danish letters. CI uses PostgreSQL 17 with the built-in `C.UTF-8` locale. The plain `C` locale only folds ASCII letters.

```bash
docker compose --profile postgres up -d --build
```

### Option C — SQL Server (MSSQL)
```bash
docker compose --profile mssql up -d --build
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
| `Database__ConnectionString` | Connection string | SQLite file path, PostgreSQL connection string, or SQL Server connection string. |
| `Database__AutoMigrateOnStartup` | `true` \| `false` | Defaults to `true`. If you set `false`, apply the provider’s migrations before starting Ligare. In both modes Ligare seeds empty lookup tables and creates a default list for each workspace without lists. |
| `Attachments__Storage` | `Database` \| `FileSystem` | Stores attachments in DB blobs (default) or on disk under `Attachments__FileSystemRoot`. |
| `Auth__RegistrationMode` | `SingleUser` \| `InviteOnly` \| `Open` | Controls who can register after the initial admin account is created. |
| `Auth__RequestsPerMinute` | Positive integer, default `30` | Shared per-server limit for local registration and sign-in requests. Excess requests return HTTP 429. |
| `Auth__EnableLocalLogin` | `true` \| `false` | Enables email/password sign-in. |
| `Auth__Google__Enabled` | `true` \| `false` | Enables Google OAuth (`ClientId`, `ClientSecret`). Callback: `/signin-google`. |
| `Auth__EntraId__Enabled` | `true` \| `false` | Enables Microsoft Entra ID OIDC (`TenantId`, `ClientId`, `ClientSecret`). Callback: `/signin-oidc`. |
| `Auth__EntraId__AutoProvisionTenantUsers` | `true` \| `false` | When `true`, valid Entra ID tenant users are provisioned without an invite. |

## Connecting Remote AI Assistants (MCP)

1. Sign in to Ligare and click **MCP Tokens** in the top bar.
2. Create a Personal Access Token (`read,write` or `read`).
3. Configure your MCP client to connect to the Streamable HTTP endpoint:
   - **URL:** `https://<your-host>/mcp`
   - **Header:** `Authorization: Bearer <your-token>`
4. OKF schema & lifecycle docs are exposed as MCP Resources (`okf://todo/index.md`) and at `GET /api/okf/index.md`.

## Windows Server / IIS + Existing SQL Server

1. Install the **.NET 10 ASP.NET Core Hosting Bundle**.
2. Publish: `dotnet publish Ligare.Web/Ligare.Web.csproj -c Release -o C:\inetpub\ligare`.
3. Point an IIS site (No Managed Code app pool) to `C:\inetpub\ligare` with HTTPS binding.
4. Configure `Database__Provider=SqlServer` and `Database__ConnectionString` in `appsettings.Production.json` or IIS environment variables.
