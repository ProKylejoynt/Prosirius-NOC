import { defineConfig } from '@playwright/test';
import path from 'node:path';
import os from 'node:os';

// End-to-end smoke tests run the real ASP.NET Core host (Development environment, development-test sign-in,
// throw-away SQLite database) serving the built SPA. They use the locally installed Microsoft Edge, so no
// browser binaries are downloaded.
const port = 5090;
const dataDir = path.join(os.tmpdir(), `noc-e2e-${Date.now()}`);

export default defineConfig({
  testDir: './e2e',
  fullyParallel: false,
  workers: 1,
  timeout: 60_000,
  reporter: [['list']],
  use: {
    baseURL: `http://localhost:${port}`,
    channel: 'msedge',
    trace: 'retain-on-failure',
  },
  webServer: {
    command: `dotnet run --project ../src/Prosirius.Noc.Web --no-launch-profile --urls http://localhost:${port}`,
    url: `http://localhost:${port}/health/ready`,
    timeout: 180_000,
    reuseExistingServer: false,
    env: {
      ASPNETCORE_ENVIRONMENT: 'Development',
      Hosting__DataDirectory: dataDir,
      ConnectionStrings__Noc: `Data Source=${path.join(dataDir, 'noc-e2e.db')}`,
    },
  },
});
