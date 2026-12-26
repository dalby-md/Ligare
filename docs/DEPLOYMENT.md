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

- **System admin controls:** Once provider credentials are configured at startup, System Admins can toggle **Local**, **Google**, and **Microsoft Entra ID** sign-in On/Off at runtime in **Settings → System admin**, set an optional plain-text login message banner, and choose whether collapsible setup guides appear on `/login.html` (`Show info` by default).
- **Local user secrets:** `Ligare.Web` defaults to `Production`. Start in `Development` so `dotnet user-secrets` load (`$env:ASPNETCORE_ENVIRONMENT = "Development"; dotnet run --project Ligare.Web` in PowerShell, or `ASPNETCORE_ENVIRONMENT=Development dotnet run --project Ligare.Web` in Bash).

### Setup guides

- **[Google OAuth setup guide](google-auth.md)** — Google Auth Platform consent screen, root Authorized domain (for subdomains), Publishing status, `/signin-google` redirect URI, `user-secrets` and env vars, reverse proxy headers, and troubleshooting.
- **[Microsoft Entra ID setup guide](entra-auth.md)** — App registration, single-tenant vs. multi-tenant, Secret **Value** vs. **Secret ID**, `/signin-oidc` redirect URI, `AutoProvisionTenantUsers`, `user-secrets` and env vars, reverse proxy headers, and troubleshooting.

## Registration and invitations

Invitation codes encrypt the invitation ID, email address and optional suggested display name. Preserve the [ASP.NET Core Data Protection keys](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/configuration/default-settings?view=aspnetcore-10.0) and application identity across deployments. If the keys are lost, reissue outstanding links. Treat links as private. With email disabled, anyone holding a valid invitation for a new local account can set its password. Invited local users can edit their name in Profile after signup. Google and Entra sign-in update the saved name until the user saves a custom name in Profile.

**Demo mode is open to every Google account.** When `Demo__UserRetentionDays` is positive, the local policy is locked to **Invited users only** and the external policy to **Anyone**. Bootstrap the first administrator through Google. Local registration requires a matching, unused and unexpired invitation. Returning local users sign in with their passwords. Microsoft Entra ID remains disabled. New-user invitations default to **System admins only** in the demo unless an administrator has saved another choice. Demo mode overrides SingleUser and Personal registration restrictions. Turning it off restores the saved settings.

The first account becomes System Admin. In multi-user deployments, **Settings → System admin** controls local registration, Google and Microsoft Entra ID registration, and who can invite new users. Both registration settings inherit the previous shared policy or `Auth__RegistrationMode` until set individually. Outside demo mode, all users can issue account invitations by default. Outside demo mode, Personal and SingleUser deployments remain closed after setup.

**Who can browse registered users?** defaults to **System admins only** in all installations. **All workspace owners** exposes registered names and email addresses to owners and allows them to add existing users directly to their own workspaces. Keep the default for public demos. Direct additions count toward the same demo limit as invitations.

Choose **Invited users only** on both rows to require an invitation for all new accounts. Existing accounts keep their sign-in access. **System admins only** restricts new-user invitations and prevents outstanding links issued by non-admins from authorizing registration. Workspace owners may still invite existing accounts. See [Invite people](help/account-access.md#invite-people).

## Email

Account email is optional. With `Email__Enabled=false` (default), users can register immediately under the local registration policy and share invitation links manually. Password recovery is unavailable. Use this mode only where unverified addresses are acceptable.

To enable verification, invitations and password recovery, follow [Account email](mails.md). Set the public HTTPS origin explicitly, restart Ligare and use **Settings → System admin → Send test email**. Email delivery requires local sign-in to be enabled. Existing accounts keep their access. Incomplete configuration or a failed delivery never switches verification off.

## Configuration Reference

| Key | Values | Description |
| :--- | :--- | :--- |
| `Deployment__Mode` | `Personal` \| `MultiUser` | `Personal` enforces single-owner mode and hides workspace/team UI. |
| `Database__Provider` | `Sqlite` \| `Postgres` \| `SqlServer` | Selects the EF Core database provider and migration assembly. |
| `Database__ConnectionString` | Connection string | SQLite file path, PostgreSQL connection string, or SQL Server connection string. |
| `Database__AutoMigrateOnStartup` | `true` \| `false` | Defaults to `true`. If you set `false`, apply the provider’s migrations before starting Ligare. In both modes Ligare seeds empty lookup tables and creates a default list for each workspace without lists. |
| `Attachments__Storage` | `Database` \| `FileSystem` | Stores attachments in DB blobs (default) or on disk under `Attachments__FileSystemRoot`. |
| `Demo__UserRetentionDays` | Non-negative integer, default `0` | Any value `> 0` activates Demo Mode: allows Google sign-in and invited local accounts, disables Entra ID, shows a blocking `UNDERSTOOD` warning modal and upper red warning bar, and automatically deletes non-admin users and the workspaces they own after `N` days. |
| `Demo__MaxInvitedUsersPerUser` | Non-negative integer, default `5` | Demo only. Each sender, including an admin, can invite this many distinct email addresses across account and workspace links. Accepted and unexpired invitations count. Expired, unused links release capacity. Set to `0` to disable new invitations. |
| `Auth__RegistrationMode` | `SingleUser` \| `InviteOnly` \| `Open` | Initial registration policy. SingleUser always prevents additional accounts. |
| `Auth__RequestsPerMinute` | Positive integer, default `30` | Shared per-server limit for local registration and sign-in requests. Excess requests return HTTP 429. |
| `Auth__EnableLocalLogin` | `true` \| `false` | Default value for email/password sign-in (can be overridden at runtime in **Settings → System admin**). |
| `Auth__Google__Enabled` | `true` \| `false` | Default value for Google OAuth (`ClientId`, `ClientSecret`). Callback: `/signin-google`. See [google-auth.md](google-auth.md). |
| `Auth__EntraId__Enabled` | `true` \| `false` | Default value for Microsoft Entra ID OIDC (`TenantId`, `ClientId`, `ClientSecret`). Callback: `/signin-oidc`. See [entra-auth.md](entra-auth.md). |
| `Auth__EntraId__AutoProvisionTenantUsers` | `true` \| `false` | Retired. Entra ID shares the external registration policy with Google. |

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
