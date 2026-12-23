const { test, expect } = require('@playwright/test');

async function ensureSignedIn(page) {
  await page.goto('/login.html');
  const me = await page.evaluate(async () => {
    const res = await fetch('/api/auth/me', { credentials: 'same-origin' });
    return res.json();
  });

  if (!me.authenticated) {
    const email = 'playwright-editor@example.com';
    const password = 'Password123!';
    const regStatus = await page.evaluate(async ({ email, password }) => {
      const r = await fetch('/api/auth/register', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        credentials: 'same-origin',
        body: JSON.stringify({ email, password, displayName: 'Playwright Editor' })
      });
      if (r.ok) return r.status;
      const l = await fetch('/api/auth/login', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        credentials: 'same-origin',
        body: JSON.stringify({ email, password })
      });
      return l.status;
    }, { email, password });
    expect(regStatus).toBe(200);
  }

  await page.goto('/');
  await page.waitForSelector('#new-task-button');
  // Wait for initial database status & task list load so #first-run-overlay (if empty DB) has settled
  await page.waitForFunction(() => {
    const switcher = document.getElementById('task-list-switcher');
    if (!switcher || switcher.options.length === 0) return false;
    const hasRows = document.querySelectorAll('#task-list .task-row').length > 0;
    const firstRunVisible = !document.getElementById('first-run-overlay')?.hidden;
    return hasRows || firstRunVisible;
  }, { timeout: 15000 });

  const skipBtn = page.locator('#first-run-skip-button');
  if (await skipBtn.isVisible().catch(() => false)) {
    await skipBtn.click();
    await page.waitForSelector('#first-run-overlay', { state: 'hidden' });
  }
}

async function waitForEditorReady(page, expectedMode) {
  await page.waitForFunction((mode) => {
    try {
      if (!window.Editor || window.Editor.getMode() !== mode) return false;
      const val = mode === 'markdown' ? window.Editor.getMarkdown() : window.Editor.getHtml();
      return typeof val === 'string';
    } catch {
      return false;
    }
  }, expectedMode, { timeout: 20000 });
}

