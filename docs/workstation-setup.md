# Workstation Setup (Ligare)

## Prerequisites

- **.NET 10 SDK** (`dotnet --version` >= `10.0`)
- **Git**
- **PowerShell** to generate EF Core migrations. The script restores the repository's [pinned `dotnet-ef` tool](../.config/dotnet-tools.json).
- **Docker** is optional for testing with containers, including SQL Server and PostgreSQL.

## Run Locally

```bash
git clone https://github.com/dalby-md/Ligare.git
cd Ligare
dotnet run --project Ligare.Web
```

By default, Ligare starts on `http://localhost:5000` with SQLite (`Ligare.Web/data/ligare.db`), applies EF Core migrations automatically, and seeds lookup data.

After a UI update, reload the page normally. Ligare sends `Cache-Control: no-cache` for static files, including the account pages and Help. Browsers check with the server before reusing a file and can keep the cached copy when the server returns `304 Not Modified`. Preserve these headers if you run Ligare behind a reverse proxy.

## Run Tests

The [test guide](testing/ui-tests.md) covers Node.js, Microsoft Edge and interactive Playwright runs. For the .NET suite alone, run the following command.

```bash
dotnet test Ligare.slnx
```

## Adding EF Core migrations

When the EF Core model changes the database schema, run [the migration script](../tools/add-migration.ps1) from the repository root in PowerShell. Choose a name that describes the change.

```powershell
.\tools\add-migration.ps1 -Name AddTaskPriority
```

The script restores the local tools and provider projects, then generates a migration and updates the model snapshot in each directory.

| Database | Migration directory |
| --- | --- |
| SQLite | `Ligare.Data.Sqlite/Migrations` |
| SQL Server | `Ligare.Data.SqlServer/Migrations` |
| PostgreSQL | `Ligare.Data.Postgres/Migrations` |

Review all three migrations and snapshots together. The script does not apply migrations to a database. If a command fails, the script stops and leaves any files already generated for review. Resolve partial changes before retrying.

## Configuring OAuth Locally (without committing secrets)

Use `dotnet user-secrets` so client secrets never enter Git (`Ligare.Web.csproj` already defines a `UserSecretsId`):

```powershell
dotnet user-secrets set "Auth:Google:Enabled" "true" --project Ligare.Web
dotnet user-secrets set "Auth:Google:ClientId" "YOUR_CLIENT_ID" --project Ligare.Web
dotnet user-secrets set "Auth:Google:ClientSecret" "YOUR_CLIENT_SECRET" --project Ligare.Web
```

Start Ligare in `Development` so ASP.NET Core loads user secrets:

```powershell
# PowerShell
$env:ASPNETCORE_ENVIRONMENT = "Development"
dotnet run --project Ligare.Web
```

```bash
# Bash
ASPNETCORE_ENVIRONMENT=Development dotnet run --project Ligare.Web
```

See [google-auth.md](google-auth.md), [entra-auth.md](entra-auth.md), and [DEPLOYMENT.md](DEPLOYMENT.md) for full provider, database, and hosting instructions.
