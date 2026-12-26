const { test, expect } = require('@playwright/test');
const { randomUUID } = require('node:crypto');
const { readFile, unlink, utimes, writeFile } = require('node:fs/promises');
const path = require('node:path');

test('ordinary navigation picks up updated login HTML and CSS at the same URLs', async ({ page }, testInfo) => {
  // Playwright routing disables the browser cache. Serve copies from the test publish directory instead.
  const root = testInfo.config.metadata.publishedWebRoot;
  const name = 'login-' + randomUUID();
  const htmlFile = path.join(root, name + '.html');
  const cssFile = path.join(root, name + '.css');
  const login = await readFile(path.join(root, 'login.html'), 'utf8');
  const html = login.replace('/css/login.css', '/' + name + '.css');
  const url = '/' + name + '.html';
  const yesterday = new Date(Date.now() - 86400000);
  try {
    await writeFile(htmlFile, html);
    await writeFile(cssFile, 'h1 { color: red !important }');
    // Let browsers that use heuristic freshness treat the old files as cacheable.
    await utimes(htmlFile, yesterday, yesterday);
    await utimes(cssFile, yesterday, yesterday);
    await page.goto(url);
    const heading = page.locator('h1');
    await expect(heading).toHaveText('Ligare');
    await expect(heading).toHaveCSS('color', 'rgb(255, 0, 0)');

    await page.goto('about:blank');
    await writeFile(htmlFile, html.replace('<h1>Ligare</h1>', '<h1>Ligare updated</h1>'));
    await writeFile(cssFile, 'h1 { color: blue !important }');
    await page.goto(url);
    await expect(heading).toHaveText('Ligare updated');
    await expect(heading).toHaveCSS('color', 'rgb(0, 0, 255)');
  } finally {
    await Promise.all([unlink(htmlFile), unlink(cssFile)]);
  }
});

// Vary deployment settings independently of which test registered the first user.
async function openAccountPage(page, settings, query = '') {
  await page.route('**/api/auth/config', route => route.fulfill({
    json: {
      hasAnyUsers: true,
      enableLocalLogin: true,
      registrationMode: 'Open',
      showExternalAuthInfo: true,
      ...settings
    }
  }));
  await page.goto('/login.html' + query);
}

test('sign-in and registration use the saved workspace theme and preserve the invitation', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('ligare-color-scheme', 'DARK'));
  await openAccountPage(page, { registrationMode: 'InviteOnly' }, '?invite=test-invite');
  const modes = page.getByRole('group', { name: 'Account access' });
  const invite = page.getByLabel('Invite code');
  await expect(invite).toHaveValue('test-invite');
  await expect(page.locator('html')).toHaveCSS('color-scheme', 'dark');
  const accent = await page.locator('html').evaluate(root => getComputedStyle(root).getPropertyValue('--theme-accent'));
  expect(accent.trim()).toBeTruthy();
  await expect(page.locator('#submitBtn')).toHaveCSS('background-color',
    await modes.getByRole('button', { pressed: true }).evaluate(button => getComputedStyle(button).backgroundColor));

  await modes.getByRole('button', { name: 'Sign in' }).click();
  await expect(page).toHaveTitle('Sign in — Ligare');
  await expect(invite).toBeHidden();
  await expect(page.locator('#password')).toHaveAttribute('autocomplete', 'current-password');
  await modes.getByRole('button', { name: 'Create account' }).click();
  await expect(page).toHaveTitle('Create account — Ligare');
  await expect(invite).toBeVisible();
  await expect(invite).toHaveValue('test-invite');
  await expect(page.locator('#password')).toHaveAttribute('autocomplete', 'new-password');
});