async function switchEditorMode(page, targetModeCode) {
  const expectedMode = targetModeCode === 'MARKDOWN' ? 'markdown' : 'html';
  await page.click('#settings-button');
  await page.waitForSelector('#settings-overlay:not([hidden])');
  await page.click(`[data-preference-select="editor-mode"] [data-value="${targetModeCode}"]`);
  await page.click('#settings-close-button');
  await waitForEditorReady(page, expectedMode);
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

async function openTaskByTitle(page, title, expectedMode) {
  const row = page.locator('#task-list .task-row', { hasText: title }).first();
  await row.click();
  await page.waitForFunction(
    (t) => document.getElementById('task-title')?.value === t,
    title,
    { timeout: 15000 }
  );
  await waitForEditorReady(page, expectedMode);
}

test.describe('Editor content integrity across HTML and Markdown switches', () => {
  test.beforeEach(async ({ page }) => {
    await ensureSignedIn(page);
  });

  test('HTML -> Markdown -> HTML -> Markdown round-trip preserves rich formatting and Danish characters', async ({ page }) => {
    await createTask(page, 'Roundtrip Rich Content');
    await switchEditorMode(page, 'HTML');

    const richHtml = [
      '<h2>Overskrift æøåÆØÅ</h2>',
      '<p>Normal <strong>bold</strong> <em>italic</em> <code>inline_code</code> and <a href="https://example.com/a?b=1&amp;c=2">a link</a>.</p>',
      '<ul><li>Item 1</li><li>Item 2</li></ul>',
      '<ol><li>First</li><li>Second</li></ol>',
      '<blockquote><p>Quoted text &amp; symbols &lt;tag&gt;</p></blockquote>',
      '<pre><code>const x = 1 &lt; 2 &amp;&amp; 3 &gt; 1;\nconsole.log("hello");</code></pre>'
    ].join('');

    await page.evaluate((html) => window.Editor.load(html), richHtml);

    await switchEditorMode(page, 'MARKDOWN');
    const md1 = await page.evaluate(() => window.Editor.getMarkdown());
    expect(md1).toContain('## Overskrift æøåÆØÅ');
    expect(md1).toContain('**bold**');
    expect(md1).toContain('*italic*');
    expect(md1).toContain('`inline_code`');
    expect(md1).toContain('[a link](https://example.com/a?b=1&c=2)');
    expect(md1).toContain('Item 1');
    expect(md1).toContain('First');
    expect(md1).toContain('const x = 1 < 2 && 3 > 1;');

    await switchEditorMode(page, 'HTML');
    const htmlBack = await page.evaluate(() => window.Editor.getHtml());
    expect(htmlBack).toContain('<h2>');
    expect(htmlBack).toContain('<strong>bold</strong>');
    expect(htmlBack).toContain('<em>italic</em>');
    expect(htmlBack).toContain('https://example.com/a?b=1&amp;c=2');
    expect(htmlBack).toContain('&lt;tag&gt;');
    expect(htmlBack).toContain('<pre><code>');

    await switchEditorMode(page, 'MARKDOWN');
    const md2 = await page.evaluate(() => window.Editor.getMarkdown());
    expect(md2).toBe(md1);
  });

  test('Tables survive HTML -> Markdown -> WYSIWYG tab -> Markdown tab -> HTML', async ({ page }) => {
    await createTask(page, 'Table Roundtrip');
    await switchEditorMode(page, 'HTML');

    const tableHtml = '<table><thead><tr><th>Name</th><th>Status</th></tr></thead><tbody><tr><td>Task A</td><td>Active</td></tr></tbody></table>';
    await page.evaluate((html) => window.Editor.load(html), tableHtml);

    await switchEditorMode(page, 'MARKDOWN');
    const mdBeforeTab = await page.evaluate(() => window.Editor.getMarkdown());
    expect(mdBeforeTab).toContain('| Name | Status |');
    expect(mdBeforeTab).toContain('| Task A | Active |');

    // Switch TOAST UI internal Markdown <-> WYSIWYG tabs
    await page.locator('#editor-host button', { hasText: /^WYSIWYG$/ }).click();
    await page.waitForTimeout(250);
    await page.locator('#editor-host button', { hasText: /^Markdown$/ }).click();
    await page.waitForTimeout(250);

    const mdAfterTab = await page.evaluate(() => window.Editor.getMarkdown());
    expect(mdAfterTab).toBe(mdBeforeTab);

    await switchEditorMode(page, 'HTML');
    const htmlBack = await page.evaluate(() => window.Editor.getHtml());
    expect(htmlBack).toContain('<table>');
    expect(htmlBack).toContain('<th>Name</th>');
    expect(htmlBack).toContain('<td>Task A</td>');
  });

  test('Reopening a Markdown-saved task while in HTML mode renders proper HTML without corruption', async ({ page }) => {
    await createTask(page, 'Saved Markdown Task');
    await switchEditorMode(page, 'MARKDOWN');

    const markdown = [
      '## Project Notes',
      '',
      'Summary with **bold** and `code` and <tag> escaped: \\<tag>.',
      '',
      '* Bullet one',
      '* Bullet two'
    ].join('\n');

    await page.evaluate((md) => window.Editor.load(md), markdown);
    await page.click('#save-button');
    await expect(page.locator('#save-status')).toHaveText(/Saved|Loaded/);

    // Create a second task, switch preference to HTML, and reopen the Markdown-saved task
    await createTask(page, 'Other Task For Mode Switch');
    await switchEditorMode(page, 'HTML');

    await openTaskByTitle(page, 'Saved Markdown Task', 'html');
    const html = await page.evaluate(() => window.Editor.getHtml());

    expect(html).toContain('<h2>Project Notes</h2>');
    expect(html).toContain('<strong>bold</strong>');
    expect(html).toContain('Bullet one');
    expect(html).toContain('&lt;tag&gt;');
    expect(html).not.toContain('## Project Notes');
    expect(html).not.toContain('**bold**');
    await expect(page.locator('#save-status')).toHaveText('Loaded');
  });

  test('Reopening an HTML-saved task while in Markdown mode converts cleanly', async ({ page }) => {
    await createTask(page, 'Saved Html Task');
    await switchEditorMode(page, 'HTML');

    await page.evaluate(() => {
      window.Editor.load('<h3>Plan</h3><p>Check <strong>deployment</strong> steps.</p><ul><li>Build</li><li>Test</li></ul>');
    });
    await page.click('#save-button');
    await expect(page.locator('#save-status')).toHaveText(/Saved|Loaded/);

    await createTask(page, 'Other Task For Html Switch');
    await switchEditorMode(page, 'MARKDOWN');

    await openTaskByTitle(page, 'Saved Html Task', 'markdown');
    const md = await page.evaluate(() => window.Editor.getMarkdown());

    expect(md).toContain('### Plan');
    expect(md).toContain('**deployment**');
    expect(md).toContain('* Build');
    expect(md).toContain('* Test');
    await expect(page.locator('#save-status')).toHaveText('Loaded');
  });

  test('Unsaved edits survive HTML -> Markdown switch and persist after save and reload', async ({ page }) => {
    await createTask(page, 'Unsaved Switch Persistence');
    await switchEditorMode(page, 'HTML');

    const tinyBody = page.frameLocator('iframe.tox-edit-area__iframe').locator('body');
    await tinyBody.click();
    await page.keyboard.type('Draft content with important note.');
    await expect(page.locator('#save-status')).toHaveText('Unsaved changes');

    await switchEditorMode(page, 'MARKDOWN');
    await expect(page.locator('#save-status')).toHaveText('Unsaved changes');
    const md = await page.evaluate(() => window.Editor.getMarkdown());
    expect(md).toContain('Draft content with important note.');

    await page.click('#save-button');
    await expect(page.locator('#save-status')).toHaveText(/Saved|Loaded/);

    await page.reload();
    await page.waitForSelector('#task-list .task-row');
    await openTaskByTitle(page, 'Unsaved Switch Persistence', 'markdown');
    const reloadedMd = await page.evaluate(() => window.Editor.getMarkdown());
    expect(reloadedMd).toContain('Draft content with important note.');
  });

  test('Empty body stays empty across HTML <-> Markdown switches', async ({ page }) => {
    await createTask(page, 'Empty Body Check');
    await switchEditorMode(page, 'HTML');
    await page.evaluate(() => window.Editor.load(''));

    await switchEditorMode(page, 'MARKDOWN');
    expect(await page.evaluate(() => window.Editor.getMarkdown())).toBe('');

    await switchEditorMode(page, 'HTML');
    expect(await page.evaluate(() => window.Editor.getHtml())).toBe('');
  });
});
