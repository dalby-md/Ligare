const { test, expect } = require('@playwright/test');
const { readFile } = require('node:fs/promises');
const { ensureSignedIn, createTask, openTaskExport } = require('./helpers');

test.beforeEach(async ({ page }) => ensureSignedIn(page));

async function openReport(page) {
  await openTaskExport(page);
  const dialog = page.locator('#task-export-overlay');
  await expect(dialog.locator('.import-tree')).toBeVisible();
  return dialog;
}

async function markdown(page) {
  const pending = page.waitForEvent('download');
  await page.locator('#task-export-confirm-button').click();
  return readFile(await (await pending).path(), 'utf8');
}

for (const name of ['account', 'data']) {
  test(name + ' disclosure supports keyboard navigation and Escape', async ({ page }) => {
    const trigger = page.locator('#shell-' + name);
    await trigger.press('Enter');
    await expect(trigger).toHaveAttribute('aria-expanded', 'true');
    await page.keyboard.press('Tab');
    await expect(page.locator('#shell-' + name + '-panel button').first()).toBeFocused();
    await page.keyboard.press('Escape');
    await expect(trigger).toBeFocused();
    await expect(trigger).toHaveAttribute('aria-expanded', 'false');
  });
}

test('workspace switcher tabs directly to New workspace and Invite', async ({page}) => {
  await page.locator('#okf-workspace-select').focus();
  for (const name of ['New workspace', 'Invite']) {
    await page.keyboard.press('Tab');
    await expect(page.getByRole('button', { name, exact: true })).toBeFocused();
  }
});

test('menus close on focus leaving and opening another menu', async ({ page }) => {
  await page.locator('#shell-account').click();
  await page.locator('#shell-data').click();
  await expect(page.locator('#shell-account-panel')).toBeHidden();
  await page.locator('#task-search').focus();
  await expect(page.locator('#shell-data-panel')).toBeHidden();
});

for (const [group, action] of [[null, 'New workspace'], ['account', 'Sign out'], ['data', 'Import JSON']]) {
  test('cancel protects a draft before ' + action, async ({ page }) => {
    await createTask(page, 'Saved');
    await page.locator('#task-title').fill('Draft');
    if (group) await page.locator('#shell-' + group).click();
    await page.getByRole('button', { name: action, exact: true }).click();
    await page.locator('#unsaved-cancel-button').click();
    await expect(page.locator('#task-title')).toHaveValue('Draft');
    await expect(page.locator('#web-shell-modal-overlay')).toBeHidden();
  });
}

test('report starts with search results, can include other tasks and filters finished work', async ({ page }) => {
  await createTask(page, 'Finished');
  await page.locator('#complete-button').click();
  await expect(page.locator('#task-undo-button')).toBeVisible();
  await createTask(page, 'Private');
  await createTask(page, 'Review');
  await page.locator('#task-search').fill('Review');
  await expect(page.locator('.task-row')).toHaveCount(1);
  const dialog = await openReport(page);
  const rows = dialog.locator('.import-tree-task');
  await expect(rows).toHaveText(['Review']);
  await dialog.getByRole('group', {name:'Scope'}).getByText('All', {exact:true}).click();
  await expect(rows).toHaveCount(3);
  await dialog.getByText('Only active').click();
  await expect(rows).toHaveCount(2);
  await rows.filter({hasText:'Private'}).locator('input').uncheck();
  await expect(dialog.locator('summary input')).toHaveJSProperty('indeterminate', true);
  await dialog.locator('#task-export-customize').click();
  await expect(dialog.locator('#task-export-preview-table tbody tr')).toHaveCount(1);
  await expect(dialog.locator('#task-export-preview-table')).toContainText('Review');
  const output = await markdown(page);
  expect(output).toContain('Review');
  expect(output).not.toMatch(/Private|Finished/);
});

test('Data is the only report entry point and empty selection disables both outputs', async ({ page }) => {
  await createTask(page, 'Plan');
  await expect(page.locator('.sidebar-header-actions').getByRole('button', { name: /export/i })).toHaveCount(0);
  await openTaskExport(page);
  await page.getByText('Select none', { exact: true }).click();
  await expect(page.locator('#task-export-confirm-button')).toBeDisabled();
  await expect(page.locator('#task-export-copy-html-button')).toBeDisabled();
  await page.locator('#task-export-picker summary input').check();
  await expect(page.locator('#task-export-confirm-button')).toBeEnabled();
  await expect(page.locator('#task-export-copy-html-button')).toBeEnabled();
});

