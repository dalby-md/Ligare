const { test, expect } = require('@playwright/test');
const { randomUUID } = require('node:crypto');
const { readFile } = require('node:fs/promises');
const { ensureSignedIn, createTask, openTaskExport } = require('./helpers');

async function assertUiNotFrozen(page) {
  await expect(page.locator('body')).not.toHaveClass(/has-blocking-modal/);
  const allInteractive = await page.evaluate(() =>
    Array.from(document.querySelectorAll('.app-shell > *')).every((el) => !el.inert)
  );
  expect(allInteractive, 'No .app-shell child should remain inert after closing a modal').toBe(true);
}

test('local registration, sign out, incorrect password and sign in', async ({ page }) => {
  const email = `user-${randomUUID()}@example.com`;
  await page.goto('/login.html');
  await page.locator('#tabRegister').click();
  await page.locator('#displayName').fill('Edge user');
  await page.locator('#email').fill(email);
  await page.locator('#password').fill('Password123!');
  await page.locator('#confirmPassword').fill('Password123!');
  await page.locator('#submitBtn').click();
  await page.locator('#first-run-skip-button').click();
  await page.locator('#shell-account').click();
  await page.getByRole('button', { name: 'Sign out' }).click();
  await page.locator('#email').fill(email);
  await page.locator('#password').fill('Incorrect123!');
  await page.locator('#submitBtn').click();
  await expect(page.locator('#errorBox')).toBeVisible();
  await page.locator('#password').fill('Password123!');
  await page.locator('#submitBtn').click();
  await expect(page.locator('#new-task-button')).toBeVisible();
});

