const path = require('path');
const { defineConfig } = require('@playwright/test');

const port = Number(process.env.LIGARE_TEST_PORT || '5109');
if (!Number.isInteger(port) || port < 1 || port > 65535) throw new Error('Invalid LIGARE_TEST_PORT');
const baseURL = `http://127.0.0.1:${port}`;
const repoRoot = path.resolve(__dirname, '..', '..');
const webProject = path.join(repoRoot, 'Ligare.Web', 'Ligare.Web.csproj');
const publishDir = path.join(repoRoot, 'Ligare.Web', 'obj', 'playwright', String(port));
const dbPath = path.join(publishDir, 'data', `suite-${Date.now()}.db`);

module.exports = defineConfig({
  testDir: '.',
  metadata: { publishedWebRoot: path.join(publishDir, 'wwwroot') },
  timeout: 60000,
  expect: { timeout: 10000 },
  fullyParallel: false,
  forbidOnly: !!process.env.CI,
  workers: 1,
  reporter: 'list',
  use: {
    baseURL,
    channel: 'msedge',
    headless: true,
    viewport: { width: 1280, height: 800 }
  },
  webServer: {
    command: `dotnet publish "${webProject}" -c Release --no-build -o "${publishDir}" && dotnet "${path.join(publishDir, 'Ligare.Web.dll')}" --contentRoot "${publishDir}"`,
    url: `${baseURL}/health/live`,
    reuseExistingServer: false,
    timeout: 60000,
    env: {
      ...process.env,
      ASPNETCORE_URLS: baseURL,
      Deployment__Mode: 'MultiUser',
      Email__Enabled: 'false',
      Database__Provider: 'Sqlite',
      Database__ConnectionString: `Data Source=${dbPath}`,
      Database__AutoMigrateOnStartup: 'true',
      // One shared test host can see many sign-ins and registrations in under a minute.
      Auth__RequestsPerMinute: '120',
      Auth__RegistrationMode: 'Open',
      Auth__EnableLocalLogin: 'true'
    }
  }
});
