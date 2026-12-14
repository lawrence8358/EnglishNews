import { mkdtempSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { defineConfig } from '@playwright/test'
import config from './playwright.config'

// 僅使用假原站與全新暫存資料；不連到使用者的站台，也不讀取既有成員。
const sitePort = Number(process.env.E2E_SITE_PORT ?? 5081)
const dataDir = mkdtempSync(join(tmpdir(), 'englishnews-readme-'))
export default defineConfig({
  testDir: './screenshots',
  // 改版留存的其他 spec 各自建立管理員，不能與 README 共用這次的暫存站台。
  testMatch: 'readme.spec.ts',
  workers: 1,
  retries: 0,
  reporter: 'list',
  use: {
    baseURL: `http://127.0.0.1:${sitePort}`,
    viewport: { width: 1280, height: 960 },
    locale: 'zh-TW',
    colorScheme: 'light',
    reducedMotion: 'reduce',
  },
  webServer: config.webServer!.slice(0, 2).map(server => ({
    ...server,
    reuseExistingServer: false,
    env: { ...server.env, ...(server.command.startsWith('dotnet') ? { EnglishNews__DataRoot: dataDir } : {}) },
  })),
})
