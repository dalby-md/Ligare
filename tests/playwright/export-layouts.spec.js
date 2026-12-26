const { test, expect } = require('@playwright/test');
const { readFile } = require('node:fs/promises');
const { ensureSignedIn, createTask, openTaskExport, waitForEditorReady } = require('./helpers');

test.beforeEach(async ({ page }) => {
  await ensureSignedIn(page);
  await createTask(page, 'Alpha');
  await createTask(page, 'Zulu');
  await openTaskExport(page);
  await expect(page.locator('#task-export-preset')).toBeEnabled();
});

async function choose(page, label) {
  await page.locator('#task-export-preset').selectOption({ label });
}

async function submitName(page, name) {
  await page.locator('#layout-name').fill(name);
  await page.locator('#layout-submit').click();
}

async function saveCopy(page, name) {
  await page.locator('#layout-copy').click();
  await submitName(page, name);
  await expect(page.locator('#task-export-preset option:checked')).toHaveText(name);
}

async function reopen(page) {
  await page.locator('#task-export-cancel-button').click();
  await openTaskExport(page);
  await expect(page.locator('#task-export-preset')).toBeEnabled();
}

test('built-ins are read-only and switching or cancelling does not change saved columns', async ({page}) => {
  const summary = page.locator('#task-export-included-fields');
  const original = await summary.textContent();
  await choose(page, 'Essential columns');
  await page.getByRole('button', {name:'Edit layout'}).click();
  await page.getByRole('button', {name:'Remove Status from layout'}).click();
  await expect(page.locator('#layout-save')).toBeHidden();
  await expect(page.locator('#layout-copy')).toBeEnabled();
  await page.locator('#layout-discard').click();
  await expect(page.locator('#task-export-preview-table th')).toHaveText(['Title','Status','Deadline']);
  await reopen(page);
  await expect(page.locator('#task-export-preset option:checked')).toHaveText('My default layout');
  await expect(summary).toHaveText(original);
});

test('save as new keeps task selection and persists columns and sorting across reload', async ({page}) => {
  await page.locator('#task-export-picker').getByLabel('Alpha').uncheck();
  await choose(page, 'Essential columns');
  await page.locator('#task-export-customize').click();
  await page.getByRole('button', {name:'Move Deadline up'}).click();
  await page.getByRole('button', {name:'Sort by column order'}).click();
  await page.getByLabel('Sort direction for Title').selectOption('DESC');
  await saveCopy(page, 'Weekly review');
  await expect(page.locator('#task-export-preview-table tbody tr')).toHaveCount(1);
  await page.locator('#task-export-cancel-button').click();
  const mode = await page.evaluate(() => window.Editor.getMode());
  await page.reload();
  await waitForEditorReady(page, mode);
  await expect(page.locator('.task-row')).toHaveCount(2);
  await openTaskExport(page);
  await expect(page.locator('#task-export-preset option:checked')).toHaveText('Weekly review');
  await expect(page.locator('#task-export-current-count')).toHaveText('2');
  await page.locator('#task-export-customize').click();
  await expect(page.getByLabel('Sort direction for Title')).toHaveValue('DESC');
  await expect(page.locator('#task-export-preview-table th')).toHaveText(['Title','Deadline','Status']);
  const pending = page.waitForEvent('download');
  await page.locator('#task-export-confirm-button').click();
  const markdown = await readFile(await (await pending).path(), 'utf8');
  expect(markdown).toContain('| Title | Deadline | Status |');
  expect(markdown).toMatch(/Zulu[\s\S]*Alpha/);
  expect(markdown).not.toContain('Export recipe');
});

test('new layout, explicit save, discard and cancel have distinct effects', async ({page}) => {
  await choose(page,'New layout…');
  await expect(page.locator('#task-export-preview-table th')).toHaveText(['Title']);
  await page.getByRole('button',{name:'Add ID to layout',exact:true}).click();
  await page.locator('#layout-save').click();
  await submitName(page,'Daily');
  await expect(page.locator('#task-export-preset option:checked')).toHaveText('Daily');
  await page.getByRole('button',{name:'Move ID up'}).click();
  await page.locator('#layout-save').click();
  await expect(page.locator('#layout-save')).toBeDisabled();
  await expect(page.locator('#task-export-preset')).toBeEnabled();
  await page.getByRole('button',{name:'Remove ID from layout'}).click();
  await choose(page,'All columns');
  await page.locator('#confirmation-cancel-button').click();
  await expect(page.locator('#task-export-preview-table th')).toHaveText(['Title']);
  await page.locator('#layout-discard').click();
  await expect(page.locator('#task-export-preview-table th')).toHaveText(['ID','Title']);
  await page.getByRole('button',{name:'Remove Title from layout'}).click();
  await reopen(page);
  await expect(page.locator('#task-export-included-fields')).toContainText('ID, Title');
});

test('manage layouts validates names, renames, confirms deletion and restores focus', async ({page}) => {
  await page.locator('#task-export-customize').click();
  await saveCopy(page, 'Planning');
  await choose(page, 'Manage layouts…');
  await submitName(page, '   ');
  await expect(page.locator('#layout-error')).toContainText('name');
  await submitName(page, '  MY DEFAULT LAYOUT ');
  await expect(page.locator('#layout-error')).toContainText('already exists');
  await submitName(page, 'Reports <Q1>');
  await expect(page.locator('#task-export-preset option:checked')).toHaveText('Reports <Q1>');
  await choose(page,'Manage layouts…');
  await page.locator('#layout-delete').click();
  await page.keyboard.press('Escape');
  await expect(page.locator('#export-layout-overlay')).toBeVisible();
  await page.locator('#layout-delete').click();
  await page.locator('#confirmation-confirm-button').click();
  await expect(page.locator('#task-export-preset')).toBeFocused();
  await reopen(page);
  await expect(page.locator('#task-export-preset option:checked')).toHaveText('My default layout');
  await expect(page.locator('#task-export-preset')).not.toContainText('Reports');
});

test('HTML uses one-off edits and remembers the source layout without saving edits', async ({page}) => {
  await page.evaluate(() => {
    navigator.clipboard.write = async ([item]) => { window.copied = await (await item.getType('text/html')).text(); };
  });
  await choose(page, 'Essential columns');
  await page.locator('#task-export-customize').click();
  await page.getByRole('button',{name:'Remove Status from layout'}).click();
  await page.locator('#task-export-copy-html-button').click();
  await expect(page.locator('#task-export-overlay')).toBeHidden();
  expect(await page.evaluate(() => window.copied)).not.toContain('Status</th>');
  await openTaskExport(page);
  await expect(page.locator('#task-export-preset option:checked')).toHaveText('Essential columns');
  await expect(page.locator('#task-export-included-fields')).toContainText('Title, Status, Deadline');
});

test('layouts follow the user into another workspace without carrying tasks', async ({page}) => {
  await page.locator('#task-export-customize').click();
  await saveCopy(page,'Across workspaces');
  await page.locator('#task-export-cancel-button').click();
  await page.getByRole('button',{name:'New workspace'}).click();
  await page.locator('#ws-create-name').fill('Second');
  await page.getByRole('button',{name:'Create workspace'}).click();
  await page.locator('#first-run-skip-button').click();
  await openTaskExport(page);
  await expect(page.locator('#task-export-preset option:checked')).toHaveText('Across workspaces');
  await expect(page.locator('#task-export-current-count')).toHaveText('0');
  await expect(page.locator('#task-export-confirm-button')).toBeDisabled();
});
