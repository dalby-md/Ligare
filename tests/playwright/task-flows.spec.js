const { test, expect } = require('@playwright/test');
const { ensureSignedIn, createTask } = require('./helpers');

test.beforeEach(async ({ page }) => ensureSignedIn(page));

async function interceptOnce(page, type, handle) {
  let handled = false;
  await page.route('**/api/bridge', async route => {
    const message = route.request().postDataJSON();
    if (handled || message.type !== type) return route.continue();
    handled = true;
    await handle(route, message);
  });
}

async function rejectOnce(page, type) {
  await interceptOnce(page, type, (route, message) => route.fulfill({
    json: { messageId: message.messageId, type: type + '.result', ok: false,
      error: { code: 'ValidationError', message: 'Please retry', details: {} } }
  }));
}

async function pauseOnce(page, type) {
  let release, started;
  const gate = new Promise(resolve => { release = resolve; });
  const pending = new Promise(resolve => { started = resolve; });
  await interceptOnce(page, type, async route => {
    started();
    await gate;
    await route.continue();
  });
  return { pending, release };
}

test('repeated Enter while creating sends exactly one task', async ({ page }) => {
  const request = await pauseOnce(page, 'task.create');
  await page.locator('#new-task-button').click();
  const input = page.locator('#new-task-title-input');
  await input.fill('Once');
  await input.press('Enter');
  await request.pending;
  await expect(page.locator('#new-task-save-button')).toBeDisabled();
  await input.press('Enter');
  await page.keyboard.press('Escape');
  await expect(page.locator('#new-task-overlay')).toBeVisible();
  request.release();
  await expect(page.locator('.task-row')).toHaveText([/Once/]);
});

test('failed creation preserves input and permits retry', async ({ page }) => {
  await rejectOnce(page, 'task.create');
  await page.locator('#new-task-button').click();
  const input = page.locator('#new-task-title-input');
  await input.fill('Retry me');
  await input.press('Enter');
  await expect(page.locator('#new-task-error')).toContainText('Please retry');
  await expect(input).toHaveValue('Retry me');
  await page.locator('#new-task-save-button').click();
  await expect(page.locator('.task-row')).toHaveText([/Retry me/]);
});

test('failed save keeps the edited title until retry succeeds', async ({ page }) => {
  await createTask(page, 'Original');
  await rejectOnce(page, 'task.update');
  await page.locator('#task-title').fill('Revised');
  await page.locator('#save-button').click();
  await expect(page.locator('#task-title')).toHaveValue('Revised');
  await expect(page.locator('#save-button')).toBeEnabled();
  await page.keyboard.press('Control+s');
  await expect(page.locator('.task-row')).toContainText('Revised');
  await page.reload();
  await expect(page.locator('#task-title')).toHaveValue('Revised');
});

for (const method of ['Escape', 'Cancel']) {
  test(method + ' clears validation and restores focus on next creation', async ({ page }) => {
    const open = page.locator('#new-task-button');
    await open.click();
    const input = page.locator('#new-task-title-input');
    await input.fill('   ');
    await input.press('Enter');
    await expect(input).toBeFocused();
    await expect(page.locator('#new-task-error')).toBeVisible();
    if (method === 'Escape') await input.press('Escape');
    else await page.locator('#new-task-cancel-button').click();
    await expect(open).toBeFocused();
    await open.click();
    await expect(input).toHaveValue('');
    await expect(page.locator('#new-task-error')).toBeHidden();
  });
}

test('a late empty view cannot replace the latest queue', async ({ page }) => {
  await createTask(page, 'Current');
  await expect(page.locator('.task-row')).toContainText('Current');
  const request = await pauseOnce(page, 'task.list');
  await page.locator('[data-task-view="completed"]').click();
  await request.pending;
  await page.locator('[data-task-view="all"]').click();
  await expect(page.locator('#task-list-title')).toHaveText('All');
  const settled = page.waitForResponse(r => r.url().endsWith('/api/bridge') &&
    r.request().postDataJSON().payload?.view === 'completed');
  request.release();
  await settled;
  await expect(page.locator('.task-row')).toContainText('Current');
  await expect(page.locator('#task-list-title')).toHaveText('All');
});

for (const type of ['task.export.columns.get', 'task.list']) {
  test(type + ' failure leaves report safely dismissible and retryable', async ({ page }) => {
    await createTask(page, 'Task');
    await expect(page.locator('.task-row')).toHaveCount(1);
    await rejectOnce(page, type);
    const open = page.locator('#task-export-button');
    await open.click();
    await expect(page.locator('#task-export-error')).toContainText('Please retry');
    await expect(page.locator('#task-export-confirm-button')).toBeDisabled();
    await page.keyboard.press('Escape');
    await expect(open).toBeFocused();
    await open.click();
    await expect(page.locator('#task-export-confirm-button')).toBeEnabled();
  });
}