test('HTML clipboard and plain text contain only checked rows', async ({ page }) => {
  await page.evaluate(() => {
    navigator.clipboard.write = async ([item]) => {
      window.copied = await Promise.all(['text/html', 'text/plain'].map(async type => (await item.getType(type)).text()));
    };
  });
  await createTask(page, 'Omitted');
  await createTask(page, 'Report <detail>');
  const dialog = await openReport(page);
  await dialog.getByLabel('Omitted').uncheck();
  await dialog.locator('#task-export-copy-html-button').click();
  await expect(dialog).toBeHidden();
  const [html, text] = await page.evaluate(() => window.copied);
  expect(html).toContain('&lt;detail&gt;');
  expect(text).toContain('Report');
  expect(html + text).not.toContain('Omitted');
});

test('all lists includes a second list while excluding an unchecked list', async ({ page }) => {
  await createTask(page, 'Local only');
  await page.locator('#manage-task-lists-button').click();
  await page.locator('#task-list-new-button').click();
  await page.locator('#task-list-detail-name').fill('Engineering');
  await page.locator('#task-list-detail-save').click();
  await expect(page.locator('.task-list-manager-select', {hasText:'Engineering'})).toBeVisible();
  await page.locator('#task-lists-close-button').click();
  await page.locator('#task-list-switcher').selectOption({label:'Engineering'});
  await createTask(page, 'Fix issue');
  const dialog = await openReport(page);
  await expect(dialog.locator('.import-tree-task')).toHaveCount(1);
  await dialog.getByRole('group', {name:'Scope'}).getByText('All', {exact:true}).click();
  await dialog.getByLabel('Default list', {exact:true}).uncheck();
  const output = await markdown(page);
  expect(output).toContain('Engineering');
  expect(output).toContain('Fix issue');
  expect(output).not.toContain('Local only');
});

test('save before download preserves exclusions', async ({ page }) => {
  await createTask(page, 'Excluded');
  await createTask(page, 'Initial');
  await page.locator('#task-title').fill('Revised');
  const dialog = await openReport(page);
  await dialog.getByLabel('Excluded').uncheck();
  const output = await markdown(page);
  expect(output).toContain('Revised');
  expect(output).not.toContain('Excluded');
});

for (const preset of ['saved', 'brief', 'support', 'full']) {
  test(preset + ' preset keeps the checked subset through customization', async ({ page }) => {
    await createTask(page, 'Omit');
    await createTask(page, 'Include');
    const dialog = await openReport(page);
    await dialog.getByLabel('Omit').uncheck();
    await dialog.locator('#task-export-preset').selectOption(preset);
    await dialog.locator('#task-export-customize').click();
    await expect(dialog.locator('#task-export-preview-table tbody tr')).toHaveCount(1);
    await dialog.locator('#task-export-customize').click();
    await expect(dialog.getByLabel('Omit')).not.toBeChecked();
    const output = await markdown(page);
    expect(output).toContain('Include');
    expect(output).not.toContain('Omit');
  });
}

test('no search matches can expand to all lists', async ({ page }) => {
  await createTask(page, 'Available');
  await page.locator('#task-search').fill('Missing');
  await expect(page.locator('.task-row')).toHaveCount(0);
  const dialog = await openReport(page);
  await expect(dialog.locator('#task-export-confirm-button')).toBeDisabled();
  await dialog.getByRole('group', {name:'Scope'}).getByText('All', {exact:true}).click();
  await expect(dialog.getByLabel('Available')).toBeChecked();
});

test('Trash keeps JSON export available and hides task reports', async ({ page }) => {
  await page.locator('[data-task-view="trash"]').click();
  await expect(page.locator('#task-list-title')).toHaveText('Trash');
  await page.locator('#shell-data').click();
  await expect(page.locator('#shell-export-tasks')).toBeHidden();
  await expect(page.getByRole('button', {name:'Export JSON'})).toBeVisible();
});
