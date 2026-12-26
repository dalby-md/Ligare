# Testing Ligare

Use the .NET suite for domain rules, database constraints and HTTP contracts. Use Playwright for behaviour that depends on a browser. The same browser tests run headlessly in CI and interactively during development.

## Reproduce the Windows CI run

Install the .NET 10 SDK, Node.js 24 and Microsoft Edge. Run from the repository root in PowerShell.

```powershell
dotnet build Ligare.slnx -c Release -warnaserror
dotnet test Ligare.slnx -c Release --no-build
npm ci --prefix tests/playwright
npm --prefix tests/playwright test
```

After installing the browser test dependencies, run [the PowerShell script](../../tools/run-tests.ps1) with `.\tools\run-tests.ps1 -Headless` to run both suites. Omit `-Headless` to open Playwright UI after both suites pass. The script stops at the first failed command.

Playwright publishes the Release build under `Ligare.Web/obj/playwright/<port>`, then starts the published app on loopback with a fresh SQLite file. Rebuild after changing C# or web assets. Workspace scenarios register a new local user. The account layout tests override the browser's auth configuration response to exercise mobile setup, dark mode, invitations and external-only sign-in. Preferences and SQLite files stay in the ignored build directory. The test server refuses to reuse a running app. Set `$env:LIGARE_TEST_PORT = '5110'` if port 5109 is busy.

The disposable Playwright host sets `Auth__RequestsPerMinute=120` because the suite can make more than 30 registration and sign-in requests in one minute. HTTP tests verify the default limit of 30 and a configured limit of 60.

## Reproduce the Ubuntu PostgreSQL tests

The Ubuntu job starts a disposable PostgreSQL 17 service. To run the same .NET tests locally, use a dedicated test instance and a role with permission to create databases. Each fixture creates and migrates a unique `ligare_test_<guid>` database and drops it on disposal. The fixture replaces any database name in the connection string.

The following PowerShell example uses the same image and Unicode locale as CI. It requires Docker and a free loopback port 55432.

```powershell
$previous = $env:LIGARE_TEST_POSTGRES
$container = docker run --detach --rm --publish 127.0.0.1:55432:5432 --env POSTGRES_PASSWORD=ligare-ci --env 'POSTGRES_INITDB_ARGS=--encoding=UTF8 --locale-provider=builtin --builtin-locale=C.UTF-8' postgres:17-alpine
if ($LASTEXITCODE -ne 0) { throw 'Could not start PostgreSQL' }
try {
    for ($i = 0; $i -lt 60; $i++) {
        docker exec $container pg_isready -q -h 127.0.0.1 -U postgres
        if ($LASTEXITCODE -eq 0) { break }
        Start-Sleep -Seconds 1
    }
    if ($LASTEXITCODE -ne 0) { throw 'PostgreSQL did not become ready' }
    $env:LIGARE_TEST_POSTGRES = 'Host=127.0.0.1;Port=55432;Username=postgres;Password=ligare-ci'
    dotnet test Ligare.slnx -c Release
    if ($LASTEXITCODE -ne 0) { throw 'PostgreSQL tests failed' }
} finally {
    $env:LIGARE_TEST_POSTGRES = $previous
    docker stop $container
}
```

## Run the SQL Server tests

CI uses SQL Server 2022 Developer in a disposable Ubuntu service container. For a local Windows run, use a dedicated SQL Server test instance or LocalDB. The login must be able to create and drop databases. Each fixture replaces the database name with a unique `ligare_test_<guid>`, applies the SQL Server migrations and drops the database on disposal.

With LocalDB installed and `LIGARE_TEST_POSTGRES` unset, run this from the repository root.

```powershell
dotnet test Ligare.slnx -c Release --environment 'LIGARE_TEST_SQLSERVER=Server=(localdb)\MSSQLLocalDB;Integrated Security=True;TrustServerCertificate=True'
```

## Reading the test output

xUnit attaches server warnings and errors to the test that triggered them. Failed tests include this output. To see it for passing tests too, run

```powershell
dotnet test Ligare.slnx -c Release --logger "console;verbosity=detailed"
```

