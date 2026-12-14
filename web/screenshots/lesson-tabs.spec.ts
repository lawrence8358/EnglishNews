import { mkdir } from 'node:fs/promises'
import { fileURLToPath } from 'node:url'
import { expect, test, type Page } from '@playwright/test'

// 與一般 E2E 分開；以本機樣本與暫存資料重拍 #73 課程頁（閱讀與聽力、練習、單字、討論與筆記）的桌機／手機與淺色／深色。
// 執行：npx playwright test --config playwright.screenshots.config.ts lesson-tabs.spec.ts
test('重拍課程頁 4 個分頁的桌機／手機與淺色／深色', async ({ page }) => {
  test.setTimeout(240_000)
  const output = fileURLToPath(new URL('../../docs/images/issue73/', import.meta.url))
  await mkdir(output, { recursive: true })
  await page.goto('/setup')
  expect((await page.request.post('/api/admin/setup', { data: { username: 'sampleadmin', password: 'sample-admin-password' } })).status()).toBe(201)
  const sync = await (await page.request.post('/api/sync')).json()
  await expect.poll(async () => (await (await page.request.get(`/api/sync/runs/${sync.runId}`)).json()).status, { timeout: 60_000 }).toBe('Succeeded')
  const lessons = await (await page.request.get('/api/lessons')).json()
  const lesson = lessons.find((l: { slug: string }) => l.slug === 'cloudberry-garden')
  const member = await (await page.request.post('/api/members', { data: { name: '範例小樹', pin: '1234' } })).json()
  await page.request.post('/api/session', { data: { memberId: member.id, pin: '1234' } })
  await page.request.delete('/api/admin/session')

  const shoot = async (name: string, prepare: (page: Page, mobile: boolean) => Promise<void>) => {
    for (const theme of ['light', 'dark'] as const) {
      for (const [device, width, height] of [['desktop', 1440, 900], ['mobile', 390, 844]] as const) {
        await page.setViewportSize({ width, height })
        await page.emulateMedia({ colorScheme: theme })
        await prepare(page, device === 'mobile')
        await page.evaluate(() => document.fonts.ready)
        await page.screenshot({ path: `${output}${name}-${device}-${theme}.png`, animations: 'disabled' })
      }
    }
  }

  // 閱讀與聽力：播放到第 5 句（亮句），桌機播放器在右欄、手機貼在底部
  await shoot('reading', async (page) => {
    await page.goto(`/lessons/${lesson.id}/level-3`)
    const player = page.getByRole('region', { name: '聽這一課' })
    await expect(player.getByRole('button', { name: '播放', exact: true })).toBeVisible()
    await expect.poll(() => player.locator('audio').evaluate((a: HTMLAudioElement) => a.duration)).toBeGreaterThan(0)
    // 樣本音檔很短：直接停在第 5 句的位置（暫停中仍會標出那一句）
    await page.locator('.sentence').nth(4).dispatchEvent('click')
    await player.locator('audio').evaluate((a: HTMLAudioElement) => a.pause())
    await expect(page.locator('.sentence.is-playing')).toHaveCount(1)
    await page.evaluate(() => scrollTo(0, 0))
  })

  // 練習：文法（動詞時態）對過答案，答對數與進度條
  await shoot('practice', async (page) => {
    await page.goto(`/lessons/${lesson.id}/level-3?tab=practice`)
    const panel = page.getByRole('tabpanel', { name: '練習', exact: true })
    const score = panel.getByRole('status').filter({ hasText: '答對' })
    await expect(panel.getByRole('button', { name: /^(對答案|全部重做)$/ })).toBeVisible()
    if (!(await score.isVisible())) {
      await panel.getByRole('textbox').first().fill('called')
      await panel.getByRole('button', { name: '對答案', exact: true }).click()
    }
    await expect(score).toBeVisible()
    await page.evaluate(() => scrollTo(0, 0))
  })

  // 單字：對過單字配對後翻開第一張卡
  await shoot('vocabulary', async (page) => {
    await page.goto(`/lessons/${lesson.id}/level-3?tab=vocabulary`)
    const panel = page.getByRole('tabpanel', { name: '單字', exact: true })
    const practice = panel.getByRole('region', { name: '單字練習' })
    await expect(practice.getByRole('button', { name: /^(對答案|全部重做)$/ })).toBeVisible()
    if (!(await practice.getByRole('status').filter({ hasText: '答對' }).isVisible())) {
      await practice.getByRole('button', { name: '對答案', exact: true }).click()
      await expect(practice.getByRole('status').filter({ hasText: '答對' })).toBeVisible()
    }
    await panel.getByRole('list', { name: /張單字卡/ }).getByRole('button').first().click()
    await page.evaluate(() => scrollTo(0, 0))
  })

  // 討論與筆記：寫了筆記，自動儲存
  await shoot('discussion', async (page) => {
    await page.goto(`/lessons/${lesson.id}/level-3?tab=discussion`)
    const note = page.getByLabel('課程筆記', { exact: true })
    await note.fill('明天再複習 journal 和 harvest，記得用 harvest 造一句。')
    await expect(page.locator('.writing').getByRole('status')).toHaveText(/^已自動儲存/)
    await page.evaluate(() => scrollTo(0, 0))
  })
})
