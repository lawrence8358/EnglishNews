import { defineConfig } from '@playwright/test'
import config from './playwright.screenshots.config'

// #74 專用畫面驗證：僅本機 CDP 供 impeccable 掃描這個暫存瀏覽器。
export default defineConfig(config, {
  testMatch: 'issue74.spec.ts',
  use: { launchOptions: { args: [`--remote-debugging-port=${process.env.ISSUE74_DETECT_CDP ?? '9744'}`] } },
})
