import { expect, test } from '@playwright/test'
import { ensureLesson, signInViaApi } from './support'

for (const colorScheme of ['light', 'dark'] as const) {
  test(`390px ${colorScheme}：筆記空狀態與統計按鈕不重疊、至少 44px 且無底線`, async ({ page }) => {
    await page.setViewportSize({ width: 390, height: 844 })
    await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' })
    await signInViaApi(page)
    for (const path of ['/notes', '/stats']) {
      await page.goto(path)
      if (path === '/notes') await expect(page.getByRole('heading', { name: '還沒有筆記' })).toBeVisible()
      else await expect(page.getByRole('region', { name: '我的學習統計' })).toHaveAttribute('aria-busy', 'false')
      const button = page.getByRole('link', { name: '前往課程清單', exact: true })
      await expect(button).toBeVisible()
      await page.evaluate(() => document.fonts.ready)
      const metrics = await button.evaluate(el => {
        const bounds = el.getBoundingClientRect()
        return { top: bounds.top, height: bounds.height, previousBottom: el.previousElementSibling!.getBoundingClientRect().bottom, decoration: getComputedStyle(el).textDecorationLine }
      })
      expect(metrics.top).toBeGreaterThanOrEqual(metrics.previousBottom)
      expect(metrics.height).toBeGreaterThanOrEqual(44)
      expect(metrics.decoration).toBe('none')
    }
  })
}

test('共用按鈕在手機與桌機保留搜尋、頭像選單與複習卡片排列', async ({ page }) => {
  await signInViaApi(page)
  await page.emulateMedia({ reducedMotion: 'reduce' })
  for (const width of [390, 1280]) {
    await page.setViewportSize({ width, height: 960 })
    await page.goto('/lessons')
    const review = page.locator('.review-card > .btn')
    await expect(review).toBeVisible()
    const geometry = await review.evaluate(el => {
      const card = el.parentElement!
      const style = getComputedStyle(card)
      return { width: el.getBoundingClientRect().width, available: card.clientWidth - parseFloat(style.paddingLeft) - parseFloat(style.paddingRight) }
    })
    expect(Math.abs(geometry.width - geometry.available)).toBeLessThan(1)
    if (width === 390) await page.getByRole('button', { name: '開啟搜尋', exact: true }).click()
    const search = page.locator('.search-bar:visible')
    const input = await search.locator('input').boundingBox()
    const submit = await search.locator('.btn').boundingBox()
    expect(input).not.toBeNull()
    expect(submit).not.toBeNull()
    expect(submit!.height).toBeGreaterThanOrEqual(44)
    expect(Math.abs(submit!.y - input!.y)).toBeLessThan(1)
    expect(Math.abs(submit!.x - input!.x - input!.width)).toBeLessThan(1)
    await page.getByRole('button', { name: /的頭像選單/ }).click()
    const menu = page.getByRole('group', { name: '成員操作' })
    await expect(menu).toBeVisible()
    const bounds = await menu.boundingBox()
    expect(bounds!.x).toBeGreaterThanOrEqual(0)
    expect(bounds!.x + bounds!.width).toBeLessThanOrEqual(width)
    await expect(menu.getByRole('link', { name: '切換成員' })).toBeVisible()
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
  }
})

