const { test, expect } = require('@playwright/test');
const { randomUUID } = require('node:crypto');
const { readFile } = require('node:fs/promises');
const { ensureSignedIn, createTask } = require('./helpers');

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
    await page.locator('#task-export-button').click();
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
    const pending = page.waitForEvent('download');
    await page.getByRole('button', { name: 'Export JSON' }).click();
    const snapshot = JSON.parse(await readFile(await (await pending).path(), 'utf8'));
    expect(snapshot.workspace.id).toBe(await page.locator('#okf-workspace-select').inputValue());
    expect(snapshot.tasks).toMatchObject([
      { title: 'Export this task', checklist: [{ text: 'Verify export', isCompleted: false }] }
    ]);
  });

  test('generate a read-only token and verify its scope in the token list', async ({ page }) => {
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
    await page.getByRole('button', { name: '+ New Workspace' }).click();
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

  test('an invited viewer can open the shared queue in a second browser context', async ({ page, browser }) => {
    await createTeam(page);
    await createTask(page, 'Team review');
    const email = `viewer-${randomUUID()}@example.com`;
    await page.getByRole('button', { name: 'Invite', exact: true }).click();
    await page.locator('#ws-invite-email').fill(email);
    await page.locator('#ws-invite-role').selectOption('Viewer');
    await page.getByRole('button', { name: 'Create invite link' }).click();
    const invite = await page.locator('#ws-invite-link').inputValue();
    const viewer = await browser.newPage();
    try {
      await viewer.goto(invite);
      await viewer.locator('#displayName').fill('Reader');
      await viewer.locator('#email').fill(email);
      await viewer.locator('#password').fill('Password123!');
      await viewer.locator('#confirmPassword').fill('Password123!');
      const registration = viewer.waitForResponse(response =>
        response.url().endsWith('/api/auth/register') && response.request().method() === 'POST');
      await viewer.locator('#submitBtn').click();
      expect((await registration).status(), 'Invited viewer registration').toBe(200);
      const workspace = viewer.locator('#okf-workspace-select');
      await expect(workspace.locator('option')).toHaveCount(2);
      if (await workspace.inputValue() !== await page.locator('#okf-workspace-select').inputValue()) {
        await viewer.locator('#first-run-skip-button').click();
        await workspace.selectOption({ label: 'Team (Viewer)' });
      }
      await expect(workspace.locator('option:checked')).toHaveText('Team (Viewer)');
      await expect(viewer.locator('.task-row')).toHaveText([/Team review/]);
    } finally {
      await viewer.close();
    }
  });
});
