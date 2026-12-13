const path = require('node:path');
const { defineConfig } = require('@playwright/test');

const fixturesRoot = path.resolve(__dirname, 'tests/fixtures/projects');

module.exports = defineConfig({
  testDir: 'tests/e2e',
  timeout: 30000,
  retries: 0,
  use: {
    baseURL: 'http://127.0.0.1:5094',
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure'
  },
  webServer: {
    command: `dotnet run --project runner/AutoTest.Web -c Release --no-build -- --projects-root "${fixturesRoot}" --url http://127.0.0.1:5094`,
    url: 'http://127.0.0.1:5094',
    reuseExistingServer: false,
    timeout: 30000
  }
});