The MCP tests deliberately try a read-only write, a missing task, an invalid lookup and invalid patches. The server logs those rejections as errors. The tests verify each response and check that later requests still work. The web integration tests also treat EF Core warnings about unspecified collection loading and unordered, unfiltered `First` queries as failures.

## Coverage by feature

| Area | .NET tests | Edge scenarios |
| --- | --- | --- |
| Registration, sign-in and workspace access | Loopback SMTP delivery, verification and reset links, SMTP failure and fallback, mixed local and external policies, locked demo registration, invited local accounts, encrypted single-use codes, tampering, replay and account expiry, directory permissions, direct membership and shared demo limits, invitation permissions, Personal mode, expired and mismatched links, Google and Entra callbacks using test cookies, CSRF, tenant isolation, roles, last-owner protection, Demo Mode and System Admin settings | Verification, resend, recovery, failed mail delivery and admin test UI with simulated responses, sign in and out, invalid password, login banner, Google and local demo login, editable invitation names, provider profile names and regular installation help, returning password sign-in and `UNDERSTOOD` modal with warning bar, System Admin settings restriction and saving, change registration controls, search registered users, select a role, create account-only links, switch workspaces and accept a viewer invitation in a second browser context |
| Task lists and triage | List ordering, moving, undo, deletion, filters, Unicode search and deadlines across time zones | Create and assign lists, undo list moves, exact ID and literal search, deadline boundaries, view changes during delayed loads, priority filtering, keyboard shortcuts and modal column overflow |
| Task lifecycle | Waiting targets, completion, cancellation, reopening, star, trash, restore and permanent deletion | Reject duplicate creation, retry failed saves, protect drafts, confirm waiting, complete, reopen, restore, bulk operations and undo |
| Workspace controls | Workspace access, per-user preferences and independent saves | Drafts during workspace changes, failed switches, invitation roles, menu keyboard navigation, narrow layouts and Google sign-in redirects with a simulated endpoint |
| Reports | Field selection, row order, escaping, stale IDs, workspace isolation, migration of saved columns, layout validation and personal layout persistence | Shared selection across JSON, Markdown and HTML, cross-list reports, preview, named layout management, one-off edits, field ordering, retry after errors and HTML clipboard payloads |
| Task detail | Lookup validation, tags, comments, relationships, attachments, images, HTML sanitization and versioned JSON export/import | Checklists, comments, attachment downloads, unsaved edits, Markdown and filtered/scrollable JSON exports, JSON import into current/new workspace, first-run import validation, modal non-freeze regression and backup guidance |
| Editors and help | Markdown preservation, image URLs and published help content | HTML, Markdown and WYSIWYG round trips, tables, Danish text, uploaded images and the help dialog |
| Minimal hosting | JSON-only MCP replies, empty notification acknowledgements and isolated workspace revisions | A remote write refreshes the task list while the editor keeps an unsaved title |
| MCP and OKF | Authenticated HTTP calls to every advertised tool, invalid requests, read-only token, OKF index and revocation via the bridge | Create a scoped token and check the displayed endpoint |
| Storage and startup | SQLite, PostgreSQL and SQL Server migrations and constraints, default-list recovery, sample data | Published web server with SQLite |

By default, service tests use in-memory SQLite and HTTP and MCP tests use isolated SQLite files. Set either `LIGARE_TEST_POSTGRES` or `LIGARE_TEST_SQLSERVER` to run these tests against that provider. Setting both fails the run. The browser specs live in `tests/playwright`. See [interactive checks](interactive-repository-check.md) for running one scenario at a time.

## CI and release checks

CI validates the Compose configuration for SQLite, SQL Server and PostgreSQL. Separate Ubuntu jobs run the .NET suite against PostgreSQL and SQL Server. Windows runs the same suite and Edge on SQLite. The OKF job compares the bundle with a migrated SQLite database and proves that a broken link and a changed column fail validation.

After those jobs pass, CI publishes the web app, checks that runtime data was excluded, starts it with a disposable database and requests readiness, login, JavaScript and help. Successful main builds upload a framework-dependent `Ligare.Web` artifact. Deployment requires a separate target.

## Limits

The browser suite uses SQLite and local sign-in. Verify external sign-in, host-specific IIS settings, filesystem attachment storage and live PostgreSQL or SQL Server deployments separately.
