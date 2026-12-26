const { expect } = require('@playwright/test');
const { randomUUID } = require('node:crypto');

async function ensureSignedIn(page) {
  // Register once per test so reruns and UI mode never share tasks or preferences.
  const response = await page.request.post('/api/auth/register', {
    data: { email: `test-${randomUUID()}@example.com`, password: 'Password123!', displayName: 'Playwright' }
  });
  await expect(response).toBeOK();
  await page.goto('/');
  await page.locator('#first-run-skip-button').click();
  await expect(page.locator('#first-run-overlay')).toBeHidden();
}

async function waitForEditorReady(page, expectedMode) {
  await page.waitForFunction((mode) => {
    try {
      // The title and mode can change before the selected task's body is loaded.
      if (document.querySelector('#task-form[aria-busy="true"]')) return false;
      if (!window.Editor || window.Editor.getMode() !== mode) return false;
      const val = mode === 'markdown' ? window.Editor.getMarkdown() : window.Editor.getHtml();
      return typeof val === 'string';
    } catch {
      return false;
    }
  }, expectedMode, { timeout: 20000 });
}

async function createTask(page, title) {
  await page.click('#new-task-button');
  await page.waitForSelector('#new-task-overlay:not([hidden])');
  await page.fill('#new-task-title-input', title);
  await page.click('#new-task-save-button');
  await page.waitForSelector('#new-task-overlay', { state: 'hidden' });
  await page.waitForFunction(
    (t) => document.getElementById('task-title')?.value === t,
    title,
    { timeout: 15000 }
  );
  const mode = await page.evaluate(() => window.Editor.getMode());
  await waitForEditorReady(page, mode);
}

async function openTaskExport(page) {
  await page.locator('#shell-data').click();
  await page.getByRole('button', { name: 'Export tasks', exact: true }).click();
}

module.exports = { createTask, ensureSignedIn, openTaskExport, waitForEditorReady };
