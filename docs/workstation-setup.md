# Workstation Setup (Ligare)

## Prerequisites

- **.NET 10 SDK** (`dotnet --version` >= `10.0`)
- **Git**
- Optional: **Docker** (for SQL Server / container testing) and **dotnet-ef** (`dotnet tool install --global dotnet-ef`) for generating database migrations.

## Run Locally

```bash
git clone https://github.com/dalby-md/Ligare.git
cd Ligare
dotnet run --project Ligare.Web
```

By default, Ligare starts on `http://localhost:5000` with SQLite (`Ligare.Web/data/ligare.db`), applies EF Core migrations automatically, and seeds lookup data.

## Run Tests

The [test guide](testing/ui-tests.md) covers Node.js, Microsoft Edge and interactive Playwright runs. For the .NET suite alone, run the following command.

```bash
dotnet test Ligare.slnx
```

## Adding EF Core Migrations (Dual SQLite + SQL Server)

Whenever you change entities in `Ligare.Core`, generate matching migrations for both `Ligare.Data.Sqlite` and `Ligare.Data.SqlServer`:

```bash
./tools/add-migration.sh YourMigrationName
```

## Configuring OAuth Locally (without committing secrets)

Use `dotnet user-secrets` so client secrets never enter Git:

```bash
dotnet user-secrets init --project Ligare.Web
dotnet user-secrets set "Auth:Google:Enabled" "true" --project Ligare.Web
dotnet user-secrets set "Auth:Google:ClientId" "YOUR_CLIENT_ID" --project Ligare.Web
dotnet user-secrets set "Auth:Google:ClientSecret" "YOUR_CLIENT_SECRET" --project Ligare.Web
```

See [DEPLOYMENT.md](DEPLOYMENT.md) for Google OAuth, Microsoft Entra ID, and SQL Server configuration details.
