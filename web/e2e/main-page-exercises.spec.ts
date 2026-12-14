import { expect, test } from '@playwright/test'
import { ensureLesson, openPractice, signInViaApi } from './support'

// 主課程頁練習（#14）：站台由管理員從假原站（tests/fixtures/source-site 的虛構樣本，含 PDF）同步課程後，
// 在單字分頁做單字配對（答案取自 PDF 的 ANSWERS）、在練習分頁做聽力選擇題（答案由課文推出），對答案、看到對錯與錯題。

test('單字配對：選出解釋、對答案，錯的附上正確答案並加入錯題', async ({ page, request }, testInfo) => {
  await signInViaApi(page)
  const lesson = await ensureLesson(request, 'cloudberry-garden')

  await page.goto(`/lessons/${lesson.id}`)
  await page.getByRole('tab', { name: '單字', exact: true }).click()
  const panel = page.getByRole('region', { name: '單字練習' })
  await expect(panel.getByRole('button', { name: '單字配對' })).toHaveAttribute('aria-pressed', 'true')
  await expect(panel.getByRole('button', { name: '同義字配對' })).toBeVisible()
  await expect(panel.getByRole('button', { name: '片語配對' })).toBeVisible()
  await expect(panel.getByRole('combobox')).toHaveCount(14)

  // PDF：1. a 2. b 3. c …；第 2 題故意選錯，其餘留白
  await panel.getByRole('combobox', { name: 'journal' }).selectOption({ label: 'a. A small publication read by the villagers.' })
  await panel.getByRole('combobox', { name: 'messenger' }).selectOption({ label: 'a. A small publication read by the villagers.' })
  await panel.getByRole('combobox', { name: 'harvest', exact: true }).selectOption({ label: 'c. The way the garden shares its supplies.' })
  await expect(panel).toContainText('已作答 3 / 14 題')
  if (!process.env.CI) await page.screenshot({ path: testInfo.outputPath('vocabulary-match-answering.png'), fullPage: true })

  const submitted = page.waitForResponse((r) => /\/api\/me\/exercises\/\d+\/attempts$/.test(r.url()) && r.request().method() === 'POST')
  await panel.getByRole('button', { name: '對答案' }).click()
  expect((await submitted).status()).toBe(200)

  const score = panel.getByRole('status').filter({ hasText: '答對' })
  await expect(score).toContainText('答對 2 / 14')
  await expect(score).toContainText('錯的 12 題已加入錯題')
  await expect(score).toBeFocused()
  await expect(panel.locator('.match-row.is-right')).toHaveCount(2)
  await expect(panel.getByRole('combobox', { name: 'messenger' })).toHaveAccessibleDescription(/答錯，正確答案\s*b\. A visitor who helps look after town affairs\./)
  await expect(panel.getByRole('combobox', { name: 'journal' })).toBeDisabled()
  if (!process.env.CI) await page.screenshot({ path: testInfo.outputPath('vocabulary-match-checked.png'), fullPage: true })

  const mistakes = (await (await page.request.get('/api/me/mistakes')).json()) as { kind: string; prompt: string; answers: string[] }[]
  expect(mistakes).toHaveLength(12)
  expect(mistakes.find((m) => m.prompt === 'messenger')).toMatchObject({ kind: 'vocabulary-match', answers: ['A visitor who helps look after town affairs.'] })

  // 只改錯的：答對的鎖住，改完再對一次
  await panel.getByRole('button', { name: '只改錯的' }).click()
  const covered = panel.getByRole('combobox', { name: 'messenger' })
  await expect(covered).toBeFocused()
  await covered.selectOption({ label: 'b. A visitor who helps look after town affairs.' })
  await expect(panel.getByRole('combobox', { name: 'journal' })).toBeDisabled()
  await panel.getByRole('button', { name: '對答案' }).click()
  await expect(score).toContainText('答對 3 / 14')

  // 離開再回來仍看得到結果
  await page.reload()
  await page.getByRole('tab', { name: '單字', exact: true }).click()
  await expect(panel.getByRole('status').filter({ hasText: '答對' })).toContainText('答對 3 / 14')
})