test('筆記總覽搜尋與手機兩層編輯，自動儲存保留同課其他回答', async ({ page, request }) => {
  await page.setViewportSize({ width: 390, height: 844 })
  await signInViaApi(page)
  const lesson = await ensureLesson(request, 'cloudberry-garden')
  const url = `/api/me/lessons/${lesson.id}/writing`
  const writing = await (await page.request.get(url)).json()
  const question = writing.questions[0]
  expect((await page.request.put(url, { data: { note: '明天複習 journal', answers: { [question.id]: 'A cloudberry seed.' } } })).ok()).toBe(true)
  await page.goto('/notes')
  await expect(page.getByRole('heading', { name: '我的筆記', exact: true })).toBeVisible()
  await page.getByRole('searchbox', { name: '搜尋筆記' }).fill('journal')
  await expect(page.locator('.note-entry')).toHaveCount(1)
  await page.locator('.note-entry').click()
  const editor = page.getByRole('region', { name: '編輯筆記' })
  await expect(page.getByRole('searchbox', { name: '搜尋筆記' })).toBeHidden()
  // 模擬重新解析後，舊快照仍保留已刪除題目的回答；保存筆記時須排除它。
  await page.route(`**${url}`, async route => {
    if (route.request().method() !== 'GET') return route.continue()
    const response = await route.fetch()
    const data = await response.json()
    await route.fulfill({ response, json: { ...data, answers: { ...data.answers, 999999: '已移除題目的回答' } } })
  })
  await editor.getByLabel('我的筆記', { exact: true }).fill('下次複習 harvest')
  await expect(editor.getByRole('status')).toContainText('已自動儲存')
  const saved = await (await page.request.get(url)).json()
  expect(saved.note).toBe('下次複習 harvest')
  expect(saved.answers[question.id]).toBe('A cloudberry seed.')
  expect(saved.answers['999999']).toBeUndefined()
  await page.getByRole('button', { name: '返回筆記清單' }).click()
  await page.getByRole('searchbox', { name: '搜尋筆記' }).fill('')
  await expect(page.locator('.note-entry')).toHaveCount(2)
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
  await page.reload()
  await expect(page.locator('.note-entry').filter({ hasText: '下次複習 harvest' })).toBeVisible()
})

test('筆記儲存失敗保留草稿並可重試，空白與成員隔離', async ({ page, request }) => {
  await signInViaApi(page)
  const lesson = await ensureLesson(request, 'cloudberry-garden')
  const url = `/api/me/lessons/${lesson.id}/writing`
  await page.request.put(url, { data: { note: '原本的筆記', answers: {} } })
  await page.goto('/notes')
  await page.locator('.note-entry').click()
  await page.route(`**${url}`, async route => route.request().method() === 'PUT' ? route.fulfill({ status: 503, json: { message: '暫時不能儲存，請重試。' } }) : route.continue())
  await page.getByLabel('我的筆記', { exact: true }).fill('保留這份草稿')
  await expect(page.getByRole('alert')).toContainText('暫時不能儲存')
  await expect(page.getByLabel('我的筆記', { exact: true })).toHaveValue('保留這份草稿')
  await page.unroute(`**${url}`)
  await page.getByRole('button', { name: '重試儲存' }).click()
  await expect(page.getByRole('region', { name: '編輯筆記' }).getByRole('status')).toContainText('已自動儲存')
  await signInViaApi(page)
  await page.reload()
  await expect(page.getByRole('heading', { name: '還沒有筆記' })).toBeVisible()
})

test('四段單字卡評分顯示伺服器間隔且保存結果', async ({ page, request }) => {
  await page.setViewportSize({ width: 390, height: 844 })
  await signInViaApi(page)
  const lesson = await ensureLesson(request, 'cloudberry-garden')
  const created = await (await page.request.post(`/api/me/lessons/${lesson.id}/flashcards`, { data: { word: 'journal' } })).json()
  await page.goto('/review')
  await page.getByRole('button', { name: /翻面看答案/ }).click()
  await expect(page.getByRole('button', { name: /^再一次/ })).toContainText('今天再練')
  await expect(page.getByRole('button', { name: /^有點難/ })).toContainText('1 天')
  await expect(page.getByRole('button', { name: /^很簡單/ })).toContainText('7 天')
  let submissions = 0
  page.on('request', request => { if (request.method() === 'POST' && /\/flashcards\/\d+\/review$/.test(request.url())) submissions++ })
  await page.getByRole('button', { name: /^錯題本/ }).click()
  await page.keyboard.press('4')
  await page.getByRole('button', { name: '單字卡', exact: true }).click()
  await page.getByRole('button', { name: /^很簡單/ }).click()
  await expect(page.getByRole('status').filter({ hasText: '間隔 7 天' })).toBeVisible()
  const saved = await (await page.request.get(`/api/me/flashcards?lessonId=${lesson.id}`)).json()
  expect(saved.find((c: { id: number }) => c.id === created.id).intervalDays).toBe(7)
  expect(submissions).toBe(1)
})
