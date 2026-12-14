import { expect, test } from '@playwright/test'
import { addMemberOnGate, chooseMember, signInAdminViaApi, signInViaApi, uniqueName } from './support'

const memberBar = (page: import('@playwright/test').Page) => page.locator('.topbar')

test.describe('觸控手機登入卡片', () => {
  test.use({ hasTouch: true, isMobile: true, viewport: { width: 390, height: 844 }, colorScheme: 'dark' })

  test('打開卡片與 PIN 錯誤時聚焦標題，自製鍵盤仍可登入', async ({ page }) => {
    const name = uniqueName('鍵盤')
    await signInViaApi(page, name, '1234')
    await page.request.delete('/api/session')
    expect(await page.evaluate(() => matchMedia('(pointer: coarse)').matches)).toBe(true)
    await page.goto('/members')
    const member = page.getByRole('button', { name: new RegExp(name) })
    await expect(member.locator('img')).toHaveAttribute('src', /\/images\/m(?:10|[1-9])-avatar-/)
    await member.click()
    await expect(page.locator('#pin-input')).toHaveAttribute('inputmode', 'none')
    const title = page.getByRole('heading', { level: 2, name: `${name}的 PIN（4 位數）` })
    await expect(title).toHaveAttribute('tabindex', '-1')
    await expect(title).toBeFocused()
    await expect(page.locator('#pin-input')).not.toBeFocused()
    await test.info().attach('觸控 PIN 卡片', { body: await page.locator('.pin-card').screenshot(), contentType: 'image/png' })

    // 不完整與錯誤 PIN 都不能再自動聚焦輸入欄位。
    await page.getByRole('button', { name: '進入', exact: true }).click()
    await expect(page.getByRole('alert')).toContainText('請輸入完整')
    await expect(title).toBeFocused()
    const keypad = page.getByRole('group', { name: 'PIN 數字鍵盤' })
    for (let i = 0; i < 4; i++) await keypad.getByRole('button', { name: '9', exact: true }).click()
    await page.getByRole('button', { name: '進入', exact: true }).click()
    await expect(page.getByRole('alert')).toContainText('PIN 不正確')
    await expect(title).toBeFocused()
    await expect(page.locator('#pin-input')).not.toBeFocused()
    await expect(page.locator('#pin-input')).toHaveValue('')
    await keypad.getByRole('button', { name: '9', exact: true }).click()
    await keypad.getByRole('button', { name: '刪除', exact: true }).click()
    for (const digit of ['1', '2', '3', '4', '5']) await keypad.getByRole('button', { name: digit, exact: true }).click()
    await expect(page.getByLabel(`${name}的 PIN（4 位數）`)).toHaveValue('1234')
    await page.getByRole('button', { name: '進入', exact: true }).click()
    await expect(page).toHaveURL(/\/lessons$/)
  })
})

test('桌機登入卡片打開及 PIN 錯誤後聚焦輸入框，實體鍵盤可登入', async ({ page }) => {
  const name = uniqueName('實體鍵盤')
  await signInViaApi(page, name, '1234')
  await page.request.delete('/api/session')
  await page.setViewportSize({ width: 390, height: 844 })
  await page.goto('/members')
  expect(await page.evaluate(() => matchMedia('(pointer: fine) and (hover: hover)').matches)).toBe(true)
  await page.getByRole('button', { name: new RegExp(name) }).click()
  const pin = page.locator('#pin-input')
  await expect(pin).toHaveAttribute('inputmode', 'none')
  await expect(pin).toBeFocused()
  await page.keyboard.press('Enter')
  await expect(page.getByRole('alert')).toContainText('請輸入完整')
  await expect(pin).toBeFocused()
  await page.keyboard.type('9999')
  await page.keyboard.press('Enter')
  await expect(page.getByRole('alert')).toContainText('PIN 不正確')
  await expect(pin).toBeFocused()
  await expect(pin).toHaveValue('')
  await page.keyboard.type('1234')
  await expect(pin).toHaveValue('1234')
  await page.keyboard.press('Enter')
  await expect(page).toHaveURL(/\/lessons$/)
})

