# Interactive Playwright checks

Run the [Release build and dependency setup](ui-tests.md) first. From the repository root, open Playwright UI mode.

```powershell
npm --prefix tests/playwright run test:ui
```

Choose a test in `editor.spec.js` or `workspace.spec.js`. Run it, select a step and inspect the page snapshot, locator and network requests. Rerunning the test creates another account in the isolated test app.

To watch a scenario in a visible Edge window, run one of these commands.

```powershell
npm --prefix tests/playwright run test:headed -- --grep "uploaded image"
npm --prefix tests/playwright run test:headed -- --grep "invited viewer"
npm --prefix tests/playwright run test:headed -- --grep "bulk star"
```

For a release check, inspect the following while stepping through the tests.

- **Uploaded image** — The image appears after reopening the task and the browser can load its `/api/images/<id>` URL.
- **Invited viewer** — The second browser context shows the invited workspace with the Viewer role and its shared task.
- **Bulk star** — Both selected tasks regain their stars after undoing the move to Trash.
- **Help** — The workspace bar leaves the close button clickable at 1280 × 800.

Close UI mode before starting a second run on the same port. Use the headless command from [Testing Ligare](ui-tests.md) to reproduce the CI run.
