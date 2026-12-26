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
  await expect(invite).toBeHidden();
  await expect(invite).toHaveValue('test-invite');
  await expect(page.locator('#password')).toHaveAttribute('autocomplete', 'new-password');
});

test('pasting an invitation into the open login tab switches to password setup', async ({ page }) => {
  await openAccountPage(page, {});
  await expect(page.locator('#email')).toBeVisible();
  await page.goto('/login.html#invite=first-code');
  await expect(page.locator('#inviteToken')).toHaveValue('first-code');
  await expect(page.locator('#email')).toBeHidden();
  await expect(page.locator('#confirmPassword')).toBeVisible();
  await page.goto('/login.html#invite=second-code');
  await expect(page.locator('#inviteToken')).toHaveValue('second-code');
  await page.goto('/login.html');
  await expect(page.locator('#email')).toBeVisible();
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

test('demo login puts retention and Google above local sign-in and the disabled Entra preview', async ({ page }) => {
  await openAccountPage(page, {
    hasAnyUsers: true,
    enableLocalLogin: true,
    googleEnabled: true,
    entraIdEnabled: false,
    showExternalAuthInfo: true,
    demoMode: true,
    demoRetentionDays: 10
  });
  const demoNotice = page.locator('#demoNotice');
  await expect(demoNotice).toBeVisible();
  await expect(page.getByRole('heading', { name: 'Sign in to the demo' })).toBeVisible();
  await expect(demoNotice).toContainText('deleted at any time');
  await expect(demoNotice).toContainText('expire after 10 days');

  const previewNote = page.locator('#demoPreviewNote');
  await expect(previewNote).toBeVisible();
  await expect(previewNote).toContainText('Available in full deployments');
  const ssoBox = await page.locator('#ssoSection').boundingBox();
  const noteBox = await previewNote.boundingBox();
  expect(noteBox.y).toBeGreaterThanOrEqual(ssoBox.y + ssoBox.height - 1);

  await expect(page.getByRole('button', { name: 'Continue with Google' })).toBeEnabled();
  await expect(page.getByRole('button', { name: 'Microsoft Entra ID' })).toBeDisabled();
  await expect(page.locator('#demoLocal summary')).toBeVisible();
  expect((await page.locator('#demoLocal').boundingBox()).y).toBeGreaterThanOrEqual(ssoBox.y + ssoBox.height - 1);
  await expect(page.locator('#authForm')).toBeHidden();
  await expect(page.locator('#modeTabs')).toBeHidden();
  await expect(page.locator('#dbInfo')).toBeHidden();
  await expect(page.locator('#googleInfo')).toBeHidden();
  await expect(page.locator('#entraInfo')).toBeHidden();
});

const localDemo = {
  demoMode: true, demoRetentionDays: 10, enableLocalLogin: true, googleEnabled: true,
  localRegistrationMode: 'InviteOnly', externalRegistrationMode: 'Open'
};

test('demo sign-in expands by keyboard and requires a code for manual registration', async ({ page }) => {
  await openAccountPage(page, localDemo);
  const summary = page.locator('#demoLocal summary');
  await summary.focus();
  await page.keyboard.press('Enter');
  await expect(page.locator('#authForm')).toBeVisible();
  await expect(page.locator('#tabLogin')).toHaveAttribute('aria-pressed', 'true');
  await expect(page.locator('#inviteGroup')).toBeHidden();
  await page.getByRole('button', { name: 'Accept invitation' }).click();
  await expect(page.locator('#inviteToken')).toBeVisible();
  await expect(page.locator('#inviteToken')).toHaveJSProperty('required', true);
  await page.locator('#tabLogin').click();
  await expect(page.locator('#inviteToken')).toHaveJSProperty('required', false);
  await page.route('**/api/auth/login', route => route.fulfill({ status: 401 }));
  await page.locator('#email').fill('local@example.com');
  await page.locator('#password').fill('Password123!');
  await page.locator('#submitBtn').click();
  await expect(page.locator('#demoLocal #errorBox')).toContainText('Invalid email or password');
});

test('demo invitation opens local creation, preserves the code and supports returning password login', async ({ page, browser, baseURL }) => {
  await page.setViewportSize({ width: 360, height: 720 });
  const email = `invited-${randomUUID()}@example.com`;
  const issuer = await browser.newContext({ baseURL });
  try {
    const created = await issuer.request.post('/api/auth/register', {
      data: { email: `sender-${randomUUID()}@example.com`, password: 'Password123!' }
    });
    expect(created.ok()).toBeTruthy();
    const invitation = await issuer.request.post('/api/invites', { data: { email, displayName: 'Invited' } });
    const { token } = await invitation.json();
    await openAccountPage(page, localDemo, '?invite=' + token);
    await expect(page.locator('#demoLocal')).toHaveJSProperty('open', true);
    await expect(page.locator('#tabRegister')).toHaveAttribute('aria-pressed', 'true');
    await expect(page.locator('#inviteToken')).toBeHidden();
    await page.locator('#tabLogin').click();
    await page.locator('#tabRegister').click();
    await expect(page.locator('#inviteToken')).toHaveValue(token);
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(360);
    await expect(page.locator('#email')).toBeHidden();
    await expect(page.locator('#displayName')).toBeHidden();
    await expect(page.locator('#authForm input:visible')).toHaveCount(2);
    const submission = page.waitForRequest(request => request.url().endsWith('/api/auth/register'));
    await page.locator('#password').fill('Password123!');
    await page.locator('#confirmPassword').fill('Password123!');
    await page.locator('#submitBtn').click();
    expect((await submission).postDataJSON()).toEqual({ password: 'Password123!', inviteToken: token });
    await expect(page.locator('#first-run-overlay')).toBeVisible();
    const me = await (await page.request.get('/api/auth/me')).json();
    expect(me.user.displayName).toBe('Invited');
    await page.request.post('/api/auth/logout');
    await page.goto('/login.html');
    await page.locator('#demoLocal summary').click();
    await page.locator('#email').fill(email);
    await page.locator('#password').fill('Password123!');
    await page.locator('#submitBtn').click();
    await expect(page.locator('#new-task-button')).toBeVisible();
  } finally {
    await issuer.close();
  }
});

test('empty demo can only bootstrap through Google', async ({ page }) => {
  await openAccountPage(page, { ...localDemo, hasAnyUsers: false });
  await expect(page.locator('#googleBtn')).toBeEnabled();
  await expect(page.locator('#demoLocal')).toBeHidden();
  await expect(page.locator('#authForm')).toBeHidden();
  await expect(page.locator('#infoBox')).toContainText('Continue with Google');
});

test('login banner renders when configured and stays hidden when empty', async ({ page }) => {
  await openAccountPage(page, { loginBanner: 'Scheduled maintenance at 22:00 UTC' });
  await expect(page.locator('#loginBanner')).toBeVisible();
  await expect(page.locator('#loginBanner')).toHaveText('Scheduled maintenance at 22:00 UTC');

  await page.unroute('**/api/auth/config');
  await openAccountPage(page, { loginBanner: '' });
  await expect(page.locator('#loginBanner')).toBeHidden();
});

for (const theme of ['LIGHT', 'DARK']) {
  test('demo Google sign-in fits narrow screens in ' + theme, async ({page}) => {
    await page.setViewportSize({width:360,height:720});
    await page.addInitScript(value => localStorage.setItem('ligare-color-scheme', value), theme);
    await openAccountPage(page, {
      enableLocalLogin:true, googleEnabled:true, demoMode:true, registrationMode:'InviteOnly', demoRetentionDays:1
    });
    const button = page.getByRole('button', {name:'Continue with Google'});
    await expect(button).toBeEnabled();
    await expect(button.locator('img')).toHaveJSProperty('naturalWidth', 40);
    await expect(page.locator('#demoNotice')).toContainText('expire after 1 day.');
    await expect(page.locator('#infoBox')).toContainText('Any Google account can try the demo. No invitation needed.');
    await expect(page.locator('button:enabled:visible')).toHaveCount(1);
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(360);
    await button.focus();
    await expect(button).toBeFocused();
    await expect(button).toHaveCSS('background-color', theme === 'DARK' ? 'rgb(255, 255, 255)' : 'rgb(19, 19, 20)');
  });
}

test('Google button preserves the invite without contacting Google', async ({page}) => {
  await page.route('**/api/auth/external/google*', route => route.fulfill({body:'Intercepted'}));
  await openAccountPage(page, {enableLocalLogin:false, googleEnabled:true}, '?invite=team%2Btest');
  await page.getByRole('button',{name:'Continue with Google'}).click();
  await expect(page).toHaveURL(/external\/google\?inviteToken=team%2Btest$/);
});

for (const demoMode of [true, false]) {
  test('signed-out account help preserves the invitation in ' + (demoMode ? 'demo' : 'regular') + ' mode', async ({page}) => {
    await page.setViewportSize({ width: 360, height: 720 });
    await openAccountPage(page, {
      demoMode, demoRetentionDays: 10, enableLocalLogin: true, googleEnabled: true,
      registrationMode: 'InviteOnly', showExternalAuthInfo: false
    }, '?invite=test-link');
    // The guide opens in its own tab and reads the installation mode independently.
    await page.context().route('**/api/auth/config', route => route.fulfill({ json: { demoMode } }));
    const title = demoMode ? 'Sign-in, invitations and demo access' : 'Sign-in and invitations';
    const link = page.getByRole('link', { name: title, exact: true });
    await expect(link).toBeVisible();
    const opened = page.waitForEvent('popup');
    await link.click();
    const guide = await opened;
    await guide.setViewportSize({ width: 360, height: 720 });
    await expect(guide).toHaveURL(/\/account-help\.html$/);
    await expect(guide.getByRole('heading', { name: title, exact: true })).toBeVisible();
    if (demoMode) {
      await expect(guide.locator('article')).toContainText('UNDERSTOOD');
      await expect(guide.locator('article')).toContainText('Any Google account');
      await expect(guide.locator('article')).toContainText('defaults to System admins only');
      await expect(guide.locator('article')).toContainText('Accept invitation opens automatically');
      await expect(guide.locator('article')).not.toContainText('For a private team');
    } else {
      await expect(guide.locator('article')).toContainText('System admins only');
      await expect(guide.locator('article')).not.toContainText(/demo|UNDERSTOOD/i);
    }
    expect(await guide.evaluate(() => document.referrer)).toBe('');
    expect(await guide.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(360);
    if (demoMode) {
      const regular = guide.getByRole('link', { name: 'Read the regular installation guide' });
      await expect(regular).toHaveAttribute('href', '/account-help.html?guide=regular');
      await guide.goto(await regular.getAttribute('href'));
    }
    await expect(guide.getByRole('heading', { name: 'What to expect on a regular installation' })).toBeVisible();
    await expect(guide.locator('article')).toContainText('Moving between installations');
    await expect(guide.locator('article')).not.toContainText('UNDERSTOOD');
    await guide.close();
    await expect(page.locator('#inviteToken')).toHaveValue('test-link');
  });
}

for (const localRestricted of [true, false]) {
  test('sign-in explains mixed registration policies with local invitations ' + localRestricted, async ({ page }) => {
    await openAccountPage(page, {
      enableLocalLogin: true, googleEnabled: true, entraIdEnabled: true, showExternalAuthInfo: false,
      localRegistrationMode: localRestricted ? 'InviteOnly' : 'Open',
      externalRegistrationMode: localRestricted ? 'Open' : 'InviteOnly'
    });
    await expect(page.locator('#infoBox')).toContainText(localRestricted ? 'email and password' : 'Google or Microsoft Entra ID');
    await expect(page.locator('#infoBox')).not.toContainText(localRestricted ? 'Google' : 'email and password');
    await page.locator('#tabRegister').click();
    await expect(page.locator('#inviteToken')).toHaveJSProperty('required', localRestricted);
    await expect(page.locator('#inviteToken')).toBeVisible({ visible: localRestricted });
  });
}