test('沒有成員時：管理員引導新增第一位成員，一般訪客只被告知要請管理員新增', async ({ page }) => {
  // 共用的資料庫裡可能已有別的測試建立的成員，所以這裡把成員清單換成空的，只驗證畫面引導
  await page.route('**/api/members', (route) =>
    route.request().method() === 'GET' ? route.fulfill({ json: [] }) : route.continue(),
  )
  await page.goto('/lessons')

  // 公開部署：訪客不能自己註冊（否則註冊後就看得到課程內容），沒有新增表單
  await expect(page).toHaveURL(/\/members/)
  await expect(page.getByRole('heading', { level: 1, name: '還沒有成員' })).toBeVisible()
  await expect(page.getByText('成員由管理員建立')).toBeVisible()
  await expect(page.getByLabel('名稱')).toHaveCount(0)
  await expect(page.getByRole('button', { name: '建立並進入' })).toHaveCount(0)

  // 管理員登入後才有新增表單
  await signInAdminViaApi(page)
  await page.goto('/members')
  await expect(page.getByRole('heading', { level: 1, name: '歡迎，先建立第一位成員' })).toBeVisible()
  await expect(page.getByLabel('名稱')).toBeVisible()
  await expect(page.getByRole('button', { name: '建立並進入' })).toBeVisible()
})

test('有成員時，一般訪客沒有新增成員的按鈕', async ({ page }) => {
  await signInViaApi(page, uniqueName('在場'), '7777')
  await page.request.delete('/api/session')
  await page.goto('/members')

  await expect(page.getByRole('heading', { level: 1, name: '誰要複習？' })).toBeVisible()
  await expect(page.getByText('新增成員需要管理員登入。')).toBeVisible()
  await expect(page.getByRole('button', { name: '＋ 新增成員' })).toHaveCount(0)
})

test('新增兩位成員、以 PIN 進入並互相切換', async ({ page }) => {
  const alice = uniqueName('Alice')
  const bob = uniqueName('Bob')
  await signInAdminViaApi(page) // 新增成員要管理員身分

  // 沒有進站就開課程清單：導向成員選擇，並記住要回到哪裡
  await page.goto('/lessons')
  await expect(page).toHaveURL(/\/members\?redirect=(%2F|\/)lessons$/)

  // 新增第一位：建立後直接進入，回到原本要去的課程清單
  await addMemberOnGate(page, alice, '1111')
  await expect(page).toHaveURL(/\/lessons$/)
  await expect(page.getByRole('heading', { level: 1, name: '課程清單' })).toBeVisible()
  await expect(memberBar(page)).toContainText(alice)

  // 切換成員 → 新增第二位
  await memberBar(page).getByRole('link', { name: '切換成員', exact: true }).click()
  await expect(page.getByRole('button', { name: new RegExp(alice) })).toContainText('目前使用中')
  await addMemberOnGate(page, bob, '2222')
  await expect(memberBar(page)).toContainText(bob)

  // 重新整理仍維持同一位成員
  await page.reload()
  await expect(memberBar(page)).toContainText(bob)
  await expect(page.getByRole('heading', { level: 1, name: '課程清單' })).toBeVisible()

  // 切回 Alice：輸入 Bob 的 PIN 進不去，會有明確提示
  await memberBar(page).getByRole('link', { name: '切換成員', exact: true }).click()
  await chooseMember(page, alice, '2222')
  await expect(page.getByRole('alert')).toContainText('PIN 不正確')
  await expect(page).toHaveURL(/\/members/)

  // 輸入 Alice 自己的 PIN 才進入
  await page.getByLabel(new RegExp(`${alice}的 PIN`)).fill('1111')
  await page.getByRole('button', { name: '進入' }).click()
  await expect(page).toHaveURL(/\/lessons$/)
  await expect(memberBar(page)).toContainText(alice)

  // 再切到 Bob
  await memberBar(page).getByRole('link', { name: '切換成員', exact: true }).click()
  await chooseMember(page, bob, '2222')
  await expect(page).toHaveURL(/\/lessons$/)
  await expect(memberBar(page)).toContainText(bob)
})

test('PIN 只能輸入 4 位數字', async ({ page }) => {
  await signInAdminViaApi(page)
  await page.goto('/members')
  await expect(page.getByRole('heading', { level: 1, name: /誰要複習|歡迎/ })).toBeVisible()
  const add = page.getByRole('button', { name: '＋ 新增成員' })
  // 成員清單載入前兩者都還沒出現：等其中一個出現再判斷
  await expect(add.or(page.getByLabel('名稱'))).toBeVisible()
  if (await add.isVisible()) await add.click()

  const pin = page.getByLabel('PIN（4 位數）', { exact: true })
  await expect(pin).toHaveAttribute('inputmode', 'numeric')
  await expect(page.getByLabel('再輸入一次 PIN', { exact: true })).toHaveAttribute('inputmode', 'numeric')
  await pin.pressSequentially('12ab345')
  await expect(pin).toHaveValue('1234')

  await page.getByLabel('名稱').fill(uniqueName('短'))
  await pin.fill('12')
  await page.getByLabel('再輸入一次 PIN').fill('12')
  await page.getByRole('button', { name: '建立並進入' }).click()
  await expect(page.getByRole('alert')).toContainText('4 位數字')
  await expect(page).toHaveURL(/\/members/)
})

