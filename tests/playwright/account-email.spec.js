const { test, expect } = require('@playwright/test');
const { ensureSignedIn } = require('./helpers');

const email = 'alex@example.test';
const password = 'Password123!';
async function login(page, settings = {}, hash = '') {
  await page.route('**/api/auth/config', route => route.fulfill({ json: {
    enableLocalLogin: true, hasAnyUsers: true, emailStatus: 'configured',
    registrationMode: 'Open', showExternalAuthInfo: false, ...settings
  }}));
  await page.goto('/login.html' + hash);
}

test('disabled mail warns local users and leaves registration usable', async ({ page }) => {
  await login(page, { emailStatus: 'disabled' });
  await expect(page.locator('#emailWarning')).toContainText('Password recovery is unavailable');
  await expect(page.locator('#forgotPassword')).toBeHidden();
  await page.locator('#tabRegister').click();
  await expect(page.locator('#displayName')).toBeVisible();
  await expect(page.locator('#confirmPassword')).toBeVisible();
  await expect(page.locator('#submitBtn')).toHaveText('Create account');
});

test('verification asks for email before a password and allows retry after an outage', async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 740 });
  let attempts = 0;
  await page.route('**/api/auth/request-verification', route => {
    expect(route.request().postDataJSON()).toEqual({ email });
    attempts++;
    return attempts === 1 ? route.fulfill({ status: 503, json: { message: 'Delivery unavailable' } })
      : route.fulfill({ json: { message: 'Check your inbox' } });
  });
  await login(page);
  await page.locator('#tabRegister').click();
  await expect(page.locator('#authForm input:visible')).toHaveCount(1);
  await page.locator('#email').fill(email);
  await page.locator('#submitBtn').click();
  await expect(page.locator('#errorBox')).toHaveText('Delivery unavailable');
  await page.locator('#submitBtn').click();
  await expect(page.locator('#mailStatus')).toHaveText('Check your inbox');
  await expect(page.locator('#submitBtn')).toHaveText('Resend verification email');
  await page.locator('#submitBtn').click();
  await expect.poll(() => attempts).toBe(3);
  await page.goto('/login.html#verify=mail-proof');
  await expect(page.locator('#email')).toBeHidden();
  await page.locator('#displayName').fill('Alex');
  await page.locator('#password').fill(password);
  await page.locator('#confirmPassword').fill(password);
  await page.route('**/api/auth/register', route => route.fulfill({ status: 400, json: { message: 'Expired link' } }));
  const submitted = page.waitForRequest('**/api/auth/register');
  await page.locator('#submitBtn').click();
  expect((await submitted).postDataJSON()).toEqual({ password, displayName: 'Alex', verificationToken: 'mail-proof' });
  await expect(page.locator('#errorBox')).toHaveText('Expired link');
});

test('a copied invitation needs email verification, an emailed invitation needs only a password', async ({ page }) => {
  await login(page, { demoMode: true, demoRetentionDays: 10, googleEnabled: true }, '#invite=private');
  await expect(page.locator('#submitBtn')).toHaveText('Send verification email');
  await expect(page.locator('#password')).toBeHidden();
  await page.route('**/api/auth/request-verification', route => route.fulfill({ json: { message: 'Check mail' } }));
  const request = page.waitForRequest('**/api/auth/request-verification');
  await page.locator('#submitBtn').click();
  expect((await request).postDataJSON()).toEqual({ inviteToken: 'private' });
  await page.goto('/login.html#verify=proof&invite=private');
  await expect(page.locator('#authForm input:visible')).toHaveCount(2);
  await page.locator('#password').fill(password);
  await page.locator('#confirmPassword').fill(password);
  await page.route('**/api/auth/register', route => route.fulfill({ status: 400, json: {} }));
  const submitted = page.waitForRequest('**/api/auth/register');
  await page.locator('#submitBtn').click();
  expect((await submitted).postDataJSON()).toEqual({ password, inviteToken: 'private', verificationToken: 'proof' });
});

test('password recovery supports requests, confirmation and returning to sign-in', async ({ page }) => {
  await login(page);
  await page.locator('#forgotPassword').click();
  await expect(page.locator('#password')).toBeHidden();
  await page.locator('#email').fill(email);
  await page.route('**/api/auth/forgot-password', route => route.fulfill({ json: { message: 'Check your inbox' } }));
  const request = page.waitForRequest('**/api/auth/forgot-password');
  await page.locator('#submitBtn').click();
  expect((await request).postDataJSON()).toEqual({ email });
  await expect(page.locator('#mailStatus')).toHaveText('Check your inbox');
  await page.goto('/login.html#reset=secret%2Btoken&user=example');
  await expect(page.locator('#submitBtn')).toHaveText('Reset password');
  await page.locator('#password').fill(password);
  await page.locator('#confirmPassword').fill('Mismatch123!');
  await page.locator('#submitBtn').click();
  await expect(page.locator('#errorBox')).toHaveText('Passwords do not match.');
  await page.locator('#confirmPassword').fill(password);
  await page.route('**/api/auth/reset-password', route => route.fulfill({ json: { message: 'Password changed' } }));
  const submitted = page.waitForRequest('**/api/auth/reset-password');
  await page.locator('#submitBtn').click();
  expect((await submitted).postDataJSON()).toEqual({ password, token: 'secret+token', userId: 'example' });
  await expect(page.locator('#mailStatus')).toHaveText('Password changed');
  await expect(page).toHaveURL(/login\.html$/);
  await page.locator('#backToLogin').click();
  await expect(page.locator('#forgotPassword')).toBeVisible();
});

test('admin test mail and failed SMTP invitations retain a copyable private link', async ({ page }) => {
  await page.route('**/api/auth/me', async route => {
    const response = await route.fetch();
    const json = await response.json();
    json.user.isSystemAdmin = true;
    json.emailStatus = 'configured';
    await route.fulfill({ response, json });
  });
  await page.route('**/api/auth/config', async route => {
    const response = await route.fetch();
    await route.fulfill({ response, json: { ...await response.json(), emailStatus: 'configured' } });
  });
  await page.route('**/api/auth/test-email', route => route.fulfill({ json: { message: 'Test submitted' } }));
  await ensureSignedIn(page);
  await page.locator('#settings-button').click();
  await page.locator('#system-admin-nav-button').click();
  await page.locator('#system-test-mail').click();
  await expect(page.locator('#system-mail-result')).toHaveText('Test submitted');
  await page.locator('#settings-close-button').click();
  await page.route('**/api/invites', route => route.fulfill({ json: {
    token: 'private-code', delivery: 'failed', expiresUtc: '2030-01-01T00:00:00Z'
  }}));
  await page.locator('#shell-account').click();
  await page.getByRole('button', { name: 'Invite to Ligare' }).click();
  await page.locator('#ws-invite-email').fill(email);
  await page.getByRole('button', { name: 'Send invitation' }).click();
  await expect(page.locator('#web-shell-modal-body')).toContainText('Email delivery failed');
  await expect(page.locator('#ws-invite-link')).toHaveValue(/#invite=private-code$/);
});
