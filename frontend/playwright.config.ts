import { defineConfig } from '@playwright/test'

const baseURL = 'http://127.0.0.1:5197'

export default defineConfig({
  testDir: './tests/browser',
  testMatch: '**/*.pw.ts',
  outputDir: './coverage/browser',
  reporter: 'list',
  workers: 1,
  use: {
    baseURL,
    channel: process.env.PLAYWRIGHT_CHANNEL ?? (process.platform === 'win32' ? 'chrome' : undefined),
    browserName: 'chromium',
    serviceWorkers: 'block',
    locale: 'ru-RU',
    timezoneId: 'America/Los_Angeles',
    viewport: { width: 1440, height: 900 }
  },
  webServer: {
    command: 'npm exec -- vite preview --host 127.0.0.1 --port 5197 --strictPort',
    url: baseURL,
    reuseExistingServer: false
  }
})