test('登入失效後，前端自動導向成員選擇，登入後回到原頁', async ({ page }) => {
  const member = await signInViaApi(page, uniqueName('失效'), '3333')
  await page.goto('/status')
  await expect(page.getByRole('heading', { level: 1, name: '系統狀態' })).toBeVisible()

  // 登入在別處被登出（或失效）：到需要成員身分的頁面時被導向成員選擇
  expect((await page.request.delete('/api/session')).status()).toBe(204)
  await page.getByRole('navigation', { name: '主選單' }).getByRole('link', { name: '課程清單' }).click()
  await expect(page).toHaveURL(/\/members\?redirect=(%2F|\/)lessons$/)

  await chooseMember(page, member.name, '3333')
  await expect(page).toHaveURL(/\/lessons$/)
})

test('頁面操作時個人資料端點回 401，也會導向成員選擇', async ({ page }) => {
  await signInViaApi(page, uniqueName('中途'), '4444')
  await page.goto('/settings')
  await expect(page.getByRole('heading', { level: 1, name: '成員設定' })).toBeVisible()

  await page.request.delete('/api/session')
  await page.getByRole('button', { name: '儲存名稱' }).click()

  await expect(page).toHaveURL(/\/members\?redirect=(%2F|\/)settings$/)
})

test('成員設定：改名、修改 PIN（舊 PIN 錯誤會被拒絕）', async ({ page }) => {
  const name = uniqueName('設定')
  const renamed = uniqueName('改名')
  await signInViaApi(page, name, '5555')
  await page.goto('/settings')

  await page.getByLabel('顯示的名稱').fill(renamed)
  await page.getByRole('button', { name: '儲存名稱' }).click()
  await expect(page.getByText('已儲存。')).toBeVisible()
  await expect(memberBar(page)).toContainText(renamed)

  await page.getByLabel('目前的 PIN').fill('9999')
  await page.getByLabel('新的 PIN（4 位數）').fill('6666')
  await page.getByLabel('再輸入一次新的 PIN').fill('6666')
  await page.getByRole('button', { name: '更新 PIN' }).click()
  await expect(page.getByRole('alert')).toContainText('PIN 不正確')

  await page.getByLabel('目前的 PIN').fill('5555')
  await page.getByLabel('新的 PIN（4 位數）').fill('6666')
  await page.getByLabel('再輸入一次新的 PIN').fill('6666')
  await page.getByRole('button', { name: '更新 PIN' }).click()
  await expect(page.getByText(/PIN 已更新/)).toBeVisible()

  // 之後要用新的 PIN 進入
  await memberBar(page).getByRole('link', { name: '切換成員', exact: true }).click()
  await chooseMember(page, renamed, '5555')
  await expect(page.getByRole('alert')).toContainText('PIN 不正確')
  await page.getByLabel(new RegExp(`${renamed}的 PIN`)).fill('6666')
  await page.getByRole('button', { name: '進入' }).click()
  await expect(page).toHaveURL(/\/lessons$/)
})

test('成員設定：刪除成員需輸入 PIN，刪除後從成員清單消失', async ({ page }) => {
  const name = uniqueName('刪除')
  await signInViaApi(page, name, '7777')
  await page.goto('/settings')

  await page.getByRole('button', { name: /刪除這位成員/ }).click()
  await page.getByLabel('輸入 PIN 確認刪除').fill('0000')
  await page.getByRole('button', { name: '確定刪除' }).click()
  await expect(page.getByRole('alert')).toContainText('PIN 不正確')

  await page.getByLabel('輸入 PIN 確認刪除').fill('7777')
  await page.getByRole('button', { name: '確定刪除' }).click()

  await expect(page).toHaveURL(/\/members$/)
  await expect(page.getByRole('heading', { level: 1, name: /誰要複習|歡迎/ })).toBeVisible()
  await expect(page.getByRole('button', { name: new RegExp(name) })).toHaveCount(0)
})
