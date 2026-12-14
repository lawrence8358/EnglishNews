import { expect, test } from '@playwright/test'
import { ensureLesson, signInViaApi } from './support'

test('個人統計由實際作答累積，手機與桌面皆可讀', async ({ page, request }, testInfo) => {
  await signInViaApi(page)
  await page.goto('/stats')
  const stats = page.getByRole('region', { name: '我的學習統計' })
  await expect(stats).toContainText('還沒有作答紀錄')
  const lesson = await ensureLesson(request, 'cloudberry-garden')
  const data = await (await request.get(`/api/lessons/${lesson.id}/exercises`)).json()
  const exercise = data.exercises.find((e: { kind: string }) => e.kind === 'verb-tense')
  const answers = Array(exercise.questions.length).fill('')
  answers[0] = 'called'
  expect((await page.request.post(`/api/me/exercises/${exercise.id}/attempts`, { data: { responses: answers } })).ok()).toBeTruthy()
  await page.reload()
  await expect(stats.locator('.stat-card strong').nth(0)).toHaveText('1 天')
  await expect(stats.locator('.stat-card strong').nth(1)).toHaveText('5%')
  await expect(stats.locator('.day')).toHaveCount(84)
  await expect(stats.getByRole('progressbar', { name: '動詞時態' })).toHaveAttribute('value', '5')
  if (!process.env.CI) await page.screenshot({ path: testInfo.outputPath('stats-desktop.png'), fullPage: true })
  await page.setViewportSize({ width: 390, height: 844 })
  await expect(stats).toBeVisible()
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBeTruthy()
  if (!process.env.CI) await page.screenshot({ path: testInfo.outputPath('stats-mobile.png'), fullPage: true })
  await signInViaApi(page)
  await page.goto('/stats')
  await expect(stats).toContainText('還沒有作答紀錄')
  await expect(stats.locator('.stat-card strong').nth(0)).toHaveText('0 天')
})

test('統計載入失敗時可重試', async ({ page }) => {
  await signInViaApi(page)
  await page.route('**/api/me/stats', route => route.fulfill({ status: 503, contentType: 'application/json', body: '{}' }))
  await page.goto('/stats')
  await expect(page.getByRole('alert')).toBeVisible()
  await page.unroute('**/api/me/stats')
  await page.getByRole('button', { name: '重新載入統計' }).click()
  await expect(page.getByText('還沒有作答紀錄，從一課練習開始累積。')).toBeVisible()
})
