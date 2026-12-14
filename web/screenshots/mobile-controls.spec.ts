import { mkdir } from 'node:fs/promises'
import { expect, test } from '@playwright/test'

test('390px 按鈕與 PIN 淺深色對照', async ({ page }) => {
  const output = `../docs/images/mobile-controls/${process.env.CAPTURE_PHASE ?? 'after'}`
  await mkdir(output, { recursive: true })
  expect((await page.request.post('/api/admin/setup', { data: { username: 'sampleadmin', password: 'sample-admin-password' } })).status()).toBe(201)
  const member = await (await page.request.post('/api/members', { data: { name: '範例小樹', pin: '1234' } })).json()
  expect((await page.request.post('/api/session', { data: { memberId: member.id, pin: '1234' } })).status()).toBe(200)
  await page.setViewportSize({ width: 390, height: 844 })
  for (const theme of ['light', 'dark'] as const) {
    await page.emulateMedia({ colorScheme: theme })
    await page.goto('/notes')
    await expect(page.getByRole('heading', { name: '還沒有筆記' })).toBeVisible()
    await page.evaluate(() => document.fonts.ready)
    await page.screenshot({ path: `${output}/notes-${theme}.png`, animations: 'disabled' })
    await page.goto('/stats')
    await expect(page.getByRole('region', { name: '我的學習統計' })).toHaveAttribute('aria-busy', 'false')
    await page.getByRole('link', { name: '前往課程清單', exact: true }).scrollIntoViewIfNeeded()
    await page.screenshot({ path: `${output}/stats-${theme}.png`, animations: 'disabled' })
    await page.goto('/members')
    await page.getByRole('button', { name: /範例小樹/ }).click()
    await expect(page.locator('#pin-input')).toBeFocused()
    await page.locator('.pin-card').screenshot({ path: `${output}/pin-${theme}.png`, animations: 'disabled' })
  }
})