test('聽力選擇題：選出聽到的答案、對答案，看到對錯', async ({ page, request }, testInfo) => {
  await signInViaApi(page)
  const lesson = await ensureLesson(request, 'cloudberry-garden')

  await page.goto(`/lessons/${lesson.id}`)
  await openPractice(page, '聽力練習')
  const panel = page.getByRole('region', { name: '聽力練習' })
  await expect(panel.getByRole('button', { name: '聽力選擇題' })).toHaveAttribute('aria-pressed', 'true')
  await expect(panel.getByRole('button', { name: '聽力填空' })).toBeVisible()
  await expect(panel.getByRole('group')).toHaveCount(11) // 10 題＋練習種類切換

  const first = panel.getByRole('group', { name: /A rooftop greenhouse has been/ })
  await first.getByRole('radio', { name: 'called Cloudberry by a warm town journal.', exact: true }).check({ force: true })
  const sixth = panel.getByRole('group', { name: /The beetle/ })
  await sixth.getByRole('radio', { name: 'a purple umbrella' }).check({ force: true })
  await expect(panel).toContainText('已作答 2 / 10 題')
  if (!process.env.CI) await page.screenshot({ path: testInfo.outputPath('listening-choice-answering.png'), fullPage: true })

  await panel.getByRole('button', { name: '對答案' }).click()
  const score = panel.getByRole('status').filter({ hasText: '答對' })
  await expect(score).toContainText('答對 1 / 10')
  await expect(score).toContainText('錯的 9 題已加入錯題')
  await expect(first).toContainText('答對')
  await expect(sixth).toContainText('答錯，正確答案')
  await expect(sixth.locator('.fix')).toHaveText('whispered: "Please water the moonflowers before breakfast."')
  await expect(sixth.getByRole('radio', { name: 'a purple umbrella' })).toBeDisabled()
  if (!process.env.CI) await page.screenshot({ path: testInfo.outputPath('listening-choice-checked.png'), fullPage: true })

  // 聽力填空也在同一區塊：12 格嵌在課文裡
  await panel.getByRole('button', { name: '聽力填空' }).click()
  await expect(panel.getByRole('textbox')).toHaveCount(12)
  await expect(panel).toContainText("A rooftop greenhouse has been")
})

test('手機深色：配對題與選擇題作答、對答案不會橫向溢出', async ({ page, request }, testInfo) => {
  await page.setViewportSize({ width: 390, height: 844 })
  await page.emulateMedia({ colorScheme: 'dark' })
  await signInViaApi(page)
  const lesson = await ensureLesson(request, 'clockwork-fox')

  await page.goto(`/lessons/${lesson.id}`)
  await page.getByRole('tab', { name: '單字', exact: true }).click()
  const vocabulary = page.getByRole('region', { name: '單字練習' })
  await vocabulary.getByRole('button', { name: '同義字配對' }).click()
  await vocabulary.getByRole('combobox', { name: 'preparing' }).selectOption({ label: 'b. planning' })
  await vocabulary.getByRole('button', { name: '對答案' }).click()
  await expect(vocabulary.getByRole('status').filter({ hasText: '答對' })).toContainText('答對 1 / 10')
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(390)
  await vocabulary.getByRole('combobox', { name: 'preparing' }).scrollIntoViewIfNeeded()
  if (!process.env.CI) await page.screenshot({ path: testInfo.outputPath('synonym-match-mobile-dark.png') })

  await openPractice(page, '閱讀練習')
  const reading = page.getByRole('region', { name: '閱讀練習' })
  await expect(reading.getByRole('button', { name: '是非題' })).toHaveAttribute('aria-pressed', 'true')
  const first = reading.getByRole('group', { name: /The clockwork fox lives above the moon/ })
  await first.getByRole('radio', { name: 'False' }).check({ force: true })
  await reading.getByRole('button', { name: '對答案' }).click()
  await expect(reading.getByRole('status').filter({ hasText: '答對' })).toContainText('答對 1 / 8')
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(390)
  await first.scrollIntoViewIfNeeded()
  if (!process.env.CI) await page.screenshot({ path: testInfo.outputPath('true-false-mobile-dark.png') })
})
