## Summary

Describe the change and why it matters.

## Checklist

- [ ] For browser, OKF or MCP changes, update the relevant guide in `docs/help/` and check the published help in `Ligare.Web`.
- [ ] For schema changes, run `.\tools\add-migration.ps1 -Name <Name>` and review the migrations and snapshots for SQLite, SQL Server and PostgreSQL. Regenerate and validate `docs/okf/todo-database`.
- [ ] For new or changed features, cover MCP access in tests and help, or explain why the feature belongs only in the browser.
- [ ] Keep hosting requirements minimal. Check that the browser and MCP work over ordinary HTTPS without streaming.
- [ ] After skill edits, run `.\tools\sync-claude-skills.ps1` and verify the copies with `-Check`.
- [ ] Run `dotnet test Ligare.slnx -c Release` and, for UI changes, `npm --prefix tests/playwright test`.
