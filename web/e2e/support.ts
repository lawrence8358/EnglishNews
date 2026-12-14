import { expect, request as playwrightRequest, test, type APIRequestContext, type Page } from '@playwright/test'

/** 每個測試用自己的成員名稱（站台與資料庫由所有測試共用，名稱不可重複）。最長 20 字。 */
export function uniqueName(prefix: string) {
  return `${prefix}${Math.random().toString(36).slice(2, 8)}`
}

/**
 * 以 API 直接新增成員並進入（共用瀏覽器的 cookie），給不是在測成員流程的測試用。
 * 新增成員要管理員身分：用另一個請求環境（自己的 cookie）以管理員新增，頁面本身只帶著成員身分。
 */
export async function signInViaApi(page: Page, name = uniqueName('測試'), pin = '1234', admin = E2E_ADMIN) {
  const adminApi = await playwrightRequest.newContext({ baseURL: test.info().project.use.baseURL })
  let member: { id: number; name: string }
  try {
    expect((await adminApi.post('/api/admin/session', { data: admin })).status()).toBe(200)
    const created = await adminApi.post('/api/members', { data: { name, pin } })
    expect(created.status()).toBe(201)
    member = (await created.json()) as { id: number; name: string }
  } finally {
    await adminApi.dispose()
  }
  const session = await page.request.post('/api/session', { data: { memberId: member.id, pin } })
  expect(session.status()).toBe(200)
  return member
}

/** 在成員選擇畫面新增成員（已有成員時先展開新增表單），建立後會直接進入。新增成員要管理員身分，呼叫前先 signInAdminViaApi。 */
export async function addMemberOnGate(page: Page, name: string, pin: string) {
  await expect(page.getByRole('heading', { level: 1, name: /誰要複習|歡迎/ })).toBeVisible()
  const addButton = page.getByRole('button', { name: '＋ 新增成員' })
  // 成員清單載入前（骨架畫面）兩者都還沒出現：等其中一個出現再判斷，避免在載入完成前就去填表單。
  const nameField = page.getByLabel('名稱')
  await expect(addButton.or(nameField)).toBeVisible()
  if (await addButton.isVisible()) await addButton.click()

  await page.getByLabel('名稱').fill(name)
  await page.getByLabel('PIN（4 位數）', { exact: true }).fill(pin)
  await page.getByLabel('再輸入一次 PIN').fill(pin)
  await page.getByRole('button', { name: '建立並進入' }).click()
}

/** 在成員選擇畫面選成員並輸入 PIN。 */
export async function chooseMember(page: Page, name: string, pin: string) {
  await page.getByRole('button', { name: new RegExp(name) }).click()
  await page.getByLabel(new RegExp(`${name}的 PIN`)).fill(pin)
  await page.getByRole('button', { name: '進入' }).click()
}

/** E2E 用的管理員帳密：全域設定（global-setup.ts）會在每個共用站台先建好這組管理員。 */
export const E2E_ADMIN = { username: 'e2eadmin', password: 'e2e-admin-pass' }

/** 以 API 直接用 E2E 管理員登入（共用瀏覽器的 cookie），給不是在測管理員流程的測試用。 */
export async function signInAdminViaApi(page: Page) {
  const response = await page.request.post('/api/admin/session', { data: E2E_ADMIN })
  expect(response.status()).toBe(200)
}

type LessonSummary = { id: number; slug: string; title: string }

/** 以 E2E 管理員在這個請求環境登入（同步 API 只有管理員能用；不要傳成員頁面的 page.request，避免頁面也帶著管理員身分）。 */
async function signInAdmin(request: APIRequestContext) {
  const admin = await request.post('/api/admin/session', { data: E2E_ADMIN })
  expect(admin.status()).toBe(200)
}

/** 等到站台上沒有任何同步在跑。 */
async function waitForSyncIdle(request: APIRequestContext) {
  await expect
    .poll(
      async () => {
        const runs = (await (await request.get('/api/sync/runs')).json()) as { status: string }[]
        return runs.every((r) => r.status !== 'Running')
      },
      { timeout: 60_000 },
    )
    .toBe(true)
}

/**
 * 讓站台從本機假原站（e2e/fixture-origin.mjs）同步樣本課程，等同步跑完。
 * 課程清單與課程頁的 E2E 平行執行、共用同一個站台：另一個測試的同步正在跑（409）就等它跑完。
 */
export async function syncSampleLessons(request: APIRequestContext) {
  await signInAdmin(request)
  const started = await request.post('/api/sync')
  expect([202, 409]).toContain(started.status())
  await expect
    .poll(
      async () => {
        const runs = (await (await request.get('/api/sync/runs')).json()) as { status: string }[]
        return runs.length > 0 && runs.every((r) => r.status !== 'Running')
      },
      { timeout: 60_000 },
    )
    .toBe(true)
}

/**
 * 確保樣本課程已經同步進站台，回傳指定 slug 的課程；已經有就不再同步。request 請傳測試的 request fixture（與頁面分開的 cookie）。
 * 課程一寫進資料庫就會出現在清單，但這時音檔、練習還在下載：另一個測試的同步正在跑時，課程「出現」不代表「完整」，
 * 所以回傳前一律等到沒有同步在跑，否則聽力分頁會落在「音檔還沒有下載」。
 */
export async function ensureLesson(request: APIRequestContext, slug: string): Promise<LessonSummary> {
  const find = async () => ((await (await request.get('/api/lessons')).json()) as LessonSummary[]).find((l) => l.slug === slug)
  await signInAdmin(request)
  await waitForSyncIdle(request)
  if (!(await find())) await syncSampleLessons(request)
  const lesson = await find()
  expect(lesson, `同步後應有 ${slug} 這一課`).toBeTruthy()
  return lesson!
}

/** 課程頁「練習」分頁裡的練習種類（膠囊）。 */
export type PracticeKindLabel = '文法' | '拼字與聽寫' | '選詞' | '閱讀練習' | '聽力練習'

/** 在已開啟的課程頁切到「練習」分頁的某種練習，回傳練習分頁的 tabpanel。 */
export async function openPractice(page: Page, kind: PracticeKindLabel) {
  await page.getByRole('tab', { name: '練習', exact: true }).click()
  await page.getByRole('group', { name: '練習種類', exact: true }).getByRole('button', { name: kind, exact: true }).click()
  return page.getByRole('tabpanel', { name: '練習', exact: true })
}
