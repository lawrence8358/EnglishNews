import { expect, test, type Locator } from '@playwright/test'
import { ensureLesson, signInViaApi, syncSampleLessons } from './support'

/** 單字卡清單（「本課 N 張單字卡」）。 */
const cardList = (panel: Locator) => panel.getByRole('list', { name: /^本課 \d+ 張單字卡$/ })
/** 某個單字的卡片（按鈕，名稱以單字開頭）。 */
const card = (panel: Locator, word: string) => cardList(panel).getByRole('button', { name: new RegExp(`^${word} `) })

test('單字卡呈現核對過的解釋與例句，翻面後才看得到，切換難度仍共用', async ({ page, request }, testInfo) => {
  await signInViaApi(page)
  await syncSampleLessons(request)
  const lesson = await ensureLesson(request, 'cloudberry-garden')
  await page.goto(`/lessons/${lesson.id}`)
  await page.getByRole('tab', { name: '單字', exact: true }).click()
  const panel = page.getByRole('tabpanel', { name: '單字', exact: true })
  await expect(cardList(panel).getByRole('listitem')).toHaveCount(14)
  const journal = card(panel, 'journal')

  // 正面只有單字；還沒做單字配對前，翻面也只看到例句、看不到釋義
  await expect(journal).toHaveAttribute('aria-pressed', 'false')
  await expect(journal).toHaveAccessibleName(/^journal 點一下翻面$/)
  await expect(panel.getByText('先完成下方的單字配對並對答案，卡片背面才會顯示釋義。')).toBeVisible()
  await journal.click()
  await expect(journal).toHaveAttribute('aria-pressed', 'true')
  await expect(journal).toContainText('A rooftop greenhouse has been called Cloudberry by a warm town journal.')
  await expect(journal).toHaveAccessibleName(/做完單字配對後顯示釋義/)
  await expect(journal).not.toHaveAccessibleName(/A small publication read by the villagers\./)
  if (!process.env.CI) await page.screenshot({ path: testInfo.outputPath('vocabulary-before-submit.png'), fullPage: true })

  // 對過答案：背面顯示釋義
  await panel.getByRole('button', { name: '對答案', exact: true }).click()
  await expect(panel.getByRole('status').filter({ hasText: '答對' })).toBeVisible()
  await card(panel, 'journal').click()
  await expect(card(panel, 'journal')).toHaveAccessibleName(/A small publication read by the villagers\./)
  if (!process.env.CI) await page.screenshot({ path: testInfo.outputPath('vocabulary-desktop.png'), fullPage: true })

  // 全部翻面／全部蓋回
  await panel.getByRole('button', { name: '全部翻面' }).click()
  await expect(cardList(panel).getByRole('button', { pressed: true })).toHaveCount(14)
  await panel.getByRole('button', { name: '全部蓋回' }).click()
  await expect(cardList(panel).getByRole('button', { pressed: true })).toHaveCount(0)

  // 換難度：單字各難度共用
  await page.getByRole('link', { name: '難度 0', exact: true }).click()
  await expect(card(panel, 'journal')).toBeVisible()
  await expect(panel).toContainText('各難度共用')

  // 全部重做：釋義再次隱藏
  await panel.getByRole('button', { name: '全部重做', exact: true }).click()
  await card(panel, 'journal').click()
  await expect(card(panel, 'journal')).toHaveAccessibleName(/做完單字配對後顯示釋義/)
})