test.describe('Signed-in workspace', () => {
  test.beforeEach(async ({ page }) => {
    await ensureSignedIn(page);
  });

  test('ordinary HTTP refreshes the list without replacing an unsaved edit', async ({ page }) => {
    await createTask(page, 'My task');
    await page.locator('#task-title').fill('Still typing');
    const me = await (await page.request.get('/api/auth/me')).json();
    const send = async (type, payload) => {
      const response = await page.request.post('/api/bridge', {
        headers: { 'X-CSRF-TOKEN': me.csrfToken, 'X-Workspace-Id': me.activeWorkspaceId },
        data: { messageId: randomUUID(), type, payload }
      });
      const result = await response.json();
      expect(result.ok).toBe(true);
      return result.payload;
    };
    const [list] = await send('taskList.list', {});
    const lookups = await send('task.lookups.get', {});
    await send('task.create', {
      title: 'Added remotely', taskListId: list.id, taskTypeCode: lookups.taskTypes[0].code
    });
    await expect(page.locator('#task-list')).toContainText('Added remotely', { timeout: 25000 });
    await expect(page.locator('#task-title')).toHaveValue('Still typing');
  });

  test('keyboard shortcuts open, validate and dismiss the new task dialog', async ({ page }) => {
    await page.keyboard.press('Alt+n');
    await expect(page.locator('#new-task-title-input')).toBeFocused();
    await page.locator('#new-task-title-input').fill('   ');
    await page.locator('#new-task-save-button').click();
    await expect(page.locator('#new-task-error')).toBeVisible();
    await page.keyboard.press('Escape');
    await expect(page.locator('#new-task-overlay')).toBeHidden();
    await expect(page.locator('.task-row')).toHaveCount(0);
    // The single-key shortcut only applies outside text fields and editors.
    await page.locator('#new-task-button').press('?');
    await expect(page.locator('#shortcuts-overlay')).toBeVisible();
    await page.keyboard.press('Escape');
    await expect(page.locator('#shortcuts-overlay')).toBeHidden();
  });

  test('Ctrl+S saves a renamed task, search filters and opens the match', async ({ page }) => {
    await createTask(page, 'Before');
    await page.locator('#task-title').fill('København');
    await page.keyboard.press('Control+s');
    await expect(page.locator('.task-row')).toContainText('København');
    await createTask(page, 'Paris');
    await page.reload();
    await expect(page.locator('.task-row')).toHaveCount(2);
    await page.keyboard.press('Control+Shift+f');
    const search = page.locator('#task-search');
    await expect(search).toBeFocused();
    await search.fill('køben');
    await expect(page.locator('.task-row')).toHaveCount(1);
    await page.locator('.task-row').click();
    await expect(page.locator('#task-title')).toHaveValue('København');
  });

  test('complete and reopen a task from the completed view', async ({ page }) => {
    await createTask(page, 'Finish report');
    await page.locator('#complete-button').click();
    await expect(page.locator('#task-undo-button')).toBeVisible();
    await page.locator('[data-task-view="completed"]').click();
    await expect(page.locator('.task-row')).toContainText('Finish report');
    await page.locator('.task-row-more').click();
    await page.locator('[data-task-action="reopen"]').click();
    await expect(page.locator('#task-title')).toBeEditable();
    await page.locator('[data-task-view="active"]').click();
    await expect(page.locator('.task-row')).toContainText('Finish report');
  });

  test('star, move to Trash and restore with the star intact', async ({ page }) => {
    await createTask(page, 'Keep me');
    const star = page.locator('.task-row-star-button');
    await star.click();
    await expect(star).toHaveAttribute('aria-pressed', 'true');
    await page.locator('[data-task-view="starred"]').click();
    await page.locator('.task-row-more').click();
    await page.locator('[data-task-action="trash"]').click();
    await expect(page.locator('#task-undo-button')).toBeVisible();
    await page.locator('[data-task-view="trash"]').click();
    await page.locator('.task-row-more').click();
    await page.locator('[data-task-action="restore"]').click();
    await expect(page.locator('#task-title')).toBeEditable();
    await page.locator('[data-task-view="starred"]').click();
    await expect(page.locator('.task-row')).toContainText('Keep me');
    await expect(star).toHaveAttribute('aria-pressed', 'true');
  });

  test('checklist completion and timeline comments persist independently', async ({ page }) => {
    await createTask(page, 'Triage');
    await page.locator('#checklist-new-text').fill('Reproduce');
    await page.locator('#checklist-add-button').click();
    await page.locator('.checklist-completed').check();
    await expect(page.locator('#checklist-progress')).toHaveText('1/1');
    await page.locator('#comment-text').fill('Observed on Edge');
    await page.locator('#comment-add-button').click();
    const timeline = page.locator('#timeline-list');
    await expect(timeline).toContainText('Observed on Edge');
    await page.reload();
    await page.locator('.task-row').click();
    await expect(page.locator('.checklist-completed')).toBeChecked();
    await expect(timeline).toContainText('Observed on Edge');
    await page.locator('.timeline-delete-comment-button').click();
    await page.locator('#confirmation-confirm-button').click();
    await expect(timeline).not.toContainText('Observed on Edge');
    await expect(page.locator('.checklist-text')).toHaveValue('Reproduce');
  });

  test('attachment upload, download and confirmed removal', async ({ page }) => {
    await createTask(page, 'Evidence');
    await page.locator('#attachment-file').setInputFiles({
      name: 'note.txt', mimeType: 'text/plain', buffer: Buffer.from('Evidence')
    });
    const file = page.locator('.attachment-download-button');
    await expect(file).toHaveText('note.txt');
    const download = page.waitForEvent('download');
    await file.click();
    const saved = await download;
    expect(saved.suggestedFilename()).toBe('note.txt');
    expect(await readFile(await saved.path(), 'utf8')).toBe('Evidence');
    await page.locator('.attachment-delete-button').click();
    await page.locator('#confirmation-confirm-button').click();
    await expect(file).toHaveCount(0);
  });

  test('cancel navigation keeps the draft, discard restores the saved task', async ({ page }) => {
    await createTask(page, 'First');
    await createTask(page, 'Second');
    const title = page.locator('#task-title');
    await title.fill('Draft');
    const first = page.locator('.task-row', { hasText: 'First' });
    await first.click();
    await page.locator('#unsaved-cancel-button').click();
    await expect(title).toHaveValue('Draft');
    await first.click();
    await page.locator('#unsaved-discard-button').click();
    await expect(title).toHaveValue('First');
    await page.locator('.task-row', { hasText: 'Second' }).click();
    await expect(title).toHaveValue('Second');
  });

  test('waiting task requires confirmation before completion', async ({ page }) => {
    await createTask(page, 'Await reply');
    await page.locator('#waiting-text').fill('Support');
    await page.locator('#save-button').click();
    await expect(page.locator('#save-status')).toHaveText('Saved');
    await page.locator('#complete-button').click();
    await expect(page.locator('#complete-wait-target')).toHaveText('Support');
    await page.locator('#complete-wait-cancel-button').click();
    await expect(page.locator('#waiting-text')).toHaveValue('Support');
    await page.locator('#complete-button').click();
    await page.locator('#complete-wait-clear-button').click();
    await expect(page.locator('#task-undo-button')).toBeVisible();
    await page.locator('[data-task-view="completed"]').click();
    await expect(page.locator('.task-row')).toContainText('Await reply');
  });

  test('bulk star and trash, then undo restores both tasks', async ({ page }) => {
    await createTask(page, 'First');
    await createTask(page, 'Second');
    await expect(page.locator('.task-row')).toHaveCount(2);
    for (const action of ['star', 'trash']) {
      await page.locator('#task-select-mode-button').click();
      await page.locator('#task-select-all').check();
      await page.locator(`#task-bulk-${action}`).click();
      if (action === 'star') {
        await expect(page.locator('.task-row-star-button.is-starred')).toHaveCount(2);
      }
    }
    await expect(page.locator('.task-row')).toHaveCount(0);
    await page.locator('#task-undo-button').click();
    await expect(page.locator('.task-row-star-button.is-starred')).toHaveCount(2);
  });

  test('Markdown export downloads the current task inventory in the browser', async ({ page }) => {
    await createTask(page, 'Check København export');
    await openTaskExport(page);
    const pending = page.waitForEvent('download');
    await page.locator('#task-export-confirm-button').click();
    const download = await pending;
    expect(download.suggestedFilename()).toMatch(/^ligare-results-.+[.]md$/);
    expect(await readFile(await download.path(), 'utf8')).toContain('Check København export');
    await expect(page.locator('#task-export-overlay')).toBeHidden();
  });

  test('data settings explain the limits of workspace exports', async ({ page }) => {
    await page.locator('#settings-button').click();
    await page.locator('[data-preference-section="database"]').click();
    const panel = page.locator('[data-preference-panel="database"]');
    await expect(panel).toContainText('Export JSON');
    await expect(panel).toContainText('server administrator');
    await expect(panel.getByRole('button')).toHaveCount(0);
  });

  test('sample tasks can be added and removed in an empty workspace', async ({ page }) => {
    await page.locator('#settings-button').click();
    await page.locator('[data-preference-section="sample-data"]').click();
    await page.locator('#add-sample-data-button').click();
    await expect(page.locator('#sample-data-status')).toContainText('Sample data added', { timeout: 25000 });
    await page.locator('#remove-sample-data-button').click();
    await page.locator('#confirmation-confirm-button').click();
    await expect(page.locator('#sample-data-status')).toContainText('removed', { timeout: 25000 });
    await expect(page.locator('#add-sample-data-button')).toBeVisible();
    await expect(page.locator('#task-list .task-row')).toHaveCount(0);
  });

  test('workspace JSON export includes the saved task and its checklist', async ({ page }) => {
    await createTask(page, 'Export this task');
    await page.locator('#checklist-new-text').fill('Verify export');
    await page.locator('#checklist-add-button').click();
    await expect(page.locator('.checklist-text')).toHaveValue('Verify export');
    await page.locator('#shell-data').click();
    await page.getByRole('button', { name: 'Export JSON' }).click();
    const modal = page.locator('#web-shell-modal-overlay');
    await expect(modal).toBeVisible();
    await expect(modal.getByRole('group', { name: 'Scope' }).getByRole('button', { name: 'All' })).toHaveAttribute('aria-pressed', 'true');
    await expect(modal.getByRole('group', { name: 'Status' }).getByRole('button', { name: 'Only active' })).toHaveAttribute('aria-pressed', 'true');
    const pending = page.waitForEvent('download');
    await modal.getByRole('button', { name: 'Download JSON' }).click();
    const snapshot = JSON.parse(await readFile(await (await pending).path(), 'utf8'));
    expect(snapshot.exportVersion).toBe(1);
    expect(snapshot.workspace.id).toBe(await page.locator('#okf-workspace-select').inputValue());
    expect(snapshot.tasks).toMatchObject([
      { title: 'Export this task', checklist: [{ text: 'Verify export', isCompleted: false }] }
    ]);
    await expect(modal).toBeHidden();
    await assertUiNotFrozen(page);
    await page.locator('#new-task-button').click();
    await expect(page.locator('#new-task-overlay')).toBeVisible();
    await page.keyboard.press('Escape');
    await expect(page.locator('#new-task-overlay')).toBeHidden();
  });

  test('export JSON filters by scope and status and never freezes on cancel or Escape', async ({ page }) => {
    await createTask(page, 'Alpha task');
    await createTask(page, 'Beta task');
    await createTask(page, 'Done task');
    await page.locator('#complete-button').click();
    await expect(page.locator('#task-undo-button')).toBeVisible();

    await page.locator('#task-search').fill('Alpha');
    await expect(page.locator('.task-row')).toHaveCount(1);

    await page.locator('#shell-data').click();
    await page.getByRole('button', { name: 'Export JSON' }).click();
    const modal = page.locator('#web-shell-modal-overlay');
    await expect(modal).toBeVisible();
    const tree = modal.locator('.import-tree');
    await expect(tree).toContainText('Alpha task');
    await expect(tree).toContainText('Beta task');
    await expect(tree).not.toContainText('Done task');

    await modal.getByRole('group', { name: 'Status' }).getByRole('button', { name: 'All' }).click();
    await expect(tree).toContainText('Done task');

    await modal.getByRole('group', { name: 'Scope' }).getByRole('button', { name: 'Current view' }).click();
    await expect(tree).toContainText('Alpha task');
    await expect(tree).not.toContainText('Beta task');
    await expect(tree).not.toContainText('Done task');

    await modal.getByRole('group', { name: 'Scope' }).getByRole('button', { name: 'All' }).click();
    await expect(tree).toContainText('Beta task');
    await expect(tree).toContainText('Done task');
    await tree.locator('.import-tree-task', { hasText: 'Beta task' }).locator('input[type="checkbox"]').uncheck();

    const pending = page.waitForEvent('download');
    await modal.getByRole('button', { name: 'Download JSON' }).click();
    const snapshot = JSON.parse(await readFile(await (await pending).path(), 'utf8'));
    const exportedTitles = snapshot.tasks.map((t) => t.title);
    expect(exportedTitles).toContain('Alpha task');
    expect(exportedTitles).toContain('Done task');
    expect(exportedTitles).not.toContain('Beta task');
    await expect(modal).toBeHidden();
    await assertUiNotFrozen(page);

    // Cancel must not leave the app shell inert.
    await page.locator('#shell-data').click();
    await page.getByRole('button', { name: 'Export JSON' }).click();
    await expect(modal).toBeVisible();
    await modal.getByRole('button', { name: 'Cancel' }).click();
    await expect(modal).toBeHidden();
    await assertUiNotFrozen(page);

    // Escape must close the web-shell modal and leave the app shell interactive.
    await page.locator('#shell-data').click();
    await page.getByRole('button', { name: 'Export JSON' }).click();
    await expect(modal).toBeVisible();
    await page.keyboard.press('Escape');
    await expect(modal).toBeHidden();
    await assertUiNotFrozen(page);
  });

  test('export JSON tree scrolls with sample data and never freezes on close', async ({ page }) => {
    await page.locator('#settings-button').click();
    await page.locator('[data-preference-section="sample-data"]').click();
    await page.locator('#add-sample-data-button').click();
    await expect(page.locator('#sample-data-status')).toContainText('Sample data added', { timeout: 25000 });
    await page.locator('#settings-close-button').click();
    await expect(page.locator('#settings-overlay')).toBeHidden();

    const modal = page.locator('#web-shell-modal-overlay');
    await page.locator('#shell-data').click();
    await page.getByRole('button', { name: 'Export JSON' }).click();
    await expect(modal).toBeVisible();
    const isScrollable = await modal.locator('.import-tree').evaluate((el) => el.scrollHeight > el.clientHeight);
    expect(isScrollable, 'Export tree with sample data should be scrollable').toBe(true);
    await modal.getByRole('button', { name: 'Cancel' }).click();
    await expect(modal).toBeHidden();
    await assertUiNotFrozen(page);
  });

  test('import JSON into a new workspace with tree selection and keep UI responsive', async ({ page }) => {
    await createTask(page, 'Import keep');
    await createTask(page, 'Import skip');

    await page.locator('#shell-data').click();
    await page.getByRole('button', { name: 'Export JSON' }).click();
    const modal = page.locator('#web-shell-modal-overlay');
    const pending = page.waitForEvent('download');
    await modal.getByRole('button', { name: 'Download JSON' }).click();
    const exportPath = await (await pending).path();
    await expect(modal).toBeHidden();
    await assertUiNotFrozen(page);

    const fileChooserPromise = page.waitForEvent('filechooser');
    await page.locator('#shell-data').click();
    await page.getByRole('button', { name: 'Import JSON' }).click();
    const fileChooser = await fileChooserPromise;
    await fileChooser.setFiles(exportPath);

    await expect(modal).toBeVisible();
    await expect(modal.locator('.import-tree')).toContainText('Import keep');
    await expect(modal.locator('.import-tree')).toContainText('Import skip');
    await modal.locator('.import-tree-task', { hasText: 'Import skip' }).locator('input[type="checkbox"]').uncheck();
    await modal.locator('#ws-import-name').fill('Imported Workspace');
    await modal.getByRole('button', { name: 'Import workspace' }).click();

    await expect(page.locator('#okf-workspace-select option:checked')).toContainText('Imported Workspace');
    await expect(page.locator('.task-row')).toHaveText([/Import keep/]);
    await assertUiNotFrozen(page);
  });

  test('regular users keep a red warning above the workspace after demo acknowledgement and reload', async ({ page }) => {
    const banner = page.locator('#okf-demo-warning-bar');
    await expect(banner).toHaveCount(0);
    const demo = { enabled: true, isExempt: false, requiresAcknowledgement: false, retentionDays: 10 };
    await page.route('**/api/auth/me', async (route) => {
      const response = await route.fetch();
      await route.fulfill({ response, json: { ...await response.json(), demo } });
    });
    await page.reload();
    await expect(banner).toContainText('Demo warning');
    await expect(banner).toContainText('may be deleted');
    await expect(banner).toHaveCSS('animation-name', 'none');
    await expect(banner.locator('span')).toHaveCSS('animation-name', 'demo-warning-blink');
    await page.emulateMedia({ reducedMotion: 'reduce' });
    await expect(banner.locator('span')).toHaveCSS('animation-name', 'none');
    await page.emulateMedia({ reducedMotion: 'no-preference' });
    await expect(page.locator('#demo-ack-overlay')).toHaveCount(0);
    demo.userExpiresUtc = demo.activeWorkspaceExpiresUtc = '2027-01-10T12:00:00Z';
    await page.reload();
    await expect(banner).toContainText('2027-01-10 12:00 UTC');
    await expect(banner).not.toHaveClass(/is-blinking/);
    await expect(banner).toHaveCSS('background-color', 'rgb(185, 28, 28)');
    for (const width of [1280, 390]) {
      await page.setViewportSize({ width, height: 800 });
      await expect(banner).toBeInViewport({ ratio: 1 });
      const bar = await banner.boundingBox();
      const header = await page.locator('#okf-web-shell-bar').boundingBox();
      expect(bar.y).toBe(0);
      expect(bar.y + bar.height).toBeLessThanOrEqual(header.y);
    }
  });

  test('demo banner remains visible for exempt admins without expiry dates and stays off outside demo mode', async ({ page }) => {
    const banner = page.locator('#okf-demo-warning-bar');
    await expect(banner).toHaveCount(0);
    await page.route('**/api/auth/me', async (route) => {
      const response = await route.fetch();
      const json = await response.json();
      json.demo = {
        enabled: true, isExempt: true, requiresAcknowledgement: false,
        userExpiresUtc: null, activeWorkspaceExpiresUtc: null
      };
      await route.fulfill({ response, json });
    });
    await page.reload();
    await expect(banner).toBeInViewport();
    await expect(banner).toContainText('Demo mode');
    await expect(banner).toContainText('System Admin account is exempt');
    await expect(banner).not.toContainText('will be permanently deleted');
    await expect(page.locator('#demo-ack-overlay')).toHaveCount(0);
    await expect(banner).not.toHaveClass(/is-blinking/);
    await expect(banner).toBeVisible();
  });

  test('demo mode requires UNDERSTOOD acknowledgement, displays warning bar, and does not freeze UI', async ({ page }) => {
    await page.route('**/api/auth/me', async (route) => {
      const response = await route.fetch();
      const json = await response.json();
      json.demo = {
        enabled: true,
        retentionDays: 10,
        isExempt: false,
        requiresAcknowledgement: true,
        userExpiresUtc: '2027-01-10T12:00:00Z',
        activeWorkspaceExpiresUtc: '2027-01-15T12:00:00Z'
      };
      await route.fulfill({ response, json });
    });
    await page.route('**/api/auth/demo-acknowledge', (route) =>
      route.fulfill({ status: 200, json: { ok: true } })
    );

    await page.reload();
    await page.locator('#first-run-skip-button').waitFor({ state: 'attached' });

    const ackOverlay = page.locator('#demo-ack-overlay');
    await expect(ackOverlay).toBeVisible();
    const continueBtn = ackOverlay.getByRole('button', { name: 'Continue' });
    await expect(continueBtn).toBeDisabled();
    await page.keyboard.press('Escape');
    await expect(ackOverlay).toBeVisible();

    const warnBar = page.locator('#okf-demo-warning-bar');
    await expect(warnBar).toBeVisible();
    await expect(warnBar).toContainText('2027-01-10');
    await expect(warnBar).toContainText('2027-01-15');
    await expect(warnBar).toContainText('follows owner');

    await ackOverlay.locator('#demo-ack-input').fill('UNDERSTOOD');
    await expect(continueBtn).toBeEnabled();
    await continueBtn.click();
    await expect(ackOverlay).toHaveCount(0);
    await expect(warnBar).toBeInViewport();

    // Dismiss the first-run modal if it appeared behind the demo overlay, then verify UI is interactive.
    const skipBtn = page.locator('#first-run-skip-button');
    if (await skipBtn.isVisible()) {
      await skipBtn.click();
      await expect(page.locator('#first-run-overlay')).toBeHidden();
    }
    await assertUiNotFrozen(page);
    await page.locator('#help-button').click();
    await page.locator('[data-help-topic="account-access"]').click();
    await expect(page.locator('#help-content')).toContainText('Any Google account');
    await expect(page.locator('#help-content')).toContainText('UNDERSTOOD');
    await page.locator('#help-close-button').click();
    await page.locator('#new-task-button').click();
    await expect(page.locator('#new-task-overlay')).toBeVisible();
    await page.keyboard.press('Escape');
    await expect(page.locator('#new-task-overlay')).toBeHidden();
  });

  test('system admin settings tab is restricted to system admins and saves settings', async ({ page }) => {
    // When run alone the first registration bootstraps the administrator.
    if ((await (await page.request.get('/api/auth/me')).json()).user.isSystemAdmin) {
      await page.request.post('/api/auth/logout');
      await ensureSignedIn(page);
    }
    await page.locator('#settings-button').click();
    await expect(page.locator('#system-admin-nav-button')).toBeHidden();
    await page.locator('#settings-close-button').click();
    await expect(page.locator('#settings-overlay')).toBeHidden();

    let savedPayload = null;
    const policy = { localRegistrationMode: 'Open', externalRegistrationMode: 'Open', adminInvitesOnly: false };
    await page.route('**/api/auth/me', async (route) => {
      const response = await route.fetch();
      const json = await response.json();
      if (json.user) json.user.isSystemAdmin = true;
      await route.fulfill({ response, json });
    });
    await page.route('**/api/auth/config', async (route) => {
      const response = await route.fetch();
      const json = await response.json();
      json.loginBanner = '';
      Object.assign(json, policy);
      await route.fulfill({ response, json });
    });
    await page.route('**/api/auth/settings', async (route) => {
      if (route.request().method() === 'PUT') {
        savedPayload = route.request().postDataJSON();
        if ('localInviteOnly' in savedPayload) policy.localRegistrationMode = savedPayload.localInviteOnly ? 'InviteOnly' : 'Open';
        if ('externalInviteOnly' in savedPayload) policy.externalRegistrationMode = savedPayload.externalInviteOnly ? 'InviteOnly' : 'Open';
        if ('allowOwnerDirectory' in savedPayload) policy.allowOwnerDirectory = savedPayload.allowOwnerDirectory;
        if ('adminInvitesOnly' in savedPayload) policy.adminInvitesOnly = savedPayload.adminInvitesOnly;
        await route.fulfill({
          status: 200,
          json: {
            enableLocalLogin: true,
            googleEnabled: false,
            entraIdEnabled: false,
            showExternalAuthInfo: true,
            allowSystemAdminLogEntryDeletion: false,
            ...policy,
            loginBanner: savedPayload.loginBanner ?? ''
          }
        });
        return;
      }
      await route.continue();
    });

    await page.reload();
    await page.locator('#first-run-skip-button').click();
    await expect(page.locator('#first-run-overlay')).toBeHidden();

    await page.locator('#settings-button').click();
    const navBtn = page.locator('#system-admin-nav-button');
    await expect(navBtn).toBeVisible();
    await navBtn.click();
    await expect(page.locator('[data-preference-panel="system-admin"]')).toBeVisible();
    const registration = page.getByRole('group', { name: 'Local accounts', exact: true });
    const external = page.getByRole('group', { name: 'Google and Microsoft Entra ID', exact: true });
    const invitations = page.getByRole('group', { name: 'Who can invite new users?' });
    await expect(registration.getByText('Anyone')).toHaveAttribute('aria-pressed', 'true');
    await registration.getByText('Invited users only').click();
    await expect(registration.getByText('Invited users only')).toHaveAttribute('aria-pressed', 'true');
    expect(savedPayload).toEqual({ localInviteOnly: true });
    await expect(external.getByText('Anyone')).toHaveAttribute('aria-pressed', 'true');
    await external.getByText('Invited users only').click();
    await expect(external.getByText('Invited users only')).toHaveAttribute('aria-pressed', 'true');
    expect(savedPayload).toEqual({ externalInviteOnly: true });
    await expect(registration.getByText('Invited users only')).toHaveAttribute('aria-pressed', 'true');
    await expect(invitations.getByText('All users')).toHaveAttribute('aria-pressed', 'true');
    await invitations.getByText('System admins only').click();
    await expect(invitations.getByText('System admins only')).toHaveAttribute('aria-pressed', 'true');
    expect(savedPayload).toEqual({ adminInvitesOnly: true });
    const directory = page.getByRole('group', { name: 'Who can browse registered users?' });
    await expect(directory.getByText('System admins only')).toHaveAttribute('aria-pressed', 'true');
    await directory.getByText('All workspace owners').click();
    await expect(directory.getByText('All workspace owners')).toHaveAttribute('aria-pressed', 'true');
    expect(savedPayload).toEqual({ allowOwnerDirectory: true });
    await expect(invitations.getByText('System admins only')).toHaveAttribute('aria-pressed', 'true');
    await expect(registration.getByText('Invited users only')).toHaveAttribute('aria-pressed', 'true');
    await page.locator('#system-admin-login-banner').fill('Maintenance tonight');
    await page.locator('#system-admin-save-banner').click();
    await expect.poll(() => savedPayload).toEqual({ loginBanner: 'Maintenance tonight' });
    await page.locator('#settings-close-button').click();
    await expect(page.locator('#settings-overlay')).toBeHidden();
    await assertUiNotFrozen(page);
  });

  test('demo registration policies are locked while invitation permissions remain editable', async ({ page }) => {
    await page.route('**/api/auth/me', async route => {
      const response = await route.fetch();
      const json = await response.json();
      json.user.isSystemAdmin = true;
      await route.fulfill({ response, json });
    });
    const policy = {
      demoMode: true, localRegistrationMode: 'InviteOnly', externalRegistrationMode: 'Open',
      enableLocalLogin: true, googleEnabled: true, googleHasCredentials: true,
      entraIdEnabled: false, adminInvitesOnly: true
    };
    await page.route('**/api/auth/config', route => route.fulfill({ json: policy }));
    await page.route('**/api/auth/settings', route =>
      route.fulfill({ json: { ...policy, ...route.request().postDataJSON() } }));
    await page.reload();
    await page.locator('#first-run-skip-button').click();
    await page.locator('#settings-button').click();
    await page.locator('#system-admin-nav-button').click();
    const local = page.getByRole('group', { name: 'Local accounts', exact: true });
    const external = page.getByRole('group', { name: 'Google and Microsoft Entra ID', exact: true });
    await expect(local.getByText('Invited users only')).toHaveAttribute('aria-pressed', 'true');
    await expect(external.getByText('Anyone')).toHaveAttribute('aria-pressed', 'true');
    await expect(page.locator('#local-registration-help')).toContainText('require a valid invitation');
    for (const group of [local, external]) {
      await expect(group.getByText('Anyone')).toBeDisabled();
      await expect(group.getByText('Invited users only')).toBeDisabled();
    }
    const directory = page.getByRole('group', { name: 'Who can browse registered users?' });
    await expect(directory.getByText('System admins only')).toHaveAttribute('aria-pressed', 'true');
    const admins = page.getByRole('group', { name: 'Who can invite new users?' }).getByText('System admins only');
    await expect(admins).toHaveAttribute('aria-pressed', 'true');
    await page.getByRole('button', { name: 'All users', exact: true }).click();
    await expect(admins).toHaveAttribute('aria-pressed', 'false');
    await expect(local.getByText('Anyone')).toBeDisabled();
    await expect(external.getByText('Invited users only')).toBeDisabled();
  });

  test('keyboard shortcuts modal lays out columns without horizontal overflow', async ({ page }) => {
    await page.locator('#new-task-button').press('?');
    await expect(page.locator('#shortcuts-overlay')).toBeVisible();
    const hasOverflow = await page.locator('#shortcuts-groups').evaluate((el) => el.scrollWidth > el.clientWidth);
    expect(hasOverflow, '#shortcuts-groups should not overflow horizontally').toBe(false);
    await page.keyboard.press('Escape');
    await expect(page.locator('#shortcuts-overlay')).toBeHidden();
    await assertUiNotFrozen(page);
  });

  test('generate a read-only token and verify its scope in the token list', async ({ page }) => {
    await page.locator('#shell-account').click();
    await page.getByRole('button', { name: 'MCP Tokens' }).click();
    await page.locator('#mcp-token-name').fill('Reader');
    await page.locator('#mcp-token-scopes').selectOption('read');
    await page.getByRole('button', { name: 'Generate token' }).click();
    await expect(page.locator('#mcp-server-url')).toHaveValue(new URL('/mcp', page.url()).href);
    const value = await page.locator('#mcp-token-value').inputValue();
    expect(value.length).toBeGreaterThan(0);
    await page.locator('#web-shell-modal-actions').getByRole('button', { name: 'Done' }).click();
    const tokens = await (await page.request.get('/api/tokens')).json();
    expect(tokens).toMatchObject([{ name: 'Reader', scopes: 'read' }]);
    expect(JSON.stringify(tokens).includes(value)).toBe(false);
  });

  test('create a list and assign a task to it', async ({ page }) => {
    await page.locator('#manage-task-lists-button').click();
    await page.locator('#task-list-new-button').click();
    await page.locator('#task-list-detail-name').fill('Engineering');
    await page.locator('#task-list-detail-save').click();
    await expect(page.locator('.task-list-manager-select', { hasText: 'Engineering' })).toBeVisible();
    await page.locator('#task-lists-close-button').click();
    await page.locator('#task-list-switcher').selectOption({ label: 'All lists' });
    await page.locator('#new-task-button').click();
    await expect(page.locator('#new-task-list-select')).toBeVisible();
    await page.locator('#new-task-list-select').selectOption({ label: 'Engineering' });
    await page.locator('#new-task-title-input').fill('Review');
    await page.locator('#new-task-save-button').click();
    await expect(page.locator('#task-title')).toHaveValue('Review');
    await expect(page.locator('#task-list-owner option:checked')).toHaveText('Engineering');
  });

  test('priority filter narrows the active queue and clears without losing tasks', async ({ page }) => {
    await createTask(page, 'Incident');
    await page.locator('#task-priority').selectOption('URGENT');
    await page.locator('#save-button').click();
    await expect(page.locator('#save-status')).toHaveText('Saved');
    await createTask(page, 'Routine');
    await expect(page.locator('.task-row')).toHaveCount(2);
    await page.locator('#task-filter-button').click();
    await page.locator('#task-priority-filter').selectOption('URGENT');
    await expect(page.locator('.task-row')).toHaveText([/Incident/]);
    await page.keyboard.press('Escape');
    await page.locator('#task-filter-clear').click();
    await expect(page.locator('.task-row')).toHaveCount(2);
  });

  test('help opens the published user guide and returns to the task', async ({ page }) => {
    await expect(page.getByRole('link', { name: 'GitHub', exact: true }))
      .toHaveAttribute('href', 'https://github.com/dalby-md/Ligare');
    await createTask(page, 'Read help');
    await page.locator('#help-button').click();
    await expect(page.locator('#help-content')).toContainText('Hotkey map');
    await page.locator('#help-content').getByRole('link', { name: 'Sign-in and invitations' }).click();
    await expect(page.locator('[data-help-topic="account-access"]')).toHaveAttribute('aria-current', 'page');
    await expect(page.locator('#help-content')).toContainText('If an invitation fails');
    await expect(page.locator('#help-content')).not.toContainText(/demo|UNDERSTOOD/i);
    await page.locator('[data-help-topic="okf-layer"]').click();
    await expect(page.locator('#help-content')).toContainText('okf://todo/index.md');
    await expect(page.getByRole('button', { name: 'Copy prompt' })).toBeVisible();
    await page.locator('[data-help-topic="mcp-server"]').click();
    await expect(page.locator('#help-content')).toContainText('Authorization: Bearer');
    await page.locator('#help-close-button').click();
    await expect(page.locator('#help-overlay')).toBeHidden();
    await expect(page.locator('#task-title')).toHaveValue('Read help');
  });

  async function createTeam(page) {
    await page.getByRole('button', { name: 'New workspace' }).click();
    await page.locator('#ws-create-name').fill('Team');
    await page.getByRole('button', { name: 'Create workspace' }).click();
    await expect(page.locator('#okf-workspace-select option:checked')).toContainText('Team');
    await page.locator('#first-run-skip-button').click();
  }

  test('switching workspaces keeps personal tasks out of the team queue', async ({ page }) => {
    const selector = page.locator('#okf-workspace-select');
    const personal = await selector.inputValue();
    await createTask(page, 'Personal task');
    await createTeam(page);
    await createTask(page, 'Shared task');
    await expect(page.locator('.task-row')).toHaveText([/Shared task/]);
    await selector.selectOption(personal);
    await expect(page.locator('.task-row')).toHaveText([/Personal task/]);
  });

  async function acceptWithPassword(guest, link, email, displayName) {
    const token = new URLSearchParams(new URL(link).hash.slice(1)).get('invite');
    expect(token).toBeTruthy();
    expect(link).not.toContain(email);
    await guest.goto(link);
    await expect(guest.locator('#email')).toBeHidden();
    await expect(guest.locator('#displayName')).toBeHidden();
    await expect(guest.locator('#authForm input:visible')).toHaveCount(2);
    await guest.locator('#password').fill('Password123!');
    await guest.locator('#confirmPassword').fill('Password123!');
    const registration = guest.waitForResponse(response =>
      response.url().endsWith('/api/auth/register') && response.request().method() === 'POST');
    await guest.locator('#submitBtn').click();
    const response = await registration;
    expect(response.status()).toBe(200);
    expect(response.request().postDataJSON()).toEqual({ inviteToken: token, password: 'Password123!' });
    await expect(guest.locator('#shell-account')).toContainText(displayName);
    const me = await (await guest.request.get('/api/auth/me')).json();
    expect(me.user).toMatchObject({ email, displayName });
    return me;
  }

  async function verifyNameAfterSignIn(browser, email, displayName) {
    const returning = await browser.newPage();
    try {
      await returning.goto('/login.html');
      await returning.locator('#email').fill(email);
      await returning.locator('#password').fill('Password123!');
      await returning.locator('#submitBtn').click();
      await expect(returning.locator('#shell-account')).toContainText(displayName);
      const me = await (await returning.request.get('/api/auth/me')).json();
      expect(me.user).toMatchObject({ email, displayName });
    } finally {
      await returning.close();
    }
  }

  test('invited users can update their profile name and keep it after signing in again', async ({ page, browser }) => {
    const email = `profile-${randomUUID()}@example.com`;
    const initial = 'Anna Nielsen';
    const renamed = 'Anna N.';
    const invitation = await page.request.post('/api/invites', { data: { email, displayName: initial } });
    await expect(invitation).toBeOK();
    const { token } = await invitation.json();
    const guest = await browser.newPage({ viewport: { width: 390, height: 800 } });
    try {
      await acceptWithPassword(guest, new URL('/login.html#invite=' + token, page.url()).href, email, initial);
      await guest.locator('#first-run-skip-button').click();
      const account = guest.locator('#shell-account');
      const profile = guest.getByRole('button', { name: 'Profile', exact: true });
      const name = guest.locator('#profile-display-name');
      const save = guest.getByRole('button', { name: 'Save name' });
      await account.click();
      await profile.click();
      await expect(name).toBeFocused();
      await expect(name).toHaveValue(initial);
      await expect(guest.locator('#profile-email')).toHaveValue(email);
      await expect(guest.locator('#profile-email')).toHaveJSProperty('readOnly', true);
      await name.fill('Discard this');
      await guest.keyboard.press('Escape');
      await expect(account).toBeFocused();
      await account.click();
      await profile.click();
      await expect(name).toHaveValue(initial);
      await name.fill('   ');
      await save.click();
      await expect(guest.locator('#web-shell-modal-overlay [role="alert"]')).toContainText('Enter your display name');
      await name.fill('  ' + renamed + '  ');
      await save.click();
      await expect(account).toHaveText(renamed);
      await expect(account).toBeFocused();
      await guest.reload();
      await expect(account).toHaveText(renamed);
    } finally {
      await guest.close();
    }
    await verifyNameAfterSignIn(browser, email, renamed);
  });

  test('account invitation creates only a personal workspace', async ({ page, browser }) => {
    const email = `account-${randomUUID()}@example.com`;
    await page.locator('#shell-account').click();
    await page.getByRole('button', { name: 'Invite to Ligare' }).click();
    await expect(page.locator('#ws-invite-role')).toHaveCount(0);
    const displayName = 'Søren Jensen';
    await page.locator('#ws-invite-name').fill(displayName);
    const submitted = page.waitForRequest(request => request.url().endsWith('/api/invites'));
    await page.locator('#ws-invite-email').fill(email);
    await page.getByRole('button', { name: 'Create invite link' }).click();
    expect((await submitted).postDataJSON()).toEqual({ email, displayName });
    const guest = await browser.newPage();
    try {
      const me = await acceptWithPassword(guest, await page.locator('#ws-invite-link').inputValue(), email, displayName);
      await expect(guest.locator('#okf-workspace-select option')).toHaveCount(1);
      expect(me.activeRole).toBe('Owner');
      expect(me.activeWorkspaceId).not.toBe(await page.locator('#okf-workspace-select').inputValue());
    } finally {
      await guest.close();
    }
    await verifyNameAfterSignIn(browser, email, displayName);
  });

  test('both invitation dialogs show the configured demo limit and explain a full allowance', async ({ page }) => {
    await page.route('**/api/auth/me', async route => {
      const response = await route.fetch();
      const json = await response.json();
      json.demo = { enabled: true, isExempt: true, maxInvitedUsersPerUser: 3 };
      await route.fulfill({ response, json });
    });
    await page.route('**/api/**/invites', route => route.fulfill({
      status: 400, json: { message: 'You have reached the demo limit of 3 people across all workspaces.' }
    }));
    await page.reload();
    await page.locator('#first-run-skip-button').click();
    await page.getByRole('button', { name: 'Invite', exact: true }).click();
    const modal = page.locator('#web-shell-modal-overlay');
    await expect(modal).toContainText('3 people across all your workspaces');
    await page.locator('#ws-invite-email').fill('extra@example.com');
    await page.getByRole('button', { name: 'Create invite link' }).click();
    await expect(modal).toContainText('reached the demo limit');
    await expect(page.locator('#ws-invite-email')).toHaveValue('extra@example.com');
    await page.keyboard.press('Escape');
    await page.locator('#shell-account').click();
    await page.getByRole('button', { name: 'Invite to Ligare' }).click();
    await expect(modal).toContainText('3 people across all your workspaces');
  });

  test('owner searches registered users, switches modes and adds a viewer without a link', async ({ page }) => {
    const id = randomUUID();
    await page.route('**/api/auth/me', async route => {
      const response = await route.fetch();
      await route.fulfill({ response, json: { ...await response.json(), canBrowseUsers: true } });
    });
    await page.route('**/member-candidates?*', route => {
      const q = new URL(route.request().url()).searchParams.get('q');
      return route.fulfill({ json: q === 'Alex' ? [{ id, displayName: 'Alex Grant', email: 'alex@example.com' }] : [] });
    });
    let payload;
    await page.route('**/workspaces/*/members', route => {
      payload = route.request().postDataJSON();
      return route.fulfill({ json: { added: true } });
    });
    await page.reload();
    await page.locator('#first-run-skip-button').click();
    await page.setViewportSize({ width: 390, height: 800 });
    await page.getByRole('button', { name: 'Invite', exact: true }).click();
    const modal = page.locator('#web-shell-modal-overlay');
    const search = modal.getByLabel('Find a registered user');
    await expect(search).toBeFocused();
    await expect(modal).toContainText('No matching users');
    await modal.getByRole('button', { name: 'New user' }).click();
    await expect(modal.locator('#ws-invite-email')).toBeFocused();
    await modal.getByRole('button', { name: 'Existing user' }).click();
    await search.fill('Alex');
    const person = modal.getByRole('radio', { name: /Alex Grant.*alex@example.com/ });
    await person.check();
    expect((await person.boundingBox()).width).toBeLessThanOrEqual(20);
    expect(await modal.locator('.web-shell-modal').evaluate(el => el.scrollWidth <= el.clientWidth)).toBe(true);
    await search.fill('missing');
    await expect(person).toHaveCount(0);
    await modal.getByText('Add to workspace').click();
    await expect(modal).toContainText('Select a registered user first');
    expect(payload).toBeUndefined();
    await search.fill('Alex');
    await person.check();
    await modal.getByLabel('Workspace role').selectOption('Viewer');
    await modal.getByText('Add to workspace').click();
    await expect(modal).toContainText('added as Viewer');
    expect(payload).toEqual({ userId: id, role: 'Viewer' });
    await expect(modal.locator('#ws-invite-link')).toHaveCount(0);
    await modal.getByText('Done').click();
    await expect(modal).toBeHidden();
  });

  test('restricted owners can invite existing members but cannot issue account links', async ({ page }) => {
    await page.route('**/api/auth/me', async route => {
      const response = await route.fetch();
      await route.fulfill({ response, json: { ...await response.json(), canInviteUsers: false, canBrowseUsers: false } });
    });
    await page.reload();
    await page.locator('#first-run-skip-button').click();
    await page.locator('#shell-account').click();
    await expect(page.locator('#shell-account-panel')).not.toContainText('Invite to Ligare');
    await page.keyboard.press('Escape');
    await page.getByRole('button', { name: 'Invite', exact: true }).click();
    await expect(page.locator('#web-shell-modal-overlay')).toContainText('Invite an existing Ligare user');
    await expect(page.locator('#ws-invite-role')).toBeVisible();
    await expect(page.locator('#ws-invite-search')).toHaveCount(0);
    await expect(page.locator('#ws-invite-email')).toBeVisible();
  });

  test('an invited viewer can open the shared queue in a second browser context', async ({ page, browser }) => {
    await createTeam(page);
    await createTask(page, 'Team review');
    const email = `viewer-${randomUUID()}@example.com`;
    await page.getByRole('button', { name: 'Invite', exact: true }).click();
    const displayName = 'Anna Nielsen';
    await page.locator('#ws-invite-name').fill(displayName);
    await page.locator('#ws-invite-email').fill(email);
    await page.locator('#ws-invite-role').selectOption('Viewer');
    await page.getByRole('button', { name: 'Create invite link' }).click();
    const invite = await page.locator('#ws-invite-link').inputValue();
    const viewer = await browser.newPage();
    try {
      const me = await acceptWithPassword(viewer, invite, email, displayName);
      expect(me.activeRole).toBe('Viewer');
      const workspace = viewer.locator('#okf-workspace-select');
      await expect(workspace.locator('option')).toHaveCount(2);
      if (await workspace.inputValue() !== await page.locator('#okf-workspace-select').inputValue()) {
        await viewer.locator('#first-run-skip-button').click();
        await workspace.selectOption({ label: 'Team (Viewer)' });
      }
      await expect(workspace.locator('option:checked')).toHaveText('Team (Viewer)');
      await expect(viewer.getByRole('button', { name: 'New workspace' })).toBeVisible();
      await expect(viewer.getByRole('button', { name: 'Invite', exact: true })).toHaveCount(0);
      await expect(viewer.locator('.task-row')).toHaveText([/Team review/]);
    } finally {
      await viewer.close();
    }
    await verifyNameAfterSignIn(browser, email, displayName);
  });
});

