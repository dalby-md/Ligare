# Ligare implementation plan

## Keep hosting requirements minimal

Use the [minimum installation](DEPLOYMENT.md#minimum-host) as the baseline for each release. The browser and MCP must work on one HTTPS site with local sign-in and SQLite. [ADR 0004](adr-0004-minimal-hosting.md) records the hosting decision.

## Implement a change

1. Check the [product requirements](PRD.md) and identify the affected workspace roles. Put task rules in `Ligare.Core` so browser commands and MCP tools apply the same rules.
2. Keep the web interface in `Ligare.Web`. Use ordinary HTTP requests for browser changes and return a single JSON response to an MCP tool call. Update the in-app [user guide](help/using-ligare.md) when a workflow changes.
3. For schema changes, update the [data model](DATA_MODEL.md), run `.\tools\add-migration.ps1 -Name <Name>` and review the SQLite, SQL Server and PostgreSQL migrations together. Check the [OKF bundle](okf/todo-database/index.md) against a freshly migrated SQLite database.

## Verify the change

- Run the [.NET and browser tests](testing/ui-tests.md). Check successful and rejected writes, workspace isolation and JSON replies from `/mcp`.
- Use two browser sessions to check that a change appears in the task list without replacing an unsaved edit. Check that the published help describes the new behavior.
- For hosting or publishing changes, test the build on the target architecture. For a self-contained deployment, publish with the host's runtime identifier. Verify `/health/ready`, sign-in and an authenticated MCP tool call on the target host before claiming compatibility.
- For database changes, check both a new database and an upgrade from the previous release. Record which providers were tested with a running database and which checks used only the EF model or generated SQL.
