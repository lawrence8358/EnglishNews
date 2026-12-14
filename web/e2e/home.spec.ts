import { expect, test } from '@playwright/test'
import { signInViaApi } from './support'

test('首頁呼叫健康檢查並顯示 API 回傳的狀態', async ({ page }) => {
  await signInViaApi(page)
  await page.goto('/status')

  await expect(page.getByRole('heading', { level: 1, name: '系統狀態' })).toBeVisible()
  await expect(page.getByText('所有服務運作正常')).toBeVisible()

  const rows = page.getByRole('term')
  await expect(rows).toHaveText(['API 服務', '資料庫', '排程'])
  await expect(page.getByRole('definition')).toHaveText(['正常', '正常', '運作中'])
  await expect(page.getByText(/^網站版本 \d+\.\d+\.\d+/)).toBeVisible()
})

test('前端與 API 在同一個 origin，不經 CORS', async ({ page, baseURL }) => {
  await signInViaApi(page)
  const healthRequest = page.waitForRequest((request) => new URL(request.url()).pathname === '/api/health')
  await page.goto('/status')

  const request = await healthRequest
  expect(new URL(request.url()).origin).toBe(new URL(baseURL!).origin)
  const response = await request.response()
  expect(response?.status()).toBe(200)
  expect(await response?.headerValue('access-control-allow-origin')).toBeNull()
})

test('API 無法使用時顯示錯誤並可重新檢查', async ({ page }) => {
  await signInViaApi(page)
  await page.route('**/api/health', (route) => route.fulfill({ status: 500, body: 'boom' }))
  await page.goto('/status')

  await expect(page.getByRole('alert')).toContainText('無法連線到 API')

  await page.unroute('**/api/health')
  await page.getByRole('button', { name: '重新檢查' }).click()
  await expect(page.getByText('所有服務運作正常')).toBeVisible()
})