for (const [type, action] of [['markdown','confirm'], ['html','copy-html']]) {
  test(type + ' failure retains the selected subset', async ({ page }) => {
    await createTask(page, 'Keep');
    await createTask(page, 'Drop');
    await rejectOnce(page, 'task.export.' + type);
    await page.locator('#task-export-button').click();
    const excluded = page.locator('#task-export-picker').getByLabel('Drop');
    await excluded.uncheck();
    const button = page.locator('#task-export-' + action + '-button');
    await button.click();
    await expect(page.locator('#task-export-error')).toContainText('Please retry');
    await expect(button).toBeEnabled();
    await expect(excluded).not.toBeChecked();
  });
}

for (const key of ['Enter', 'ArrowDown']) {
  test(key + ' opens an exact ID even when another title contains that ID', async ({ page }) => {
    await createTask(page, 'Wanted');
    const id = await page.locator('.task-row').getAttribute('data-task-id');
    await createTask(page, 'Reference #' + id);
    const search = page.locator('#task-search');
    await search.fill('#' + id);
    await expect(page.locator('.task-row')).toHaveCount(1);
    await search.press(key);
    await expect(page.locator('#task-title')).toHaveValue('Wanted');
  });
}

for (const [query, match] of [['åRH', 'Århus'], ['100%', '100%'], ['_', 'A_B'], ['#abc', '#abc']]) {
  test('literal search for ' + query, async ({ page }) => {
    await createTask(page, match);
    await createTask(page, 'Unrelated');
    await page.locator('#task-search').fill(query);
    await expect(page.locator('.task-row')).toHaveCount(1);
    await expect(page.locator('.task-row')).toContainText(match);
    await page.locator('#task-search').clear();
    await expect(page.locator('.task-row')).toHaveCount(2);
  });
}

for (const [days, kind] of [[-1,'overdue'], [0,'due-soon'], [13,'due-soon'], [14,'normal']]) {
  test('deadline ' + days + ' days from today is ' + kind, async ({ page }) => {
    await createTask(page, 'Due test');
    const date = await page.evaluate(offset => {
      const now = new Date();
      return new Date(Date.UTC(now.getFullYear(), now.getMonth(), now.getDate() + offset)).toISOString().slice(0,10);
    }, days);
    await page.locator('#task-deadline').fill(date);
    await page.locator('#save-button').click();
    const badge = page.locator('.task-row .task-badge', {hasText:/^Due /});
    await expect(badge).toBeVisible();
    if (kind === 'normal') await expect(badge).not.toHaveClass(/overdue|due-soon/);
    else await expect(badge).toHaveClass(new RegExp(kind));
  });
}

for (const [view, visible] of Object.entries({
  all:true, ready:true, starred:false, attention:false, actnow:false,
  waiting:false, completed:false, trash:false
})) {
  test('ordinary task visibility and active navigation in ' + view, async ({ page }) => {
    await createTask(page, 'Plain task');
    const nav = page.locator('[data-task-view="' + view + '"]');
    await nav.click();
    await expect(nav).toHaveAttribute('aria-current','page');
    await expect(page.locator('.task-row')).toHaveCount(visible ? 1 : 0);
    await page.locator('[data-task-view="active"]').click();
    await expect(page.locator('.task-row')).toContainText('Plain task');
  });
}

for (const destination of ['new list scope', 'new view', 'new task']) {
  test('cancel keeps a draft before changing to ' + destination, async ({ page }) => {
    await createTask(page, 'Before');
    await page.locator('#task-title').fill('Draft');
    if (destination === 'new list scope') await page.locator('#task-list-switcher').selectOption({label:'All lists'});
    if (destination === 'new view') await page.locator('[data-task-view="completed"]').click();
    if (destination === 'new task') await page.locator('#new-task-button').click();
    await page.locator('#unsaved-cancel-button').click();
    await expect(page.locator('#task-title')).toHaveValue('Draft');
    await expect(page.locator('#task-list-title')).toHaveText('Active');
    await expect(page.locator('#task-list-switcher option:checked')).toHaveText('Default list');
  });
}

test('undo returns a moved task to its original list', async ({ page }) => {
  await createTask(page, 'Move back');
  await page.locator('#manage-task-lists-button').click();
  await page.locator('#task-list-new-button').click();
  await page.locator('#task-list-detail-name').fill('Destination');
  await page.locator('#task-list-detail-save').click();
  await expect(page.locator('.task-list-manager-select', {hasText:'Destination'})).toBeVisible();
  await page.locator('#task-lists-close-button').click();
  await page.locator('.task-row-more').click();
  await page.locator('[data-task-action="move-list"]').click();
  await page.locator('#task-list-move-confirm').click();
  await expect(page.locator('#task-undo-message')).toContainText('Destination');
  await page.locator('#task-undo-button').click();
  await expect(page.locator('#task-undo-toast')).toBeHidden();
  await page.locator('#task-list-switcher').selectOption({label:'Default list'});
  await expect(page.locator('.task-row')).toContainText('Move back');
});
