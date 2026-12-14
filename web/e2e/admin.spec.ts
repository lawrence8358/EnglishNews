import { expect, test } from '@playwright/test'
import { chooseMember, signInViaApi, uniqueName } from './support'

// 系統管理員（#30）：這組測試用獨立的站台（空的資料庫），依序執行——第一個測試完成首次設定。
test.describe.configure({ mode: 'serial' })

const ADMIN = { username: 'owner', password: 'test-password' }
const side = (page: import('@playwright/test').Page) => page.getByRole('complementary')

test('首次進站導向首次設定 → 管理員登入 → 重設成員 PIN → 該成員用新 PIN 進入', async ({ page }) => {
  // 一個之後忘記 PIN 的家人：新增成員要管理員身分，所以等首次設定完成（自動以管理員登入）後再用 API 建好
  const memberName = uniqueName('小明')

  // 還沒有管理員：任何頁面都先導到首次設定
  await page.goto('/lessons')
  await expect(page).toHaveURL(/\/setup$/)
  await expect(page.getByRole('heading', { level: 1, name: '首次設定' })).toBeVisible()
  await page.goto('/members')
  await expect(page).toHaveURL(/\/setup$/)

  // 密碼太短、兩次不一致都會被擋下
  await page.getByLabel('管理員帳號').fill(ADMIN.username)
  await page.getByLabel('密碼', { exact: true }).fill('short')
  await page.getByLabel('再輸入一次密碼').fill('short')
  await page.getByRole('button', { name: '建立管理員' }).click()
  await expect(page.getByRole('alert')).toContainText('至少要 8 個字元')

  await page.getByLabel('密碼', { exact: true }).fill(ADMIN.password)
  await page.getByLabel('再輸入一次密碼').fill('different-pass-1')
  await page.getByRole('button', { name: '建立管理員' }).click()
  await expect(page.getByRole('alert')).toContainText('兩次輸入的密碼不一樣')

  await page.getByLabel('再輸入一次密碼').fill(ADMIN.password)
  await page.getByRole('button', { name: '建立管理員' }).click()

  // 建好之後進入成員選擇（家人都列在那裡）
  await expect(page).toHaveURL(/\/members$/)
  expect((await page.request.post('/api/members', { data: { name: memberName, pin: '1111' } })).status()).toBe(201)
  await page.reload()
  await expect(page.getByRole('button', { name: new RegExp(memberName) })).toBeVisible()

  // 設定頁不能再用
  await page.goto('/setup')
  await expect(page).toHaveURL(/\/members$/)

  // 管理員登入：先登出，再從成員選擇頁的入口登入；輸錯密碼有明確提示
  await page.getByRole('link', { name: /前往管理/ }).click()
  await expect(page).toHaveURL(/\/admin\/members$/)
  await side(page).getByRole('link', { name: '管理員帳號' }).click()
  await page.getByRole('button', { name: '登出管理員' }).click()
  await expect(page).toHaveURL(/\/members$/)

  await page.getByRole('link', { name: '管理員登入' }).click()
  await expect(page).toHaveURL(/\/admin\/login(\?redirect=.*)?$/)
  await page.getByLabel('管理員帳號').fill(ADMIN.username)
  await page.getByLabel('密碼').fill('wrong-password')
  await page.getByRole('button', { name: '登入' }).click()
  await expect(page.getByRole('alert')).toContainText('帳號或密碼不正確')

  await page.getByLabel('密碼').fill(ADMIN.password)
  await page.getByRole('button', { name: '登入' }).click()
  // 從成員選擇頁的入口登入，登入後回到成員選擇頁（管理員在那裡新增成員），再前往管理
  await expect(page).toHaveURL(/\/members$/)
  await page.getByRole('link', { name: /前往管理/ }).click()
  await expect(page).toHaveURL(/\/admin\/members$/)
  await expect(page.getByRole('heading', { level: 1, name: '成員管理' })).toBeVisible()

  // 重設那位成員的 PIN
  const row = page.getByRole('listitem').filter({ hasText: memberName })
  await row.getByRole('button', { name: /重設 PIN/ }).click()
  await page.getByLabel(`${memberName}的新 PIN（4 位數）`).fill('2222')
  await page.getByLabel(`再輸入一次${memberName}的新 PIN`).fill('2222')
  await page.getByRole('button', { name: '設定新的 PIN' }).click()
  await expect(page.getByRole('status').filter({ hasText: '已為' })).toContainText(`已為${memberName}設定新的 PIN`)

  // 離開管理員身分，該成員只能用新 PIN 進入
  await side(page).getByRole('link', { name: '管理員帳號' }).click()
  await page.getByRole('button', { name: '登出管理員' }).click()
  await chooseMember(page, memberName, '1111')
  await expect(page.getByRole('alert')).toContainText('PIN 不正確')
  await page.getByLabel(new RegExp(`${memberName}的 PIN`)).fill('2222')
  await page.getByRole('button', { name: '進入' }).click()
  await expect(page).toHaveURL(/\/lessons$/)
  await expect(page.locator('.topbar')).toContainText(memberName)
})

