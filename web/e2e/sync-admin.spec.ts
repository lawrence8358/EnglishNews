import { expect, test } from '@playwright/test'
import { signInAdminViaApi } from './support'

// 排程管理（#9）：站台的原站指向假原站（e2e/fake-origin.mjs，讀樣本檔、每個請求延遲 100 ms），
// 其中 copper-bells 固定抓取失敗。這組測試共用同一個資料庫，所以不假設「一開始是空的」。
test.describe.configure({ mode: 'serial' })

// 排程管理只給管理員：每個測試先以 E2E 管理員登入
test.beforeEach(async ({ page }) => {
  await signInAdminViaApi(page)
})

const rows = (page: import('@playwright/test').Page) => page.locator('[data-testid="sync-runs"] tbody tr')

test('補抓舊課程：選月份觸發，紀錄標示補抓；不合法的月份被擋下', async ({ page }) => {
  test.setTimeout(120_000)
  await page.goto('/admin/sync')
  await expect(page.getByRole('heading', { level: 2, name: '補抓舊課程' })).toBeVisible()
  const before = await page.locator('[data-run-id]').count()

  // 沒選月份：提示，不會開始補抓
  const notice = page.getByTestId('backfill-notice')
  await page.getByLabel('要補抓的月份').fill('')
  await page.getByTestId('backfill-now').click()
  await expect(page.locator('[data-run-id]')).toHaveCount(before)

  // 未來的月份：API 拒絕並提示（輸入框有 max，這裡直接填值繞過瀏覽器的檢查）
  await page.getByLabel('要補抓的月份').fill('2999-01')
  await page.getByRole('form', { name: '補抓舊課程' }).evaluate((form: HTMLFormElement) => form.setAttribute('novalidate', ''))
  await page.getByTestId('backfill-now').click()
  await expect(page.getByTestId('backfill-error')).toContainText('還沒到')
  await expect(page.locator('[data-run-id]')).toHaveCount(before)

  // 選 2026 年 11 月：同步中、完成後多一筆「補抓」紀錄（原站的 copper-bells 固定失敗，其餘六課新增）
  await page.getByLabel('要補抓的月份').fill('2026-11')
  await page.getByTestId('backfill-now').click()
  await expect(notice).toContainText('已開始補抓 2026 年 11 月')
  await expect(page.getByTestId('backfill-error')).toBeHidden()
  await expect(page.locator('[data-run-id]')).toHaveCount(before + 1)
  const latest = rows(page).first()
  await expect(latest).toContainText('補抓')
  await expect(latest).toContainText('部分失敗', { timeout: 90_000 })
  await expect(latest).toContainText('2026 年 11 月：新增 6 課')
  await expect(latest.getByText('1 項失敗', { exact: true })).toBeVisible()
  await expect(latest.getByText('2611/261123-copper-bells.html')).toBeVisible()

  // 已下載課程數也更新了
  await expect(page.locator('.facts')).toContainText('6 課')
})

