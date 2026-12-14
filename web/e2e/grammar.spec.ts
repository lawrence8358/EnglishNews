import { expect, test } from '@playwright/test'
import { ensureLesson, signInViaApi, openPractice } from './support'

// 練習題主幹（#10）：站台由管理員從假原站（tests/fixtures/source-site 的虛構樣本）同步課程後，
// 在文法分頁做動詞時態填空、對答案、看到對錯；作答結果與錯題依成員保存，課程清單的進度依練習完成度計算。

test('動詞時態填空：作答、對答案、看到對錯，離開再回來仍看得到結果，進度變成進行中', async ({ page, request }, testInfo) => {
  await signInViaApi(page)
  const lesson = await ensureLesson(request, 'cloudberry-garden')

  await page.goto('/lessons')
  const row = page.locator('.lesson-row', { hasText: 'Cloudberry' })
  await expect(row).toContainText('還沒開始')

  await page.goto(`/lessons/${lesson.id}`)
  await openPractice(page, '文法')
  const panel = page.getByRole('tabpanel', { name: '練習', exact: true })
  await expect(panel.getByRole('button', { name: '動詞時態填空' })).toHaveAttribute('aria-pressed', 'true')
  await expect(panel).toContainText("A rooftop greenhouse has been")
  // 題目不含答案：畫面上只有原形動詞提示
  await expect(panel.getByText('(call)')).toBeVisible()
  await expect(panel.getByRole('textbox')).toHaveCount(20)

  await panel.getByRole('textbox', { name: '第 1 格，動詞 call' }).fill('called')
  await page.keyboard.press('Enter')
  // Enter 跳到下一格
  await expect(panel.getByRole('textbox', { name: '第 2 格，動詞 cover' })).toBeFocused()
  await page.keyboard.type('Covered')
  await panel.getByRole('textbox', { name: '第 3 格，動詞 be' }).fill('was')
  await expect(panel).toContainText('已填 3 / 20 格')
  if (!process.env.CI) await page.screenshot({ path: testInfo.outputPath('grammar-answering.png'), fullPage: true })

  const submitted = page.waitForResponse((r) => /\/api\/me\/exercises\/\d+\/attempts$/.test(r.url()) && r.request().method() === 'POST')
  await panel.getByRole('button', { name: '對答案' }).click()
  expect((await submitted).status()).toBe(200)

  const score = panel.getByRole('status').filter({ hasText: '答對' })
  await expect(score).toContainText('答對 2 / 20')
  await expect(score).toContainText('錯的 18 題已加入錯題')
  await expect(score).toBeFocused()
  // 對的與錯的格子各自標示；錯的附上正確答案
  await expect(panel.getByRole('textbox', { name: '第 1 格，動詞 call' })).toHaveAccessibleDescription('答對')
  await expect(panel.getByRole('textbox', { name: '第 3 格，動詞 be' })).toHaveAccessibleDescription('答錯，正確答案：is')
  await expect(panel.locator('.gap.is-right')).toHaveCount(2)
  await expect(panel.locator('.gap.is-wrong')).toHaveCount(18)
  await expect(panel.getByRole('textbox', { name: '第 1 格，動詞 call' })).toHaveAttribute('readonly', '')
  if (!process.env.CI) await page.screenshot({ path: testInfo.outputPath('grammar-checked.png'), fullPage: true })

  // 答錯的題目自動成為這位成員的錯題
  const mistakes = (await (await page.request.get('/api/me/mistakes')).json()) as { position: number; answers: string[] }[]
  expect(mistakes).toHaveLength(18)
  expect(mistakes.find((m) => m.position === 2)?.answers).toEqual(['is'])

  // 只改錯的：答對的鎖住保留，錯的清空，改完再對一次
  await panel.getByRole('button', { name: '只改錯的' }).click()
  const third = panel.getByRole('textbox', { name: '第 3 格，動詞 be' })
  await expect(third).toBeFocused()
  await expect(third).toHaveValue('')
  await expect(panel.getByRole('textbox', { name: '第 1 格，動詞 call' })).toHaveValue('called')
  await third.fill('is')
  await panel.getByRole('button', { name: '對答案' }).click()
  await expect(score).toContainText('答對 3 / 20')

  // 離開再回來：重新載入頁面仍看得到上次的作答與對錯
  await page.reload()
  await openPractice(page, '文法')
  await expect(panel.getByRole('status').filter({ hasText: '答對' })).toContainText('答對 3 / 20')
  await expect(panel.getByRole('textbox', { name: '第 3 格，動詞 be' })).toHaveValue('is')
  await expect(panel.getByRole('textbox', { name: '第 3 格，動詞 be' })).toHaveAccessibleDescription('答對')

  // 課程清單的進度依練習完成度：做過一種練習，仍有其他題型未完成
  // 捨入規則由後端負責；這裡驗證清單呈現 API 的進度，不在 JavaScript 重算。
  const lessons = await (await page.request.get('/api/me/lessons')).json()
  const progress = lessons.find((item: { id: number }) => item.id === lesson.id).progress as number
  expect(progress).toBeGreaterThan(0)
  expect(progress).toBeLessThan(100)
  await page.getByRole('link', { name: '回到課程清單' }).click()
  await expect(row).toContainText(`練習 ${progress}%`)
  await expect(row.getByRole('progressbar')).toHaveAttribute('value', String(progress))
})

