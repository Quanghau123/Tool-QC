const { spawn } = require('node:child_process');
const path = require('node:path');
const { test, expect } = require('@playwright/test');

async function waitForServer(url, timeoutMs = 15000) {
  const deadline = Date.now() + timeoutMs;
  while (Date.now() < deadline) {
    try {
      const response = await fetch(`${url}/api/projects`);
      if (response.ok) return;
    } catch {
      // Server still starting.
    }
    await new Promise((resolve) => setTimeout(resolve, 250));
  }
  throw new Error(`AutoTest.Web did not become ready at ${url} within ${timeoutMs}ms.`);
}

test('chế độ --workspace chỉ nạp đúng một project cục bộ và danh sách testcase của nó', async ({ page }) => {
  const workspaceDir = path.resolve('tests/fixtures/projects/sample-e2e');
  const webDll = path.resolve('runner/AutoTest.Web/bin/Release/net8.0/AutoTest.Web.dll');
  const url = 'http://127.0.0.1:5095';
  const child = spawn('dotnet', [webDll, '--workspace', workspaceDir, '--url', url], {
    stdio: 'ignore',
    windowsHide: true,
  });

  try {
    await waitForServer(url);
    await page.goto(url);
    const projectOptions = page.locator('#project option');
    await expect(projectOptions).toHaveCount(1);
    await expect(page.locator('#project')).toHaveValue('sample-e2e');
    await expect(page.locator('#tests [data-id="sample.health-smoke"]')).toBeVisible();
  } finally {
    child.kill();
  }
});
