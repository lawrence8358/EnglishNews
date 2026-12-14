import { expect, test } from '@playwright/test'
import { signInViaApi } from './support'

// 開發模式：頁面由 Vite 開發伺服器提供，/api 經 proxy 轉發到後端，畫面一樣看得到 API 狀態
test('開發伺服器把 /api 轉發給後端', async ({ page }) => {
  await signInViaApi(page) // 系統狀態頁要登入
  await page.goto('/status')
  await expect(page.getByText('所有服務運作正常')).toBeVisible()
})