test('按立即同步：顯示同步中、再按被擋下、完成後直接顯示失敗原因與處理方式', async ({ page }) => {
  // 假原站每個請求延遲 300 ms，而每一課要抓的練習頁隨題型增加（每新增一種練習，整個同步多幾秒）
  test.setTimeout(120_000)
  await page.goto('/admin/sync')
  await expect(page.getByRole('heading', { level: 1, name: '排程管理' })).toBeVisible()
  await expect(page.getByTestId('sync-now')).toHaveText('立即同步')
  const before = await page.locator('[data-run-id]').count()

  await page.getByTestId('sync-now').click()

  // 執行中：按鈕與側邊欄都顯示同步中，紀錄表出現「同步中」那一列
  const button = page.getByTestId('sync-now')
  await expect(button).toHaveText('同步中…')
  await expect(button).toHaveAttribute('aria-busy', 'true')
  await expect(page.getByTestId('sync-foot')).toContainText('同步中…')
  await expect(rows(page).first()).toContainText('同步中')

  // 執行中再按：被擋下並提示，不會多出一筆紀錄
  // （按鈕用 aria-disabled 表示忙碌、仍可按，Playwright 會把它當成停用而等待，所以用 force 照實按下去）
  await button.click({ force: true })
  await expect(page.getByTestId('sync-notice')).toContainText('已有同步正在執行')

  // 完成：多一筆「手動」紀錄，這次有一課抓取失敗
  await expect(button).toHaveText('立即同步', { timeout: 90_000 })
  await expect(page.locator('[data-run-id]')).toHaveCount(before + 1)
  const latest = rows(page).first()
  await expect(latest).toContainText('手動')
  await expect(latest).toContainText('部分失敗')
  await expect(latest).toContainText(/新增 \d+ 課|沒有新課程/)

  // 失敗原因與處理方式直接顯示
  const failureReason = latest.getByText('HTTP 404')
  await expect(latest.getByText('下次同步會重新檢查', { exact: false })).toBeVisible()
  await expect(latest.getByText('2611/261123-copper-bells.html')).toBeVisible()
  await expect(failureReason).toBeVisible()

  // 側邊欄顯示上次同步時間與新增課數
  const foot = page.getByTestId('sync-foot')
  await expect(foot).toContainText(/上次同步：(今天|昨天) \d{2}:\d{2}/)
  await expect(foot).toContainText(/新增 \d+ 課/)
  await expect(foot).toContainText('1 項失敗')
})

test('同步後課程數更新，其他頁面的側邊欄也看得到上次同步', async ({ page }) => {
  await page.goto('/admin/sync')
  await expect(page.getByText('已下載課程')).toBeVisible()
  await expect(page.locator('.facts')).toContainText(/\d+ 課/)

  await page.goto('/status')
  await expect(page.getByTestId('sync-foot')).toContainText(/上次同步：(今天|昨天) \d{2}:\d{2}/)
})

test('調整同步頻率：儲存後立即生效，重新整理仍是新設定', async ({ page }) => {
  await page.goto('/admin/sync')

  // 每隔幾小時
  await page.getByLabel('每隔幾小時', { exact: true }).check()
  await page.getByLabel('每隔幾小時同步一次').selectOption('4')
  await page.getByRole('button', { name: '儲存頻率' }).click()
  await expect(page.getByTestId('save-notice')).toContainText('已儲存：每 4 小時')
  await expect(page.locator('.sync-heading')).toContainText('每 4 小時')

  await page.reload()
  await expect(page.locator('.sync-heading')).toContainText('每 4 小時')
  await expect(page.getByLabel('每隔幾小時', { exact: true })).toBeChecked()

  // 每天固定時間
  await page.getByLabel('每天固定時間').check()
  await page.getByLabel('每天同步的時間').fill('07:30')
  await page.getByRole('button', { name: '儲存頻率' }).click()
  await expect(page.getByTestId('save-notice')).toContainText('已儲存：每天 07:30')
  await expect(page.locator('.sync-heading')).toContainText('每天 07:30')
  await expect(page.locator('.facts')).toContainText('下次同步')

  await page.reload()
  await expect(page.locator('.sync-heading')).toContainText('每天 07:30')
  await expect(page.getByLabel('每天同步的時間')).toHaveValue('07:30')
})

test('沒有同步紀錄時顯示空狀態，讀取失敗時顯示錯誤並可重試', async ({ page }) => {
  await page.route('**/api/sync/runs*', (route) => route.fulfill({ json: [] }))
  await page.goto('/admin/sync')
  await expect(page.getByRole('heading', { name: '還沒有同步紀錄' })).toBeVisible()

  await page.unroute('**/api/sync/runs*')
  await page.route('**/api/sync/runs*', (route) => route.fulfill({ status: 500, body: 'boom' }))
  await page.reload()
  await expect(page.getByRole('alert')).toContainText('無法讀取同步紀錄')

  await page.unroute('**/api/sync/runs*')
  await page.getByRole('button', { name: '重新讀取' }).click()
  await expect(page.locator('[data-run-id]').first()).toBeVisible()
})
