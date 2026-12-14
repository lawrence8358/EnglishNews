import { mkdir } from 'node:fs/promises'
import { fileURLToPath } from 'node:url'
import { expect, test } from '@playwright/test'

test('重拍進站與管理頁的桌機手機淺深色', async ({ page }) => {
  test.setTimeout(120_000)
  const output = fileURLToPath(new URL('../../docs/images/issue71/', import.meta.url))
  await mkdir(output, { recursive: true })
  await page.goto('/setup')
  expect((await page.request.post('/api/admin/setup', { data: { username: 'sampleadmin', password: 'sample-admin-password' } })).status()).toBe(201)
  for (const name of ['範例小樹', '範例小花', '範例媽媽']) {
    expect((await page.request.post('/api/members', { data: { name, pin: '1234' } })).status()).toBe(201)
  }
  const sync = await (await page.request.post('/api/sync')).json()
  await expect.poll(async () => (await (await page.request.get(`/api/sync/runs/${sync.runId}`)).json()).status, { timeout: 60_000 }).toBe('Succeeded')
  // 樣本原站沒有這個月份的索引，透過真正 API 產生失敗紀錄，驗證桃色列與復原提示。
  const backfill = await (await page.request.post('/api/sync/backfill', { data: { month: '2026-11' } })).json()
  await expect.poll(async () => (await (await page.request.get(`/api/sync/runs/${backfill.runId}`)).json()).status).not.toBe('Running')
  for (const theme of ['light', 'dark'] as const) {
    await page.emulateMedia({ colorScheme: theme })
    for (const [device, width, height] of [['desktop', 1440, 900], ['mobile', 390, 844]] as const) {
      await page.setViewportSize({ width, height })
      for (const [name, url] of [['gate', '/members'], ['sync', '/admin/sync'], ['members', '/admin/members'], ['account', '/admin/account']] as const) {
        await page.goto(url)
        await expect(page.getByRole('heading', { level: 1 })).toBeVisible()
        if (name === 'gate') await page.getByRole('button', { name: /範例小樹/ }).click()
        if (name === 'sync') await expect(page.getByTestId('sync-runs')).toBeVisible()
        if (name === 'members') await expect(page.locator('.roster > li')).toHaveCount(3)
        await page.evaluate(() => document.fonts.ready)
        await expect.poll(() => page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true)
        await page.screenshot({ path: `${output}${name}-${device}-${theme}.png`, fullPage: true, animations: 'disabled' })
      }
    }
  }
})
