import { defineConfig } from '@playwright/test'
import config from './playwright.config'

// CI 與本機一鍵檢查共用報告、失敗截圖及追蹤設定。
export default defineConfig(config, {
  reporter: [
    ['list'],
    ['html', { open: 'never', outputFolder: 'playwright-report' }],
    ['junit', { outputFile: 'test-results/junit.xml' }],
  ],
  use: {
    screenshot: 'only-on-failure',
    trace: 'retain-on-failure',
  },
})