test('另一位成員看不到別人的作答結果', async ({ page, request }) => {
  await signInViaApi(page)
  const lesson = await ensureLesson(request, 'cloudberry-garden')
  await page.goto(`/lessons/${lesson.id}`)
  await openPractice(page, '文法')
  const panel = page.getByRole('tabpanel', { name: '練習', exact: true })
  await panel.getByRole('textbox', { name: '第 1 格，動詞 call' }).fill('called')
  await panel.getByRole('button', { name: '對答案' }).click()
  await expect(panel.getByRole('status').filter({ hasText: '答對' })).toContainText('答對 1 / 20')

  await signInViaApi(page)
  await page.reload()
  await openPractice(page, '文法')
  await expect(panel.getByRole('button', { name: '對答案' })).toBeEnabled()
  await expect(panel.getByRole('textbox', { name: '第 1 格，動詞 call' })).toHaveValue('')
  await expect(panel.locator('.gap.is-right, .gap.is-wrong')).toHaveCount(0)
})

test('解析不到答案的練習顯示「此題沒有答案」，不能對答案', async ({ page, request }) => {
  await signInViaApi(page)
  const lesson = await ensureLesson(request, 'cloudberry-garden')
  await page.route(`**/api/lessons/${lesson.id}/exercises`, async (route) => {
    const response = await route.fetch()
    const body = await response.json()
    body.exercises = body.exercises.map((e: { hasAnswers: boolean }) => ({ ...e, hasAnswers: false }))
    await route.fulfill({ response, json: body })
  })
  await page.goto(`/lessons/${lesson.id}`)
  await openPractice(page, '文法')
  const panel = page.getByRole('tabpanel', { name: '練習', exact: true })
  await expect(panel.getByRole('heading', { name: '此題沒有答案' })).toBeVisible()
  await expect(panel.getByRole('button', { name: '對答案' })).toBeDisabled()
})

test('手機上作答與對答案不會橫向溢出', async ({ page, request }, testInfo) => {
  await page.setViewportSize({ width: 390, height: 844 })
  await page.emulateMedia({ colorScheme: 'dark' })
  await signInViaApi(page)
  const lesson = await ensureLesson(request, 'clockwork-fox')
  await page.goto(`/lessons/${lesson.id}`)
  await openPractice(page, '文法')
  const panel = page.getByRole('tabpanel', { name: '練習', exact: true })
  await panel.getByRole('textbox', { name: '第 1 格，動詞 uncover' }).fill('uncovered')
  await panel.getByRole('textbox', { name: '第 2 格，動詞 prepare' }).fill('opted')
  await panel.getByRole('button', { name: '對答案' }).click()
  await expect(panel.getByRole('status').filter({ hasText: '答對' })).toContainText('答對 1 / 20')
  await expect(panel.getByRole('textbox', { name: '第 2 格，動詞 prepare' })).toHaveAccessibleDescription('答錯，正確答案：preparing')
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
  if (!process.env.CI) await page.screenshot({ path: testInfo.outputPath('grammar-mobile.png'), fullPage: true })
})
