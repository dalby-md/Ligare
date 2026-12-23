const os = require('os');
const path = require('path');
const { defineConfig } = require('@playwright/test');

const port = process.env.LIGARE_TEST_PORT || '5109';
const baseURL = `http://127.0.0.1:${port}`;
const dbPath = path.join(os.tmpdir(), `ligare-pw-suite-${Date.now()}.db`);
const repoRoot = path.resolve(__dirname, '..', '..');

module.exports = defineConfig({
  testDir: '.',
  timeout: 60000,
  expect: { timeout: 10000 },
  fullyParallel: false,
  workers: 1,
  reporter: 'list',
  use: {
    baseURL,
    headless: true,
    viewport: { width: 1280, height: 800 }
  },
  webServer: {
    command: `dotnet run --project "${path.join(repoRoot, 'Ligare.Web', 'Ligare.Web.csproj')}" -c Release --no-build`,
    url: `${baseURL}/health/live`,
    reuseExistingServer: false,
    timeout: 60000,
    env: {
      ...process.env,
      ASPNETCORE_URLS: baseURL,
      Database__Provider: 'Sqlite',
      Database__ConnectionString: `Data Source=${dbPath}`,
      Database__AutoMigrateOnStartup: 'true',
      Auth__RegistrationMode: 'Open',
      Auth__EnableLocalLogin: 'true'
    }
  }
});
