import { expect, test } from '@playwright/test'
import { ensureLesson, signInViaApi } from './support'

// 閱讀時點重點單字看意思、加入單字卡（#16）：站台從假原站（tests/fixtures/source-site 的虛構樣本）同步課程後，
// 在課文裡點本課單字，看意思，加入目前成員的單字卡。

type Card = { id: number; word: string; definition: string | null; example: string | null }

test('點課文裡的單字看意思、用鍵盤開關、加入單字卡並依成員保存', async ({ page, request, browser }, testInfo) => {
  await signInViaApi(page)
  const lesson = await ensureLesson(request, 'cloudberry-garden')
  await page.goto(`/lessons/${lesson.id}/level-3`)

  const reading = page.getByRole('tabpanel', { name: '閱讀' })
  await expect(reading.getByText('綠色點線是本課單字')).toBeVisible()
  const journal = reading.getByRole('button', { name: 'journal', exact: true }).first()
  await expect(journal).toHaveAttribute('aria-expanded', 'false')

  // 鍵盤：Enter 開啟、焦點進到說明；Esc 關閉並把焦點還給單字
  await journal.focus()
  await page.keyboard.press('Enter')
  const dialog = page.getByRole('dialog', { name: 'journal' })
  await expect(dialog).toBeVisible()
  await expect(journal).toHaveAttribute('aria-expanded', 'true')
  await expect(dialog).toBeFocused()
  await expect(dialog).toContainText('A small publication read by the villagers.')
  await expect(dialog).toContainText("A rooftop greenhouse has been called Cloudberry by a warm town journal.")
  await page.keyboard.press('Escape')
  await expect(dialog).toBeHidden()
  await expect(journal).toBeFocused()
  await expect(journal).toHaveAttribute('aria-expanded', 'false')

  // 滑鼠：點開、加入單字卡；Tab 可以從說明走到「加入單字卡」
  await journal.click()
  await expect(dialog).toBeVisible()
  if (!process.env.CI) await page.screenshot({ path: testInfo.outputPath('word-popover-desktop.png'), fullPage: true })
  await page.keyboard.press('Tab')
  await expect(dialog.getByRole('button', { name: '關閉單字說明' })).toBeFocused()
  await page.keyboard.press('Tab')
  await expect(dialog.getByRole('button', { name: '加入單字卡' })).toBeFocused()
  await page.keyboard.press('Enter')
  await expect(dialog.getByRole('status')).toHaveText('已加入單字卡')
  await expect(dialog.getByRole('button', { name: '加入單字卡' })).toHaveCount(0)

  // 已保存在我的單字卡（單字、意思、例句都來自本課單字表）
  const cards = (await (await page.request.get(`/api/me/flashcards?lessonId=${lesson.id}`)).json()) as Card[]
  expect(cards.map((c) => c.word)).toEqual(['journal'])
  expect(cards[0].definition).toContain('A small publication')

  // 重新整理後仍顯示已加入，再開一次也不會變成兩張
  await page.reload()
  await reading.getByRole('button', { name: 'journal', exact: true }).first().click()
  await expect(page.getByRole('dialog', { name: 'journal' }).getByRole('status')).toHaveText('已加入單字卡')
  expect(((await (await page.request.get('/api/me/flashcards')).json()) as Card[]).length).toBe(1)

  // 簡單難度的課文用原形 cover，單字表是 covered：同樣標示，說明顯示單字表的字
  await page.goto(`/lessons/${lesson.id}/level-1`)
  await reading.getByRole('button', { name: 'cover', exact: true }).first().click()
  const covered = page.getByRole('dialog', { name: 'covered' })
  await expect(covered).toBeVisible()
  await covered.getByRole('button', { name: '加入單字卡' }).click()
  await expect(covered.getByRole('status')).toHaveText('已加入單字卡')

  // 另一位成員看不到我的單字卡，也沒有「已加入」
  const other = await browser.newContext({ baseURL: testInfo.project.use.baseURL, locale: 'zh-TW' })
  try {
    const otherPage = await other.newPage()
    await signInViaApi(otherPage)
    expect(((await (await otherPage.request.get('/api/me/flashcards')).json()) as Card[]).length).toBe(0)
    await otherPage.goto(`/lessons/${lesson.id}/level-3`)
    await otherPage.getByRole('tabpanel', { name: '閱讀' }).getByRole('button', { name: 'journal', exact: true }).first().click()
    await expect(otherPage.getByRole('dialog', { name: 'journal' }).getByRole('button', { name: '加入單字卡' })).toBeVisible()
  } finally {
    await other.close()
  }
})

