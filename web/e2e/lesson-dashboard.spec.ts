import { expect, test } from '@playwright/test'
import { ensureLesson, signInViaApi } from './support'

test('閱讀段落保存後，清單可繼續同課同難度同段落', async ({ page, request }) => {
  const lesson = await ensureLesson(request, 'cloudberry-garden')
  await signInViaApi(page)
  await page.goto(`/lessons/${lesson.id}/level-3#paragraph-2`)
  await expect(page.locator('#paragraph-2')).toBeVisible()
  await expect.poll(async () => (await (await page.request.get('/api/me/lessons/dashboard')).json()).continueLesson?.paragraph).toBe(2)
  await page.goto('/lessons')
  const resume = page.getByRole('region', { name: '繼續上次' })
  await expect(resume).toContainText('讀到第 2 段')
  await expect(resume).toContainText(lesson.title)
  await resume.getByRole('link', { name: '繼續閱讀' }).click()
  await expect(page).toHaveURL(new RegExp(`/lessons/${lesson.id}/level-3#paragraph-2$`))
  await expect(page.locator('#paragraph-2')).toBeInViewport()
  await page.locator('#paragraph-1').scrollIntoViewIfNeeded()
  await expect.poll(async () => (await (await page.request.get('/api/me/lessons/dashboard')).json()).continueLesson?.paragraph).toBe(1)
  await page.getByRole('tab', { name: '單字', exact: true }).click()
  await page.getByRole('tab', { name: '閱讀與聽力', exact: true }).click()
  await expect(page.locator('#paragraph-1')).toBeInViewport()
  await expect.poll(async () => (await (await page.request.get('/api/me/lessons/dashboard')).json()).continueLesson?.paragraph).toBe(1)
})

test('清單手機淺深色、摘要與本機圖片失敗佔位', async ({ page, request }) => {
  await ensureLesson(request, 'cloudberry-garden')
  await signInViaApi(page)
  await page.setViewportSize({ width: 390, height: 844 })
  await page.route('**/api/lessons/*/image', route => route.abort())
  for (const colorScheme of ['light', 'dark'] as const) {
    await page.emulateMedia({ colorScheme })
    await page.goto('/lessons')
    await expect(page.getByRole('heading', { name: '今天的複習', exact: true })).toBeVisible()
    await expect(page.getByRole('heading', { name: '這週', exact: true })).toBeVisible()
    await expect(page.locator('.lesson-cover').first()).toHaveAttribute('src', '/images/a03-header-lessons.webp')
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
    expect(await page.locator('.lesson-cover').first().evaluate((el: HTMLImageElement) => el.naturalWidth)).toBeGreaterThan(0)
    await page.getByRole('link', { name: '開始複習', exact: true }).click()
    await expect(page).toHaveURL(/\/review$/)
  }
})

test('學習摘要失敗可以重試，課程清單仍可使用', async ({ page, request }) => {
  await ensureLesson(request, 'cloudberry-garden')
  await signInViaApi(page)
  await page.route('**/api/me/lessons/dashboard', route => route.fulfill({ status: 503, json: { code: 'unavailable', message: '學習摘要暫時無法讀取。' } }))
  await page.goto('/lessons')
  await expect(page.getByRole('alert')).toContainText('學習摘要暫時無法讀取。')
  await expect(page.locator('.lesson-row')).toHaveCount(2)
  await page.unroute('**/api/me/lessons/dashboard')
  await page.getByRole('button', { name: '重試學習摘要' }).click()
  await expect(page.getByRole('heading', { name: '今天的複習', exact: true })).toBeVisible()
})
