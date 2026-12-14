import { mkdir } from 'node:fs/promises'
import { fileURLToPath } from 'node:url'
import { expect, test } from '@playwright/test'
import { spawnSync } from 'node:child_process'

test('24 張頭像四種版面與動物捲動', async ({ page }) => {
  test.setTimeout(180_000)
  const output = fileURLToPath(new URL('../../docs/images/issue84/', import.meta.url))
  await mkdir(output, { recursive: true })
  const readyImages = () => page.evaluate(async () => {
    await document.fonts.ready
    await Promise.all(Array.from(document.images, img => img.decode().catch(() => {})))
  })
  await page.goto('/setup')
  expect((await page.request.post('/api/admin/setup', { data: { username: 'sampleadmin', password: 'sample-admin-password' } })).status()).toBe(201)
  const member = await (await page.request.post('/api/members', { data: { name: '範例小樹', pin: '1234' } })).json()
  await page.request.post('/api/members', { data: { name: '範例小花', pin: '1234' } })
  await page.request.post('/api/session', { data: { memberId: member.id, pin: '1234' } })
  for (const theme of ['light', 'dark'] as const) {
    await page.emulateMedia({ colorScheme: theme })
    for (const [device, width, height] of [['desktop', 1440, 900], ['mobile', 390, 844]] as const) {
      await page.setViewportSize({ width, height })
      await page.goto('/lessons')
      await page.getByRole('button', { name: '範例小樹的頭像選單' }).click()
      await page.getByRole('button', { name: '換頭像', exact: true }).click()
      await expect(page.getByRole('dialog')).toBeVisible()
      await readyImages()
      if (process.env.AVATAR_DETECT) {
        const repoRoot = fileURLToPath(new URL('../../', import.meta.url))
        const result = process.platform === 'win32'
          ? spawnSync('".agents\\skills\\impeccable\\scripts\\impeccable.cmd" detect --cdp 9482 --json', { cwd: repoRoot, encoding: 'utf8', shell: true })
          : spawnSync('sh', ['.agents/skills/impeccable/scripts/impeccable', 'detect', '--cdp', '9482', '--json'], { cwd: repoRoot, encoding: 'utf8' })
        console.log(`換頭像 detect ${device} ${theme}: ${result.stdout}${result.stderr}`)
        expect(result.status).toBe(0)
      }
      await expect.poll(() => page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
      await page.screenshot({ path: `${output}picker-${device}-${theme}.png`, animations: 'disabled' })
      await page.getByRole('dialog').getByRole('button', { name: '倉鼠', exact: true }).scrollIntoViewIfNeeded()
      await expect(page.getByRole('button', { name: '關閉換頭像' })).toBeInViewport()
      await page.screenshot({ path: `${output}picker-animals-${device}-${theme}.png`, animations: 'disabled' })
      await page.keyboard.press('Escape')
      await page.goto('/admin/members')
      await expect(page.locator('.roster > li')).toHaveCount(2)
      await page.locator(`[data-member="${member.name}"]`).getByRole('button', { name: /換頭像/ }).click()
      await expect(page.getByRole('dialog')).toBeVisible()
      await readyImages()
      await page.screenshot({ path: `${output}admin-picker-${device}-${theme}.png`, animations: 'disabled' })
      await page.keyboard.press('Escape')
    }
  }
})