test('手機深色：說明卡在畫面內、點別處收起、開啟時暫停速讀', async ({ page, request }, testInfo) => {
  await page.setViewportSize({ width: 390, height: 844 })
  await page.emulateMedia({ colorScheme: 'dark' })
  await signInViaApi(page)
  const lesson = await ensureLesson(request, 'clockwork-fox')
  await page.goto(`/lessons/${lesson.id}/level-6`)

  const reading = page.getByRole('tabpanel', { name: '閱讀' })
  const speed = page.getByRole('complementary', { name: '速讀模式' })
  await speed.getByRole('radio', { name: '100' }).check()
  await speed.getByRole('button', { name: '開始' }).click()
  await expect(speed.getByText(/^第 1 \/ \d+ 句$/)).toBeVisible()

  await reading.getByRole('button', { name: 'uncovered', exact: true }).first().click()
  const dialog = page.getByRole('dialog', { name: 'uncovered' })
  await expect(dialog).toBeVisible()
  await expect(dialog).toContainText('Made the secret tunnel visible.')
  // 開啟說明會暫停速讀
  await expect(speed.getByText(/已暫停$/)).toBeVisible()

  const box = (await dialog.boundingBox())!
  expect(box.x).toBeGreaterThanOrEqual(0)
  expect(box.x + box.width).toBeLessThanOrEqual(390)
  expect(box.y + box.height).toBeLessThanOrEqual(844)
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
  if (!process.env.CI) await page.screenshot({ path: testInfo.outputPath('word-popover-mobile-dark.png') })

  // 點說明以外的地方收起
  await page.getByRole('heading', { level: 1 }).click()
  await expect(dialog).toBeHidden()
})

test('加入單字卡失敗時顯示原因並可重試；單字表讀不到時課文照常顯示', async ({ page, request }) => {
  await signInViaApi(page)
  const lesson = await ensureLesson(request, 'cloudberry-garden')

  let fail = true
  await page.route(`**/api/me/lessons/${lesson.id}/flashcards`, async (route) => {
    if (fail) await route.fulfill({ status: 503, json: { code: 'unavailable', message: '暫時無法加入單字卡。' } })
    else await route.continue()
  })
  await page.goto(`/lessons/${lesson.id}/level-3`)
  const reading = page.getByRole('tabpanel', { name: '閱讀' })
  await reading.getByRole('button', { name: 'harvest', exact: true }).first().click()
  const dialog = page.getByRole('dialog', { name: 'harvest' })
  await dialog.getByRole('button', { name: '加入單字卡' }).click()
  await expect(dialog.getByRole('alert')).toHaveText('暫時無法加入單字卡。')
  fail = false
  await dialog.getByRole('button', { name: '加入單字卡' }).click()
  await expect(dialog.getByRole('status')).toHaveText('已加入單字卡')
  await expect(dialog.getByRole('alert')).toHaveCount(0)

  // 單字表讀不到：沒有標示，課文照常閱讀
  await page.route(`**/api/lessons/${lesson.id}/vocabulary`, (route) => route.fulfill({ status: 503, json: { code: 'unavailable', message: '暫時讀不到單字表。' } }))
  await page.reload()
  await expect(reading).toContainText("A rooftop greenhouse")
  await expect(reading.getByRole('button', { name: 'harvest', exact: true })).toHaveCount(0)
})