test('first-run setup fits a phone with an expanded guide and catches password mismatch', async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 640 });
  await openAccountPage(page, { hasAnyUsers: false });
  await expect(page.getByRole('heading', { name: 'Set up Ligare' })).toBeVisible();
  await expect(page.locator('#modeTabs')).toBeHidden();
  await page.getByLabel('Email', { exact: true }).fill('setup@example.test');
  await page.locator('#password').fill('Example123!');
  await page.locator('#confirmPassword').fill('Example456!');
  await page.getByRole('button', { name: 'Show password', exact: true }).click();
  await expect(page.locator('#password')).toHaveAttribute('type', 'text');
  await page.getByRole('button', { name: 'Create admin account' }).click();
  await expect(page.getByRole('alert')).toHaveText('Passwords do not match.');
  await expect(page.locator('#confirmPassword')).toBeFocused();
  await page.locator('#dbInfo summary').click();
  await expect(page.locator('#dbInfo pre')).toBeVisible();
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(360);
  const form = await page.locator('#authForm').boundingBox();
  const guides = await page.locator('#ssoSection').boundingBox();
  expect(guides.y).toBeGreaterThanOrEqual(form.y + form.height);
});

test('external-only sign-in shows enabled providers without local fields or setup prompts', async ({ page }) => {
  await openAccountPage(page, {
    enableLocalLogin: false, googleEnabled: true, entraIdEnabled: true, showExternalAuthInfo: false
  });
  await expect(page.getByRole('button', { name: 'Continue with Google' })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Continue with Microsoft Entra ID' })).toBeVisible();
  await expect(page.locator('#authForm')).toBeHidden();
  await expect(page.locator('#modeTabs')).toBeHidden();
  await expect(page.locator('#setupHeading')).toBeHidden();
  await expect(page.locator('details:visible')).toHaveCount(0);
});

test('demo mode login shows DEMO ONLY notice, disabled local/Entra buttons, and preview note at bottom', async ({ page }) => {
  await openAccountPage(page, {
    hasAnyUsers: true,
    enableLocalLogin: false,
    googleEnabled: true,
    entraIdEnabled: false,
    showExternalAuthInfo: true,
    demoMode: true,
    demoRetentionDays: 10
  });
  const demoNotice = page.locator('#demoNotice');
  await expect(demoNotice).toBeVisible();
  await expect(demoNotice).toContainText('DEMO ONLY !!');
  await expect(demoNotice).toContainText('deleted at any time');
  await expect(demoNotice).toContainText('10 days after creation at the latest');

  const previewNote = page.locator('#demoPreviewNote');
  await expect(previewNote).toBeVisible();
  await expect(previewNote).toContainText('Local accounts and Microsoft Entra ID are shown above for preview');
  const ssoBox = await page.locator('#ssoSection').boundingBox();
  const noteBox = await previewNote.boundingBox();
  expect(noteBox.y).toBeGreaterThanOrEqual(ssoBox.y + ssoBox.height - 1);

  await expect(page.getByRole('button', { name: 'Continue with Google' })).toBeEnabled();
  await expect(page.getByRole('button', { name: 'Continue with Microsoft Entra ID (disabled in demo mode)' })).toBeDisabled();
  await expect(page.getByRole('button', { name: 'Continue with local accounts (disabled in demo mode)' })).toBeDisabled();
  await expect(page.locator('#authForm')).toBeHidden();
  await expect(page.locator('#modeTabs')).toBeHidden();
  await expect(page.locator('#dbInfo')).toBeHidden();
  await expect(page.locator('#googleInfo')).toBeHidden();
  await expect(page.locator('#entraInfo')).toBeHidden();
});

test('login banner renders when configured and stays hidden when empty', async ({ page }) => {
  await openAccountPage(page, { loginBanner: 'Scheduled maintenance at 22:00 UTC' });
  await expect(page.locator('#loginBanner')).toBeVisible();
  await expect(page.locator('#loginBanner')).toHaveText('Scheduled maintenance at 22:00 UTC');

  await page.unroute('**/api/auth/config');
  await openAccountPage(page, { loginBanner: '' });
  await expect(page.locator('#loginBanner')).toBeHidden();
});
