import { mkdir } from 'node:fs/promises'
import { fileURLToPath } from 'node:url'
import { spawnSync } from 'node:child_process'
import { expect, test } from '@playwright/test'

test('成員選單手機與桌機淺深色留存', async ({ page }) => {
  test.setTimeout(180_000)
  const output = fileURLToPath(new URL('../../docs/images/member-menu/', import.meta.url))
  await mkdir(output, { recursive: true })
  await page.goto('/setup')
  expect((await page.request.post('/api/admin/setup', { data: { username: 'sampleadmin', password: 'sample-admin-password' } })).status()).toBe(201)
  const member = await (await page.request.post('/api/members', { data: { name: '範例小樹', pin: '1234' } })).json()
  await page.request.post('/api/session', { data: { memberId: member.id, pin: '1234' } })
  for (const theme of ['light', 'dark'] as const) {
    await page.emulateMedia({ colorScheme: theme })
    for (const [device, width, height] of [['mobile', 390, 844], ['desktop', 1440, 900]] as const) {
      await page.setViewportSize({ width, height })
      await page.goto('/lessons')
      await page.getByRole('button', { name: '範例小樹的頭像選單' }).click()
      await expect(page.locator('#member-menu')).toBeVisible()
      await page.evaluate(async () => {
        await document.fonts.ready
        await Promise.all(Array.from(document.images, img => img.decode().catch(() => {})))
      })
      await page.mouse.move(0, 400)
      await page.screenshot({ path: `${output}${process.env.MENU_STAGE ?? 'after'}-${device}-${theme}.png`, animations: 'disabled' })
      if (process.env.MENU_DETECT) {
        const repoRoot = fileURLToPath(new URL('../../', import.meta.url))
        const result = process.platform === 'win32'
          ? spawnSync('".agents\\skills\\impeccable\\scripts\\impeccable.cmd" detect --cdp 9483 --json', { cwd: repoRoot, encoding: 'utf8', shell: true })
          : spawnSync('sh', ['.agents/skills/impeccable/scripts/impeccable', 'detect', '--cdp', '9483', '--json'], { cwd: repoRoot, encoding: 'utf8' })
        console.log(`成員選單 detect ${device} ${theme}: ${result.stdout}${result.stderr}`)
        expect(result.status).toBe(0)
      }
    }
  }
})
