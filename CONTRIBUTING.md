# Contributing to Ligare

Thank you for contributing to **Ligare**!

Keep [minimal hosting](docs/adr-0004-minimal-hosting.md) a design requirement. Test changes with SQLite and ordinary HTTP before relying on optional infrastructure.

## Development Workflow

1. Clone the repository and ensure the **.NET 10 SDK** is installed.
2. Run the [.NET and Edge tests](docs/testing/ui-tests.md) before and after your changes.
   ```bash
   dotnet test Ligare.slnx -c Release
   npm ci --prefix tests/playwright
   npm --prefix tests/playwright test
   ```
3. Keep changes clean and focused:
   - Domain logic, entities, and MCP tools belong in `Ligare.Core`.
   - Web endpoints, auth, workspace polling, and static `wwwroot` UI belong in `Ligare.Web`.
   - Any EF Core schema change must include migrations for **both** `Ligare.Data.Sqlite` and `Ligare.Data.SqlServer` (`./tools/add-migration.sh <Name>`).
4. Never commit secrets (`ClientSecret`, SQL passwords, PATs) or runtime SQLite `.db` files. Use `dotnet user-secrets` locally.

See [docs/workstation-setup.md](docs/workstation-setup.md) and [docs/DEPLOYMENT.md](docs/DEPLOYMENT.md) for setup details.
