import { expect, test } from '@playwright/test'
import { ensureLesson as ensureSyncedLesson, signInViaApi, openPractice } from './support'
import type { APIRequestContext } from '@playwright/test'

/** 平行的測試共用同一個站台：別的測試的同步還在跑時課程已經列出，要等這一課的練習整理好才開始。 */
async function ensureLesson(request: APIRequestContext, slug: string) {
  const lesson = await ensureSyncedLesson(request, slug)
  await expect
    .poll(async () => ((await (await request.get(`/api/lessons/${lesson.id}/exercises`)).json()) as { status: string }).status, { timeout: 60_000 })
    .toBe('Ready')
  return lesson
}

// 拼字與聽寫（#13）：站台由管理員從假原站（tests/fixtures/source-site 的虛構樣本）同步課程後，
// 在「拼字與聽寫」分頁做聽寫 10 句、聽音拼字、去掉字母還原：播放單句音檔、要提示、對答案、看到錯字標示；
// 作答結果與錯題依成員保存。

test('聽寫：播放一句、要提示、打一句並對答案，錯字被標出來，另一句全對', async ({ page, request }, testInfo) => {
  await signInViaApi(page)
  const lesson = await ensureLesson(request, 'cloudberry-garden')

  await page.goto(`/lessons/${lesson.id}`)
  await openPractice(page, '拼字與聽寫')
  const panel = page.getByRole('tabpanel', { name: '練習', exact: true })
  await expect(panel.getByRole('button', { name: '聽寫 10 句' })).toHaveAttribute('aria-pressed', 'true')
  await expect(panel.getByRole('textbox')).toHaveCount(10)
  // 題目不含答案：畫面上看不到答案句
  await expect(panel).not.toContainText('brass flute')

  // 每一句可以播放（音檔是本站提供的本機檔案），再按一次可以重播
  const played = page.waitForResponse((r) => /\/api\/exercises\/\d+\/questions\/0\/audio$/.test(r.url()) && r.status() < 300)
  await panel.getByRole('button', { name: '播放第 1 句' }).click()
  await played
  await expect(panel.getByRole('button', { name: /^(暫停|重播)第 1 句$/ })).toBeVisible()

  // 提示：每按一次多露出一個字母
  await panel.getByRole('button', { name: '提示：第 2 句' }).click()
  await expect(panel.locator('.hint-body')).toHaveText('T__ b_____ c______ a b___ w_______ c__.')
  await panel.getByRole('button', { name: '再多一點：第 2 句' }).click()
  await expect(panel.locator('.hint-body')).toHaveText('Th_ be____ ca_____ a bl__ wa______ ca_.')

  // 第 1 句拼錯一個字、不打標點；第 2 句全對（小寫、沒有標點）
  await panel.getByRole('textbox', { name: '第 1 句' }).fill("a rooftop greenhouse was described in the town journa")
  await page.keyboard.press('Enter')
  await expect(panel.getByRole('textbox', { name: '第 2 句' })).toBeFocused()
  await page.keyboard.type('the beetle carried a blue watering can')
  await expect(panel).toContainText('已填 2 / 10 句')
  if (!process.env.CI) await page.screenshot({ path: testInfo.outputPath('dictation-answering.png'), fullPage: true })

  const submitted = page.waitForResponse((r) => /\/api\/me\/exercises\/\d+\/attempts$/.test(r.url()) && r.request().method() === 'POST')
  await panel.getByRole('button', { name: '對答案' }).click()
  expect((await submitted).status()).toBe(200)

  const score = panel.getByRole('status').filter({ hasText: '答對' })
  await expect(score).toContainText('答對 1 / 10')
  await expect(score).toContainText('錯的 9 題已加入錯題')
  await expect(score).toBeFocused()
  // 錯字標出來：拼錯的字被劃掉、旁邊是正確的字
  const first = panel.locator('.row').nth(0)
  await expect(first.locator('.w-wrong')).toHaveText('journa')
  await expect(first.locator('.w-fix')).toHaveText('journal')
  await expect(panel.getByRole('textbox', { name: '第 1 句' })).toHaveAccessibleDescription('答錯，journa 應為 journal')
  await expect(panel.getByRole('textbox', { name: '第 2 句' })).toHaveAccessibleDescription('答對')
  await expect(panel.locator('.row.is-right')).toHaveCount(1)
  await expect(panel.getByRole('textbox', { name: '第 2 句' })).toHaveAttribute('readonly', '')
  if (!process.env.CI) await page.screenshot({ path: testInfo.outputPath('dictation-checked.png'), fullPage: true })

  // 錯題依成員保存；離開再回來看得到上次結果
  const mistakes = (await (await page.request.get('/api/me/mistakes')).json()) as { kind: string }[]
  expect(mistakes).toHaveLength(9)
  expect(mistakes.every((m) => m.kind === 'dictation')).toBe(true)
  await page.reload()
  await openPractice(page, '拼字與聽寫')
  await expect(panel.getByRole('status').filter({ hasText: '答對' })).toContainText('答對 1 / 10')
  await expect(first.locator('.w-wrong')).toHaveText('journa')

  // 只改錯的：答對的鎖住，錯的清空重填
  await panel.getByRole('button', { name: '只改錯的' }).click()
  await expect(panel.getByRole('textbox', { name: '第 1 句' })).toBeFocused()
  await expect(panel.getByRole('textbox', { name: '第 2 句' })).toHaveValue('the beetle carried a blue watering can')
})

