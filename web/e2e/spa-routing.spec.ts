import { expect, test } from '@playwright/test'
import { signInViaApi } from './support'

test('直接開啟前端路由與重新整理都不會 404', async ({ page }) => {
  await signInViaApi(page)
  const response = await page.goto('/lessons')
  expect(response?.status()).toBe(200)
  await expect(page.getByRole('heading', { level: 1, name: '課程清單' })).toBeVisible()

  await page.reload()
  await expect(page.getByRole('heading', { level: 1, name: '課程清單' })).toBeVisible()
})

test('選單切換路由，不存在的前端路由顯示找不到頁面', async ({ page }) => {
  await signInViaApi(page)
  await page.goto('/status')
  await page.getByRole('navigation', { name: '主選單' }).getByRole('link', { name: '課程清單' }).click()
  await expect(page).toHaveURL(/\/lessons$/)

  await page.goto('/no/such/page')
  await expect(page.getByRole('heading', { name: '找不到這個頁面' })).toBeVisible()
})

test('不存在的 API 路徑回 404，不會被當成前端路由', async ({ request }) => {
  const response = await request.get('/api/does-not-exist')
  expect(response.status()).toBe(404)
})

test('未登入直接開課程頁網址：導到成員選擇頁，不會閃現課程內容', async ({ page }) => {
  // 沒登入時，任何 /api 內容端點都不能回 200（課程、單字、練習題、媒體）
  const contentResponses: string[] = []
  page.on('response', (response) => {
    const { pathname } = new URL(response.url())
    if (pathname.startsWith('/api/lessons') && response.ok()) contentResponses.push(pathname)
  })

  await page.goto('/lessons/1')
  await expect(page).toHaveURL(/\/members\?redirect=(%2F|\/)lessons(%2F|\/)1$/)
  await expect(page.getByRole('heading', { level: 1, name: /誰要複習|還沒有成員/ })).toBeVisible()

  // 側邊欄與課程頁的內容都沒有出現過
  await expect(page.getByRole('navigation', { name: '主選單' })).toHaveCount(0)
  expect(contentResponses).toEqual([])
})

test('未登入直接呼叫課程內容與媒體 API 一律 401，所有回應都帶 noindex', async ({ request }) => {
  for (const path of ['/api/lessons', '/api/lessons/1', '/api/lessons/1/vocabulary', '/api/lessons/1/audio', '/api/lessons/1/image', '/api/lessons/1/exercises']) {
    const response = await request.get(path)
    expect(response.status(), path).toBe(401)
    expect(response.headers()['x-robots-tag'], path).toBe('noindex, nofollow')
  }

  const robots = await request.get('/robots.txt')
  expect(robots.status()).toBe(200)
  expect(await robots.text()).toContain('Disallow: /')
  expect((await request.get('/')).headers()['x-robots-tag']).toBe('noindex, nofollow')
})

test('未登入開系統狀態頁也導到成員選擇頁', async ({ page }) => {
  await page.goto('/status')
  await expect(page).toHaveURL(/\/members\?redirect=(%2F|\/)status$/)
})
