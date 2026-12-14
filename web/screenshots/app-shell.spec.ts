import { mkdir } from 'node:fs/promises'
import { fileURLToPath } from 'node:url'
import { expect, test } from '@playwright/test'

// 與一般 E2E 分開；以本機樣本與暫存資料重拍 #70 的四種 shell。
test('重拍 App shell 的桌機／手機與淺色／深色', async ({ page }) => {
  test.setTimeout(120_000)
  const output = fileURLToPath(new URL('../../docs/images/issue70/', import.meta.url))
  await mkdir(output, { recursive: true })
  await page.goto('/setup')
  expect((await page.request.post('/api/admin/setup', { data: { username: 'sampleadmin', password: 'sample-admin-password' } })).status()).toBe(201)
  const sync = await (await page.request.post('/api/sync')).json()
  await expect.poll(async () => (await (await page.request.get(`/api/sync/runs/${sync.runId}`)).json()).status, { timeout: 60_000 }).toBe('Succeeded')
  const member = await (await page.request.post('/api/members', { data: { name: '範例小樹', pin: '1234' } })).json()
  await page.request.post('/api/session', { data: { memberId: member.id, pin: '1234' } })
  // 一般家庭成員畫面不顯示管理工具。
  await page.request.delete('/api/admin/session')
  await page.goto('/lessons')
  await expect(page.locator('.lesson-row')).toHaveCount(2)
  for (const theme of ['light', 'dark']) {
    await page.setViewportSize({ width: 1440, height: 900 })
    await page.getByLabel('外觀', { exact: true }).filter({ visible: true }).selectOption(theme)
    for (const [name, width, height] of [['desktop', 1440, 900], ['mobile', 390, 844]] as const) {
      await page.setViewportSize({ width, height })
      await page.evaluate(() => document.fonts.ready)
      await page.screenshot({ path: `${output}${name}-${theme}.png`, animations: 'disabled' })
    }
  }
})