test('聽音拼字：播放音檔、拼字、對答案', async ({ page, request }) => {
  await signInViaApi(page)
  const lesson = await ensureLesson(request, 'cloudberry-garden')
  await page.goto(`/lessons/${lesson.id}`)
  await openPractice(page, '拼字與聽寫')
  const panel = page.getByRole('tabpanel', { name: '練習', exact: true })

  await panel.getByRole('button', { name: '聽音拼字 12 字' }).click()
  await expect(panel.getByRole('button', { name: '聽音拼字 12 字' })).toHaveAttribute('aria-pressed', 'true')
  await expect(panel.getByLabel('聽音拼字音檔')).toHaveAttribute('src', /\/api\/exercises\/\d+\/audio$/)
  await expect(panel.getByRole('textbox')).toHaveCount(12)
  await expect(panel).toContainText('Write the word')
  await expect(panel).toContainText('from the story.')

  await panel.getByRole('button', { name: '提示：第 1 題' }).click()
  await expect(panel.locator('.hint-body')).toHaveText('j______')
  await panel.getByRole('textbox', { name: '第 1 題' }).fill('journal')
  await page.keyboard.press('Enter')
  await page.keyboard.type('ministar')
  await panel.getByRole('button', { name: '對答案' }).click()

  const score = panel.getByRole('status').filter({ hasText: '答對' })
  await expect(score).toContainText('答對 1 / 12')
  await expect(panel.getByRole('textbox', { name: '第 1 題' })).toHaveAccessibleDescription('答對')
  await expect(panel.getByRole('textbox', { name: '第 2 題' })).toHaveAccessibleDescription('答錯，正確答案：messenger')
  await expect(panel.locator('.row.is-wrong').nth(0)).toContainText('messenger')
})

test('去掉字母還原：看到只剩標點與字數的句子，聽課文還原一句並對答案', async ({ page, request }, testInfo) => {
  await signInViaApi(page)
  const lesson = await ensureLesson(request, 'cloudberry-garden')
  await page.goto(`/lessons/${lesson.id}`)
  await openPractice(page, '拼字與聽寫')
  const panel = page.getByRole('tabpanel', { name: '練習', exact: true })

  await panel.getByRole('button', { name: '去掉字母還原' }).click()
  await expect(panel.getByLabel('課文音檔')).toHaveAttribute('src', /\/api\/lessons\/\d+\/audio\/medium-american$/)
  await panel.getByRole('button', { name: '英國口音' }).click()
  await expect(panel.getByLabel('課文音檔')).toHaveAttribute('src', /\/audio\/medium-british$/)
  const mask = panel.locator('.mask').first()
  await expect(mask).toContainText("* ******* **********")
  await expect(mask).not.toContainText('Cloudberry')

  await panel.getByRole('textbox', { name: /^第 1 句，共 \d+ 個字$/ }).fill("A rooftop greenhouse has been called Cloudberry by a warm town journal.")
  await panel.getByRole('textbox', { name: /^第 2 句/ }).fill('Its roof covered a tower of oak seed boxs')
  await panel.getByRole('button', { name: '對答案' }).click()

  const score = panel.getByRole('status').filter({ hasText: '答對' })
  await expect(score).toContainText('答對 1 /')
  await expect(panel.locator('.row').nth(0).locator('.w-wrong, .w-extra, .w-missing')).toHaveCount(0)
  await expect(panel.locator('.row').nth(1).locator('.w-wrong')).toHaveText('boxs')
  await expect(panel.locator('.row').nth(1).locator('.w-fix')).toHaveText('boxes')
  if (!process.env.CI) await page.screenshot({ path: testInfo.outputPath('no-letters-checked.png'), fullPage: true })
})

test('手機上聽寫作答與對答案不會橫向溢出', async ({ page, request }, testInfo) => {
  await page.setViewportSize({ width: 390, height: 844 })
  await page.emulateMedia({ colorScheme: 'dark' })
  await signInViaApi(page)
  const lesson = await ensureLesson(request, 'clockwork-fox')
  await page.goto(`/lessons/${lesson.id}`)
  await openPractice(page, '拼字與聽寫')
  const panel = page.getByRole('tabpanel', { name: '練習', exact: true })
  await panel.getByRole('textbox', { name: '第 1 句' }).fill('a very long and quite wrong sentence that goes on and on and on for a while to test wrapping on a narrow screen')
  await panel.getByRole('button', { name: '提示：第 1 句' }).click()
  await panel.getByRole('button', { name: '對答案' }).click()
  await expect(panel.getByRole('status').filter({ hasText: '答對' })).toContainText('答對 0 / 10')
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
  if (!process.env.CI) await page.screenshot({ path: testInfo.outputPath('dictation-mobile.png'), fullPage: true })

  await panel.getByRole('button', { name: '去掉字母還原' }).click()
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
})
