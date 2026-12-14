import { test, expect } from '@playwright/test'
import { signInViaApi, syncSampleLessons } from './support'

// 兩個流程共用一次樣本同步，避免平行 worker 同時觸發單一同步鎖。
test.describe.configure({ mode: 'serial' })

test.beforeAll(async ({ request }) => {
  // 同步只有管理員能用（syncSampleLessons 先以 E2E 管理員登入）；課程頁的 E2E 也會同步同一批樣本，
  // 同步已在跑時等它跑完，不要求一定由這裡啟動
  await syncSampleLessons(request)
  const runs = (await (await request.get('/api/sync/runs')).json()) as { status: string }[]
  expect(runs.every((r) => r.status === 'Succeeded')).toBe(true)
})

test('搜尋、難度與未完成篩選、收藏後只看已收藏並重新整理', async ({ page }, testInfo) => {
  await signInViaApi(page)
  await page.goto('/lessons')
  const rows = page.locator('.lesson-row')
  await expect(rows).toHaveCount(2)
  await expect(rows.first().locator('.lesson-copy p')).not.toBeEmpty()
  if (!process.env.CI) await page.screenshot({ path: testInfo.outputPath('lessons-desktop.png'), fullPage: true })
  await page.getByLabel('搜尋課程').fill('CLOUDBERRY')
  await expect(rows).toHaveCount(1)
  await expect(rows.first()).toContainText('Cloudberry')
  await page.getByRole('button', { name: '收藏：', exact: false }).click()
  await expect(page.getByRole('button', { name: '取消收藏：', exact: false })).toHaveAttribute('aria-pressed', 'true')
  await page.getByLabel('搜尋課程').fill('')
  await page.getByRole('button', { name: 'Harder', exact: true }).click()
  await expect(rows).toHaveCount(1)
  await expect(rows.first()).toContainText('Harder')
  await page.getByRole('button', { name: 'Easier', exact: true }).click()
  await expect(rows).toHaveCount(1)
  await expect(rows.first()).toContainText('Easier')
  await page.getByRole('button', { name: '還沒做完', exact: true }).click()
  await expect(rows).toHaveCount(2)
  await page.getByRole('button', { name: '已收藏', exact: true }).click()
  await expect(rows).toHaveCount(1)
  await page.reload()
  await expect(rows).toHaveCount(1)
  await expect(rows.first()).toContainText('Cloudberry')
  await expect(rows.first().getByRole('link')).toHaveAttribute('href', /\/lessons\/\d+$/)
  await page.getByRole('button', { name: '取消收藏：', exact: false }).click()
  await expect(page.getByRole('heading', { name: '找不到符合的課程' })).toBeVisible()
  await page.getByRole('button', { name: '清除搜尋與篩選' }).click()
  await expect(rows).toHaveCount(2)
})

test('手機與深色模式：無結果提示、清除條件與收藏可用', async ({ page }, testInfo) => {
  await page.setViewportSize({ width: 375, height: 812 })
  await page.emulateMedia({ colorScheme: 'dark' })
  await signInViaApi(page)
  await page.goto('/lessons')
  await expect(page.locator('.lesson-row')).toHaveCount(2)
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true)
  if (!process.env.CI) await page.screenshot({ path: testInfo.outputPath('lessons-mobile-dark.png'), fullPage: true })
  await page.getByLabel('搜尋課程').fill('沒有這一課')
  await expect(page.getByRole('heading', { name: '找不到符合的課程' })).toBeVisible()
  await page.getByRole('button', { name: '清除搜尋與篩選' }).click()
  await expect(page.locator('.lesson-row')).toHaveCount(2)
  await page.getByRole('button', { name: '收藏：', exact: false }).first().click()
  await page.getByRole('button', { name: '已收藏', exact: true }).click()
  await expect(page.locator('.lesson-row')).toHaveCount(1)
})
