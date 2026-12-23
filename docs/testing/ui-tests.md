# Browser and desktop UI tests

The UI tests live under `Ligare.Tests/Ui` (`Category=Ui`) and run as part of `Ligare.Tests`. Headless browser tests exercise the compiled `wwwroot` assets from `Ligare/bin/<Configuration>/net10.0/wwwroot` in Microsoft Edge (`msedge` channel on Windows) through Playwright, wired to the real `BridgeMessageHandler`, services, EF Core model, and a disposable SQLite database.

Two `Category=DesktopSmoke` tests in `Ligare.Tests` also launch the compiled desktop executable (`Ligare.exe`):

- `DesktopStartupSmokeTests` (`Category=DesktopSmoke`) verifies native startup, static asset serving, and process liveness.
- `PhotinoDesktopSmokeUiTests` (`Category=Ui` and `Category=DesktopSmoke`) isolates `WEBVIEW2_USER_DATA_FOLDER`, attaches Playwright to the live Photino WebView2 window over CDP, and exercises native `window.external.sendMessage`, per-database single-instance mutex scoping, `app://image/<id>` custom scheme streaming under CSP, attachments, TinyMCE input, **Unsaved changes** prompts, function-key shortcuts (`F1`, `F9`, `Escape`), live Help path substitution, and window-close preference persistence.

Every test run uses disposable temporary databases, preferences (`--preferences-path`), and hashed single-instance mutexes, so your personal Ligare window can remain open during any command below.

## Common test commands

Run the complete built-code suite (services, SQLite, all 40 stdio MCP tools, headless Playwright UI, and Photino `DesktopSmoke`):

```powershell
dotnet test .\Ligare.Tests\Ligare.Tests.csproj -c Release
```

Run only fast non-UI service, SQLite, packaging, OKF-drift, and 40-tool MCP tests:

```powershell
dotnet test .\Ligare.Tests\Ligare.Tests.csproj -c Release --filter "Category!=Ui&Category!=DesktopSmoke"
```

Run only headless Playwright browser UI tests (without opening a Photino window):

```powershell
dotnet test .\Ligare.Tests\Ligare.Tests.csproj -c Release --filter "Category=Ui&Category!=DesktopSmoke"
```

Run only the two real Photino desktop smoke tests:

```powershell
dotnet test .\Ligare.Tests\Ligare.Tests.csproj -c Release --filter "Category=DesktopSmoke"
```

To point `PhotinoDesktopSmokeUiTests` at a staged or installed directory instead of `bin/Release/net10.0`, set `LIGARE_INSTALL_DIR` to the directory (or set `LIGARE_TEST_APPLICATION_PATH` to the full `Ligare.exe` file path, which both `DesktopSmoke` tests accept):

```powershell
$env:LIGARE_INSTALL_DIR = "$PWD\artifacts\installer\staging\core"
dotnet test .\Ligare.Tests\Ligare.Tests.csproj -c Release --filter "FullyQualifiedName~PhotinoDesktopApp_"
Remove-Item Env:LIGARE_INSTALL_DIR
```

## Waiting for the app in Playwright tests

Most UI actions complete asynchronously across bridge calls (loading editors, relationships, checklists, attachments, and Timeline). The frontend sets `data-app-idle="true"` on `<body>` only when no bridge request, task load, list reload, save, or lifecycle transition is in flight.

- Call `WaitForAppStartedAsync(page)` after opening the page.
- Call `WaitForAppIdleAsync(page)` after any action that triggers bridge or lifecycle work before asserting DOM or SQLite state.
- Wait on a specific DOM element directly only for purely client-side transitions with no bridge work in flight (such as focus movement or opening a local menu).