test('一般成員看不到管理入口，進管理頁會被導向管理員登入，呼叫管理 API 回 403', async ({ page }) => {
  await signInViaApi(page, uniqueName('家人'), '3333', ADMIN)

  await page.goto('/lessons')
  const nav = page.getByRole('navigation', { name: '主選單' })
  await expect(nav.getByRole('link', { name: '課程清單' })).toBeVisible()
  await expect(nav.getByRole('link', { name: '排程管理' })).toHaveCount(0)
  await expect(nav.getByRole('link', { name: '成員管理' })).toHaveCount(0)

  await page.goto('/admin/sync')
  await expect(page).toHaveURL(/\/admin\/login\?redirect=(%2F|\/)admin(%2F|\/)sync$/)
  await expect(page.getByRole('heading', { level: 1, name: '管理員登入' })).toBeVisible()

  expect((await page.request.get('/api/sync/runs')).status()).toBe(403)
  expect((await page.request.post('/api/sync')).status()).toBe(403)
  expect((await page.request.post('/api/admin/members/1/pin', { data: { pin: '4321' } })).status()).toBe(403)
})

test('沒有登入任何身分時，管理 API 回 401；管理員登入後回到原本要去的管理頁', async ({ page }) => {
  expect((await page.request.get('/api/sync/runs')).status()).toBe(401)
  expect((await page.request.post('/api/admin/members/1/pin', { data: { pin: '4321' } })).status()).toBe(401)

  await page.goto('/admin/sync')
  await expect(page).toHaveURL(/\/admin\/login\?redirect=/)
  await page.getByLabel('管理員帳號').fill(ADMIN.username)
  await page.getByLabel('密碼').fill(ADMIN.password)
  await page.getByRole('button', { name: '登入' }).click()

  await expect(page).toHaveURL(/\/admin\/sync$/)
  await expect(page.getByRole('heading', { level: 1, name: '排程管理' })).toBeVisible()
  await expect(side(page).getByRole('link', { name: '成員管理' })).toBeVisible()
})

test('管理員修改自己的密碼：舊密碼不能再登入', async ({ page }) => {
  await page.goto('/admin/login')
  await page.getByLabel('管理員帳號').fill(ADMIN.username)
  await page.getByLabel('密碼').fill(ADMIN.password)
  await page.getByRole('button', { name: '登入' }).click()
  await side(page).getByRole('link', { name: '管理員帳號' }).click()

  await page.getByLabel('目前的密碼').fill('not-my-password')
  await page.getByLabel('新的密碼', { exact: true }).fill('another-pass-456')
  await page.getByLabel('再輸入一次新的密碼').fill('another-pass-456')
  await page.getByRole('button', { name: '更新密碼' }).click()
  await expect(page.getByRole('alert')).toContainText('目前的密碼不正確')

  await page.getByLabel('目前的密碼').fill(ADMIN.password)
  await page.getByLabel('新的密碼', { exact: true }).fill('another-pass-456')
  await page.getByLabel('再輸入一次新的密碼').fill('another-pass-456')
  await page.getByRole('button', { name: '更新密碼' }).click()
  await expect(page.getByText('密碼已更新')).toBeVisible()

  // 舊密碼不能登入，新密碼可以
  expect((await page.request.post('/api/admin/session', { data: { username: ADMIN.username, password: ADMIN.password } })).status()).toBe(401)
  expect((await page.request.post('/api/admin/session', { data: { username: ADMIN.username, password: 'another-pass-456' } })).status()).toBe(200)
})
