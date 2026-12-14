import { defineConfig } from '@playwright/test'
import config from './playwright.screenshots.config'
export default defineConfig(config, {
  testMatch: 'avatar.spec.ts',
  use: { launchOptions: process.env.AVATAR_DETECT ? { args: ['--remote-debugging-port=9482'] } : {} },
})