test('first-run modal imports v1 JSON and rejects unversioned JSON', async ({ page }) => {
  const response = await page.request.post('/api/auth/register', {
    data: { email: `first-run-${randomUUID()}@example.com`, password: 'Password123!', displayName: 'FirstRun' }
  });
  await expect(response).toBeOK();
  await page.goto('/');
  await expect(page.locator('#first-run-overlay')).toBeVisible();

  const badChooserPromise = page.waitForEvent('filechooser');
  await page.locator('#first-run-import-button').click();
  await (await badChooserPromise).setFiles({
    name: 'invalid.json',
    mimeType: 'application/json',
    buffer: Buffer.from(JSON.stringify({ tasks: [] }))
  });
  await expect(page.locator('#first-run-import-error')).toBeVisible();
  await expect(page.locator('#first-run-import-error')).toContainText('Unsupported export version');

  const validExport = {
    exportVersion: 1,
    appVersion: '2.0.0',
    exportedAtUtc: new Date().toISOString(),
    workspace: { id: randomUUID(), name: 'Backup', slug: 'backup' },
    lists: [{ id: 1, name: 'Imported list', sortOrder: 0 }],
    tasks: [{ id: 1, taskListId: 1, title: 'Restored from JSON', createdAt: new Date().toISOString(), updatedAt: new Date().toISOString() }],
    relations: []
  };
  const goodChooserPromise = page.waitForEvent('filechooser');
  await page.locator('#first-run-import-button').click();
  await (await goodChooserPromise).setFiles({
    name: 'valid-v1.json',
    mimeType: 'application/json',
    buffer: Buffer.from(JSON.stringify(validExport))
  });

  const modal = page.locator('#web-shell-modal-overlay');
  await expect(modal).toBeVisible();
  await expect(modal.locator('.import-tree')).toContainText('Restored from JSON');
  await modal.getByRole('button', { name: 'Import into workspace' }).click();
  await expect(modal).toBeHidden();
  await expect(page.locator('#first-run-overlay')).toBeHidden();
  await expect(page.locator('.task-row')).toContainText('Restored from JSON');
  await assertUiNotFrozen(page);
});
