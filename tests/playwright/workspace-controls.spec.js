const { test, expect } = require('@playwright/test');
const { ensureSignedIn, createTask } = require('./helpers');

test.beforeEach(async ({ page }) => ensureSignedIn(page));

async function openAction(page, group, name) {
  if (group) await page.locator('#shell-' + group).click();
  await page.getByRole('button', { name, exact: true }).click();
}

async function newWorkspace(page) {
  await openAction(page, null, 'New workspace');
  await page.locator('#ws-create-name').fill('Review team');
  await page.getByRole('button', {name:'Create workspace'}).click();
  await expect(page.locator('#okf-workspace-select option:checked')).toContainText('Review team');
  await page.locator('#first-run-skip-button').click();
}

for (const [action, group, input, submit] of [
  ['New workspace',null,'ws-create-name','Create workspace'],
  ['Invite',null,'ws-invite-email','Create invite link'],
  ['MCP Tokens','account','mcp-token-name','Generate token']
]) {
  test(action + ' focuses its input and returns to the opening control', async ({page}) => {
    await openAction(page, group, action);
    await expect(page.locator('#' + input)).toBeFocused();
    await page.keyboard.press('Escape');
    const trigger = group ? page.locator('#shell-' + group) : page.getByRole('button', {name:action, exact:true});
    await expect(trigger).toBeFocused();
    await expect(page.locator('#web-shell-modal-overlay')).toBeHidden();
  });

  test(action + ' rejects empty input and stays open', async ({page}) => {
    await openAction(page, group, action);
    await page.getByRole('button', {name:submit}).click();
    await expect(page.locator('#web-shell-modal-overlay .web-shell-modal-error')).toBeVisible();
    await expect(page.locator('#' + input)).toBeFocused();
    await expect(page.getByRole('button', {name:submit})).toBeEnabled();
  });
}

for (const [role, description] of [['Owner','manage workspace access'],['Viewer','read tasks'],['Editor','edit tasks']]) {
  test('invite identifies the destination and ' + role + ' permissions', async ({page}) => {
    await openAction(page, null, 'Invite');
    await expect(page.locator('#web-shell-modal-title')).toContainText("Playwright's Workspace");
    await page.locator('#ws-invite-role').selectOption(role);
    await expect(page.locator('#ws-invite-access')).toContainText(description);
  });
}

test('invalid email cannot create an invitation', async ({page}) => {
  await openAction(page, null, 'Invite');
  await page.locator('#ws-invite-email').fill('not an email');
  await page.getByRole('button', {name:'Create invite link'}).click();
  await expect(page.locator('#web-shell-modal-overlay .web-shell-modal-error')).toContainText('valid email');
  await expect(page.locator('#ws-invite-link')).toHaveCount(0);
});

test('workspace switch cancelled with a draft restores the selector', async ({page}) => {
  const selector = page.locator('#okf-workspace-select');
  const personal = await selector.inputValue();
  await newWorkspace(page);
  await createTask(page, 'Original');
  await page.locator('#task-title').fill('Still here');
  await selector.selectOption(personal);
  await page.locator('#unsaved-cancel-button').click();
  await expect(selector.locator('option:checked')).toContainText('Review team');
  await expect(selector).toBeEnabled();
  await expect(page.locator('#task-title')).toHaveValue('Still here');
});

test('rejected switch keeps the active workspace and reports the failure', async ({page}) => {
  const selector = page.locator('#okf-workspace-select');
  const personal = await selector.inputValue();
  await newWorkspace(page);
  await page.route('**/api/workspaces/*/select', route => route.fulfill({status:403}));
  await selector.selectOption(personal);
  await expect(page.locator('#save-status')).toContainText('Could not switch');
  await expect(selector.locator('option:checked')).toContainText('Review team');
  await expect(selector).toBeEnabled();
});

test('sign out failure keeps the workspace available', async ({page}) => {
  await page.route('**/api/auth/logout', route => route.fulfill({status:503}));
  await openAction(page, 'account', 'Sign out');
  await expect(page.locator('#save-status')).toContainText('Could not sign out');
  await expect(page.locator('#new-task-button')).toBeEnabled();
});

test('Alt+W focuses the persistent workspace switcher', async ({page}) => {
  await page.keyboard.press('Alt+w');
  await expect(page.locator('#okf-workspace-select')).toBeFocused();
});

for (const width of [390, 768, 1280]) {
  test('workspace controls and menus fit at ' + width + 'px', async ({page}) => {
    await page.setViewportSize({width,height:800});
    const bar = page.locator('#okf-web-shell-bar');
    expect(await bar.evaluate(el => el.scrollWidth <= el.clientWidth)).toBeTruthy();
    for (const name of ['New workspace', 'Invite']) {
      const button = bar.getByRole('button', { name, exact: true });
      await expect(button).toBeInViewport();
      expect(await button.evaluate(el => el.scrollWidth <= el.clientWidth)).toBeTruthy();
    }
    for (const id of ['data','account']) {
      await page.locator('#shell-' + id).click();
      const bounds = await page.locator('#shell-' + id + '-panel').boundingBox();
      expect(bounds.x).toBeGreaterThanOrEqual(0);
      expect(bounds.x + bounds.width).toBeLessThanOrEqual(width);
    }
  });
}

for (const action of ['Export JSON','Export tasks']) {
  test(action + ' remembers exclusions when switching status filters', async ({page}) => {
    await createTask(page, 'Keep this');
    await createTask(page, 'Exclude this');
    await openAction(page, 'data', action);
    const dialog = page.getByRole('dialog');
    await dialog.getByLabel('Exclude this').uncheck();
    const status = dialog.getByRole('group', {name:'Status'});
    for (const label of action === 'Export JSON' ? ['All','Only active'] : ['Only active','All']) {
      await status.getByRole('button',{name:label,exact:true}).click();
      await expect(dialog.getByLabel('Exclude this')).not.toBeChecked();
      await expect(dialog.getByLabel('Keep this')).toBeChecked();
    }
  });
}

test('field reordering and removal update the live preview', async ({page}) => {
  await createTask(page, 'Field order');
  await openAction(page, 'data', 'Export tasks');
  await page.locator('#task-export-preset').selectOption('brief');
  await page.locator('#task-export-customize').click();
  const headers = page.locator('#task-export-preview-table th');
  await expect(headers).toHaveText(['Title','Status','Deadline']);
  await page.getByRole('button',{name:'Move Deadline up'}).click();
  await expect(headers).toHaveText(['Title','Deadline','Status']);
  await page.getByRole('button',{name:'Remove Status from export recipe'}).click();
  await expect(headers).toHaveText(['Title','Deadline']);
});
