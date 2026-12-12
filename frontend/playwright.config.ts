import { defineConfig, devices } from "@playwright/test";

// End-to-end tests for the web client. They need the full stack: PostgreSQL, the backend on :8000
// and the Vite dev server on :5173. If both servers are already running (for example started with
// scripts/start-all.bat) they are reused; otherwise Playwright starts them.
//
// Tests wrapped in test.fail() describe known bugs or unfinished design work. They pass while the
// problem exists and turn red once it is fixed, so the marker must then be removed.
const python = process.env.E2E_PYTHON ?? (process.platform === "win32" ? ".venv\\Scripts\\python.exe" : ".venv/bin/python");

export default defineConfig({
  testDir: "./e2e",
  fullyParallel: false,
  workers: 1,
  timeout: 30_000,
  expect: { timeout: 5_000 },
  reporter: [["list"]],
  use: {
    baseURL: "http://localhost:5173",
    trace: "retain-on-failure",
    ...devices["Desktop Chrome"],
    viewport: { width: 1280, height: 800 },
  },
  webServer: [
    {
      command: `${python} -m uvicorn teamspace.asgi:app --port 8000`,
      cwd: "../backend",
      url: "http://localhost:8000/api/v1/openapi.json",
      reuseExistingServer: true,
      timeout: 60_000,
    },
    {
      command: "npm run dev",
      url: "http://localhost:5173",
      reuseExistingServer: true,
      timeout: 60_000,
    },
  ],
});
