import { expect, test } from '@playwright/test'
import { ensureLesson, signInViaApi } from './support'

test('錯題本：空狀態、篩選、重練答對兩輪後移出，成員資料隔離', async ({ page, request }, testInfo) => {
  await signInViaApi(page)
  const lesson = await ensureLesson(request, 'cloudberry-garden')
  const all = await (await page.request.get(`/api/lessons/${lesson.id}/exercises`)).json()
  const exercise = all.exercises.find((e: { kind: string }) => e.kind === 'verb-tense')
  const probe = await (await page.request.post(`/api/me/exercises/${exercise.id}/attempts`, { data: { responses: exercise.questions.map(() => '') } })).json()
  await signInViaApi(page)
  await page.goto('/review')
  // 同頁還有單字卡複習區，狀態訊息只認錯題本區塊
  const mistakes = page.getByRole('region', { name: '錯題本' })
  await expect(page.getByRole('heading', { name: '目前沒有錯題' })).toBeVisible()
  await expect(page.getByRole('combobox', { name: '課程', exact: true })).toHaveValue('')
  await expect(page.getByRole('combobox', { name: '題型', exact: true })).toHaveValue('')
  const responses = probe.results.map((r: { answers: string[] }) => r.answers[0])
  const correct = responses[0]
  responses[0] = 'wrong'
  await page.request.post(`/api/me/exercises/${exercise.id}/attempts`, { data: { responses } })
  await page.reload()
  await page.getByRole('combobox', { name: '課程', exact: true }).selectOption(String(lesson.id))
  await page.getByRole('combobox', { name: '題型', exact: true }).selectOption('verb-tense')
  await expect(mistakes.getByRole('status')).toContainText('共 1 題待複習')
  for (let round = 1; round <= 2; round++) {
    await page.getByRole('button', { name: '只練錯題', exact: true }).click()
    await expect(page.getByLabel('你的答案')).toBeFocused()
    await page.getByLabel('你的答案').fill(correct)
    await page.getByRole('button', { name: '對答案', exact: true }).click()
    await expect(mistakes.getByRole('status')).toContainText(`連續答對 ${round} / 2 次`)
    if (round === 2) await expect(mistakes.getByRole('status')).toContainText('已移出錯題本')
    if (!process.env.CI) await page.screenshot({ path: testInfo.outputPath(`mistake-round-${round}.png`), fullPage: true })
    await page.getByRole('button', { name: '完成本輪' }).click()
    await expect(page.getByRole('heading', { name: '錯題本', exact: true })).toBeVisible()
    const stats = await (await page.request.get('/api/me/stats')).json()
    expect(stats.overallAccuracy).toBe(Math.round(1000 * (responses.length - 1 + round) / (responses.length + round)) / 10)
  }
  await expect(page.getByRole('heading', { name: '目前沒有錯題' })).toBeVisible()
  await expect(page.getByRole('combobox', { name: '課程', exact: true })).toHaveValue('')
  await expect(page.getByRole('combobox', { name: '題型', exact: true })).toHaveValue('')
  await page.setViewportSize({ width: 390, height: 844 })
  if (!process.env.CI) await page.screenshot({ path: testInfo.outputPath('mistakes-empty-mobile.png'), fullPage: true })
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
  expect(await (await page.request.get('/api/me/mistakes')).json()).toEqual([])
})
