import { defineConfig, devices } from "@playwright/test";

export default defineConfig({
  testDir: "./e2e",
  outputDir: "./e2e/results",
  reporter: [["list"]],
  use: { baseURL: "http://localhost:3101" },
  webServer: {
    command: "npm run build && npx next start -p 3101",
    url: "http://localhost:3101",
    env: { CATALOG_ENV: "preview" },
    reuseExistingServer: !process.env.CI,
    timeout: 180_000,
  },
  projects: [
    { name: "desktop", use: { ...devices["Desktop Chrome"], viewport: { width: 1440, height: 900 } } },
    { name: "mobile", use: { ...devices["Pixel 7"], viewport: { width: 390, height: 844 } } },
  ],
});
