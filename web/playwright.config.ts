import { mkdtempSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { defineConfig, devices } from '@playwright/test'

// E2E 打的是真正的站台：由 ASP.NET Core 在同一個 origin 提供前端建置產物與 /api。
// 資料庫與媒體資料夾放在暫存目錄，不會碰到開發用的資料。
// 執行前需先 `npm run build`（CI 與 README 都有這一步）。
const dataDir = process.env.E2E_DATA_DIR ?? mkdtempSync(join(tmpdir(), 'englishnews-e2e-'))
const sitePort = Number(process.env.E2E_SITE_PORT ?? 5081)
const devPort = Number(process.env.E2E_DEV_PORT ?? 5174)
// 同步／排程管理的 E2E 用獨立的站台（自己的資料庫，不影響其他 E2E 的資料）與假原站（讀樣本檔，不連網）
const syncSitePort = Number(process.env.E2E_SYNC_SITE_PORT ?? 5082)
const fakeOriginPort = Number(process.env.E2E_FAKE_ORIGIN_PORT ?? 5083)
const fixtureOriginPort = Number(process.env.E2E_FIXTURE_ORIGIN_PORT ?? 5098)
// 管理員首次設定的 E2E 要從空的資料庫開始，也用獨立的站台
const adminSitePort = Number(process.env.E2E_ADMIN_SITE_PORT ?? 5084)
const isCI = !!process.env.CI
// E2E 的每個測試都會登入（同一個 IP），預設的登入速率限制（每分鐘 10 次）會擋到測試；速率限制由 API 整合測試驗證
const loginRateLimitOff = { EnglishNews__LoginRateLimit__PermitLimit: '100000' }
// 一鍵檢查已先建置 Release；直接執行 Playwright 時仍保留自動建置的預設行為。
const siteCommand = `dotnet run --project ../src/EnglishNews.Web --no-launch-profile -p:SkipFrontendBuild=true --configuration ${process.env.E2E_CONFIGURATION ?? 'Debug'}${process.env.E2E_NO_BUILD === 'true' ? ' --no-build' : ''}`

export default defineConfig({
  testDir: './e2e',
  globalSetup: './e2e/global-setup.ts',
  fullyParallel: true,
  // 共用開發機可限制平行度，避免同機其他工作讓音訊播放的即時取樣不穩定。
  workers: process.env.E2E_WORKERS ? Number(process.env.E2E_WORKERS) : undefined,
  forbidOnly: isCI,
  retries: isCI ? 1 : 0,
  reporter: isCI ? [['list'], ['html', { open: 'never' }]] : 'list',
  use: {
    trace: 'on-first-retry',
    locale: 'zh-TW',
  },
  projects: [
    {
      name: 'site',
      testIgnore: [/dev-proxy\.spec\.ts/, /sync-admin\.spec\.ts/, /[\\/]admin\.spec\.ts$/],
      use: { ...devices['Desktop Chrome'], baseURL: `http://127.0.0.1:${sitePort}` },
    },
    {
      name: 'sync',
      testMatch: /sync-admin\.spec\.ts/,
      use: { ...devices['Desktop Chrome'], baseURL: `http://127.0.0.1:${syncSitePort}` },
    },
    {
      name: 'admin',
      testMatch: /[\\/]admin\.spec\.ts$/,
      use: { ...devices['Desktop Chrome'], baseURL: `http://127.0.0.1:${adminSitePort}` },
    },
    {
      name: 'dev-proxy',
      testMatch: /dev-proxy\.spec\.ts/,
      use: { ...devices['Desktop Chrome'], baseURL: `http://127.0.0.1:${devPort}` },
    },
  ],
  webServer: [
    {
      command: 'node e2e/fixture-origin.mjs',
      url: `http://127.0.0.1:${fixtureOriginPort}/rss`,
      reuseExistingServer: !isCI,
      env: { E2E_FIXTURE_ORIGIN_PORT: String(fixtureOriginPort) },
    },
    {
      command: siteCommand,
      url: `http://127.0.0.1:${sitePort}/api/health`,
      reuseExistingServer: !isCI,
      timeout: 180_000,
      env: {
        ASPNETCORE_URLS: `http://127.0.0.1:${sitePort}`,
        ASPNETCORE_ENVIRONMENT: 'Development',
        EnglishNews__DataRoot: dataDir,
        EnglishNews__OriginBaseUrl: `http://127.0.0.1:${fixtureOriginPort}/`,
        EnglishNews__Sync__RssUrl: `http://127.0.0.1:${fixtureOriginPort}/rss`,
        EnglishNews__Fetch__RequestInterval: '00:00:00',
        EnglishNews__Fetch__RetryBaseDelay: '00:00:00',
        ...loginRateLimitOff,
      },
    },
    {
      // 假原站：每個請求延遲 100 ms（每課還要下載聽力頁、6 個 MP3 與圖片，延遲太長同步會超過測試的等待時間），讓同步中的畫面看得到；copper-bells 固定抓取失敗，用來驗證失敗原因的展開
      command: 'node e2e/fake-origin.mjs',
      url: `http://127.0.0.1:${fakeOriginPort}/breakingnewsenglish`,
      reuseExistingServer: !isCI,
      timeout: 30_000,
      env: {
        FAKE_ORIGIN_PORT: String(fakeOriginPort),
        FAKE_ORIGIN_DELAY_MS: '100',
        FAKE_ORIGIN_FAIL: '2611/261123-copper-bells.html',
      },
    },
    {
      // 同步用站台：原站指向上面的假原站，抓取間隔設為 0
      command: siteCommand,
      url: `http://127.0.0.1:${syncSitePort}/api/health`,
      reuseExistingServer: !isCI,
      timeout: 180_000,
      env: {
        ASPNETCORE_URLS: `http://127.0.0.1:${syncSitePort}`,
        ASPNETCORE_ENVIRONMENT: 'Development',
        EnglishNews__DataRoot: join(dataDir, 'sync'),
        EnglishNews__OriginBaseUrl: `http://127.0.0.1:${fakeOriginPort}/`,
        EnglishNews__Sync__RssUrl: `http://127.0.0.1:${fakeOriginPort}/breakingnewsenglish`,
        EnglishNews__Fetch__RequestInterval: '00:00:00',
        EnglishNews__Fetch__RetryBaseDelay: '00:00:00',
        ...loginRateLimitOff,
      },
    },
    {
      // 管理員首次設定用站台：空的資料庫，不預先建立管理員
      command: siteCommand,
      url: `http://127.0.0.1:${adminSitePort}/api/health`,
      reuseExistingServer: !isCI,
      timeout: 180_000,
      env: {
        ASPNETCORE_URLS: `http://127.0.0.1:${adminSitePort}`,
        ASPNETCORE_ENVIRONMENT: 'Development',
        EnglishNews__DataRoot: join(dataDir, 'admin'),
        EnglishNews__PinThrottle__BaseDelay: '00:00:00',
        ...loginRateLimitOff,
      },
    },
    {
      // 開發模式：Vite 開發伺服器把 /api 轉發給上面的站台
      command: `npx vite --port ${devPort} --strictPort --host 127.0.0.1`,
      url: `http://127.0.0.1:${devPort}/`,
      reuseExistingServer: !isCI,
      timeout: 60_000,
      env: { API_PROXY_TARGET: `http://127.0.0.1:${sitePort}` },
    },
  ],
})
