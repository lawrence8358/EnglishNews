import { expect, test, type Page } from '@playwright/test'
import { ensureLesson, signInViaApi } from './support'

// 單字卡間隔重複複習（#18）：站台從假原站（tests/fixtures/source-site 的虛構樣本）同步課程後，
// 成員把本課單字加入單字卡，到「錯題與單字卡」複習：翻面、選記得／不記得，看到下次複習時間。

async function addCards(page: Page, lessonId: number, words: string[]) {
  for (const word of words) {
    const response = await page.request.post(`/api/me/lessons/${lessonId}/flashcards`, { data: { word } })
    expect(response.ok()).toBe(true)
  }
}

test('複習一張卡：鍵盤翻面與作答、看到下次複習時間；不記得的卡這一輪會再出現', async ({ page, request }, testInfo) => {
  await signInViaApi(page)
  const lesson = await ensureLesson(request, 'cloudberry-garden')
  await addCards(page, lesson.id, ['journal', 'harvest'])

  await page.goto('/review')
  await expect(page.getByRole('heading', { level: 1, name: '錯題與單字卡' })).toBeVisible()
  await expect(page.getByRole('term').filter({ hasText: '今天到期' })).toBeVisible()
  await expect(page.getByText('這一輪還剩 2 張')).toBeVisible()

  // 鍵盤：焦點在「翻面看答案」，空白鍵翻面
  const card = page.getByRole('article', { name: '單字卡' })
  const firstWord = (await card.locator('.flash-word').textContent())!
  const flip = page.getByRole('button', { name: /翻面看答案/ })
  await flip.focus()
  await expect(card.getByText('意思／解釋')).toHaveCount(0) // 翻面前看不到答案
  await page.keyboard.press('Space')
  await expect(card.getByText('意思／解釋')).toBeVisible()
  await expect(card).toBeFocused()
  if (!process.env.CI) await page.screenshot({ path: testInfo.outputPath('flashcard-back-desktop.png'), fullPage: true })

  // 數字鍵 2＝記得：顯示下次複習時間（明天），再按 Enter 到下一張
  await page.keyboard.press('2')
  const status = page.getByRole('status').filter({ hasText: '下次複習' })
  await expect(status).toContainText('下次複習：明天（')
  await expect(status).toContainText('間隔 1 天')
  await expect(page.getByRole('button', { name: '下一張' })).toBeFocused()
  if (!process.env.CI) await page.screenshot({ path: testInfo.outputPath('flashcard-answered-desktop.png'), fullPage: true })
  await page.keyboard.press('Enter')

  // 第二張：用滑鼠選「不記得」，今天稍後會再出現
  const secondWord = (await card.locator('.flash-word').textContent())!
  expect(secondWord).not.toBe(firstWord)
  await page.getByRole('button', { name: /翻面看答案/ }).click()
  await page.getByRole('button', { name: /^再一次/ }).click()
  await expect(page.getByRole('status').filter({ hasText: '稍後會再出現' })).toBeVisible()
  await page.getByRole('button', { name: '下一張' }).click()

  // 同一個字排到最後又出現；這次記得就完成這一輪
  await expect(card.locator('.flash-word')).toHaveText(secondWord)
  await expect(page.getByText('這一輪還剩 1 張')).toBeVisible()
  await page.getByRole('button', { name: /翻面看答案/ }).click()
  await page.keyboard.press('2')
  await page.getByRole('button', { name: '完成這一輪' }).click()

  const done = page.getByRole('status').filter({ hasText: '今天的單字卡複習完了' })
  await expect(done).toBeVisible()
  await expect(done).toContainText('這一輪複習 3 次，記得 2 次。')
  await expect(done).toContainText('下次複習：明天（')

  // 重新整理：沒有今天到期的卡，明確提示並顯示下次到期時間；排程已保存在伺服器
  await page.reload()
  const empty = page.getByRole('status').filter({ hasText: '今天沒有要複習的單字卡' })
  await expect(empty).toBeVisible()
  await expect(empty).toContainText('下次複習：明天（')
  const review = (await (await page.request.get('/api/me/flashcards/review')).json()) as { dueCount: number; totalCount: number }
  expect(review).toMatchObject({ dueCount: 0, totalCount: 2 })
})

test('沒有單字卡時提示怎麼加入；單字卡依成員分開', async ({ page, request, browser }, testInfo) => {
  await signInViaApi(page)
  await page.goto('/review')
  await expect(page.getByRole('heading', { level: 3, name: '還沒有單字卡' })).toBeVisible()
  await expect(page.getByRole('link', { name: '到課程清單挑一課' })).toBeVisible()

  const lesson = await ensureLesson(request, 'cloudberry-garden')
  await addCards(page, lesson.id, ['journal'])
  await page.reload()
  await expect(page.getByRole('article', { name: '單字卡' }).locator('.flash-word')).toHaveText('journal')

  // 另一位成員看不到這張卡
  const other = await browser.newContext({ baseURL: testInfo.project.use.baseURL, locale: 'zh-TW' })
  try {
    const otherPage = await other.newPage()
    await signInViaApi(otherPage)
    await otherPage.goto('/review')
    await expect(otherPage.getByRole('heading', { level: 3, name: '還沒有單字卡' })).toBeVisible()
  } finally {
    await other.close()
  }
})

test('手機深色：卡片與按鈕在畫面內；儲存失敗時顯示原因並可重試', async ({ page, request }, testInfo) => {
  await page.setViewportSize({ width: 390, height: 844 })
  await page.emulateMedia({ colorScheme: 'dark' })
  await signInViaApi(page)
  const lesson = await ensureLesson(request, 'clockwork-fox')
  await addCards(page, lesson.id, ['uncovered'])

  let fail = true
  await page.route('**/api/me/flashcards/*/review', async (route) => {
    if (fail) await route.fulfill({ status: 503, json: { code: 'unavailable', message: '暫時無法儲存複習結果。' } })
    else await route.continue()
  })
  await page.goto('/review')
  await page.getByRole('button', { name: /翻面看答案/ }).click()
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
  if (!process.env.CI) await page.screenshot({ path: testInfo.outputPath('flashcard-back-mobile-dark.png') })

  await page.getByRole('button', { name: /^記得/ }).click()
  await expect(page.getByRole('alert').filter({ hasText: '暫時無法儲存複習結果。' })).toBeVisible()
  fail = false
  await page.getByRole('button', { name: /^記得/ }).click()
  await expect(page.getByRole('status').filter({ hasText: '下次複習：明天（' })).toBeVisible()
  await expect(page.getByRole('alert')).toHaveCount(0)
})