test('手機單字卡一欄排列且沒有橫向溢出', async ({ page, request }, testInfo) => {
  await page.setViewportSize({ width: 390, height: 844 })
  await page.emulateMedia({ colorScheme: 'dark' })
  await signInViaApi(page)
  await syncSampleLessons(request)
  const lesson = await ensureLesson(request, 'clockwork-fox')
  await page.goto(`/lessons/${lesson.id}`)
  await page.getByRole('tab', { name: '單字', exact: true }).click()
  const panel = page.getByRole('tabpanel', { name: '單字', exact: true })
  const uncovered = card(panel, 'uncovered')
  await expect(uncovered).toBeVisible()
  const items = cardList(panel).getByRole('listitem')
  const [a, b] = [await items.nth(0).boundingBox(), await items.nth(1).boundingBox()]
  expect(b!.y).toBeGreaterThan(a!.y + a!.height - 1)
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
  await panel.getByRole('button', { name: '對答案', exact: true }).click()
  await expect(panel.getByRole('status').filter({ hasText: '答對' })).toBeVisible()
  await uncovered.click()
  await expect(uncovered).toHaveAccessibleName(/Made the secret tunnel visible\./)
  if (!process.env.CI) await page.screenshot({ path: testInfo.outputPath('vocabulary-mobile.png'), fullPage: true })
})

test('釋義開放依成員的單字配對紀錄，重載後卡片仍是正面', async ({ page, request }) => {
  await signInViaApi(page)
  const lesson = await ensureLesson(request, 'cloudberry-garden')
  await page.goto(`/lessons/${lesson.id}`)
  await page.getByRole('tab', { name: '單字', exact: true }).click()
  const panel = page.getByRole('tabpanel', { name: '單字', exact: true })
  await panel.getByRole('button', { name: '對答案', exact: true }).click()
  await expect(panel.getByRole('status').filter({ hasText: '答對' })).toBeVisible()
  await page.reload()
  await expect(card(panel, 'journal')).toHaveAttribute('aria-pressed', 'false')
  await expect(panel.getByText('先完成下方的單字配對並對答案，卡片背面才會顯示釋義。')).toHaveCount(0)
  await card(panel, 'journal').click()
  await expect(card(panel, 'journal')).toHaveAccessibleName(/A small publication read by the villagers\./)

  // 換一個成員：還沒做過單字配對，看不到釋義
  await signInViaApi(page)
  await page.reload()
  await expect(panel.getByRole('combobox', { name: 'journal', exact: true })).toBeEnabled()
  await expect(panel.getByText('先完成下方的單字配對並對答案，卡片背面才會顯示釋義。')).toBeVisible()
  await card(panel, 'journal').click()
  await expect(card(panel, 'journal')).not.toHaveAccessibleName(/A small publication read by the villagers\./)
})

test('單字 API 無資料時明確提示，可切回閱讀', async ({ page, request }) => {
  await signInViaApi(page)
  await syncSampleLessons(request)
  const lesson = await ensureLesson(request, 'cloudberry-garden')
  await page.route(`**/api/lessons/${lesson.id}/vocabulary`, route => route.fulfill({ json: { status: 'Missing', error: null, entries: [] } }))
  await page.goto(`/lessons/${lesson.id}`)
  await page.getByRole('tab', { name: '單字', exact: true }).click()
  await expect(page.getByRole('heading', { name: '這一課尚無單字資料' })).toBeVisible()
  await page.getByRole('tab', { name: '閱讀與聽力', exact: true }).click()
  await expect(page.getByRole('tabpanel', { name: '閱讀與聽力' })).toContainText('Cloudberry')
})

test('單字載入失敗可重試', async ({ page, request }) => {
  await signInViaApi(page)
  await syncSampleLessons(request)
  const lesson = await ensureLesson(request, 'cloudberry-garden')
  let fail = true
  await page.route(`**/api/lessons/${lesson.id}/vocabulary`, async route => {
    if (fail) await route.fulfill({ status: 503, json: { code: 'unavailable', message: '暫時讀不到單字表。' } })
    else await route.continue()
  })
  await page.goto(`/lessons/${lesson.id}`)
  await page.getByRole('tab', { name: '單字', exact: true }).click()
  await expect(page.getByRole('alert')).toContainText('暫時讀不到單字表。')
  fail = false
  await page.getByRole('button', { name: '重新載入單字表' }).click()
  await expect(card(page.getByRole('tabpanel', { name: '單字', exact: true }), 'journal')).toBeVisible()
})
