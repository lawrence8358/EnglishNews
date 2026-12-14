import { defineConfig } from '@playwright/test'
import config from './playwright.screenshots.config'

export default defineConfig(config, {
  testMatch: 'member-menu.spec.ts',
  use: { launchOptions: process.env.MENU_DETECT ? { args: ['--remote-debugging-port=9483'] } : {} },
})
