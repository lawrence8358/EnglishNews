import { expect, test, type Page } from '@playwright/test'
import { ensureLesson, signInViaApi, openPractice } from './support'

// 文法分頁的冠詞、介系詞、重組句子（#11）：沿用練習題主幹，在文法分頁的子切換中各完成一次作答與對答案。
// 站台由管理員從假原站（tests/fixtures/source-site 的虛構樣本）同步課程；作答、批改與錯題都走真實 API。

async function openGrammar(page: Page, request: Parameters<typeof ensureLesson>[0], slug = 'cloudberry-garden') {
  await signInViaApi(page)
  const lesson = await ensureLesson(request, slug)
  await page.goto(`/lessons/${lesson.id}`)
  await openPractice(page, '文法')
  return page.getByRole('tabpanel', { name: '練習', exact: true })
}

test('文法分頁有四種練習可以切換', async ({ page, request }) => {
  const panel = await openGrammar(page, request)
  const kinds = panel.getByRole('group', { name: '文法練習種類' })
  await expect(kinds.getByRole('button')).toHaveText(['動詞時態填空', '冠詞 a / an / the', '介系詞', '重組句子'])
  await expect(kinds.getByRole('button', { name: '動詞時態填空' })).toHaveAttribute('aria-pressed', 'true')
  await kinds.getByRole('button', { name: '重組句子' }).click()
  await expect(kinds.getByRole('button', { name: '重組句子' })).toHaveAttribute('aria-pressed', 'true')
  await expect(kinds.getByRole('button', { name: '動詞時態填空' })).toHaveAttribute('aria-pressed', 'false')
  await expect(panel.getByRole('textbox')).toHaveCount(0)
})

test('冠詞：從下拉選單選冠詞、對答案、看到對錯與正確答案，錯的進錯題，重新整理仍看得到', async ({ page, request }, testInfo) => {
  const panel = await openGrammar(page, request)
  await panel.getByRole('button', { name: '冠詞 a / an / the' }).click()
  await expect(panel).toContainText("Mira watches")
  await expect(panel.getByRole('combobox')).toHaveCount(17)
  // 題目不含答案：下拉選單一開始都沒選，只有這一頁的選項
  await expect(panel.getByRole('combobox', { name: '第 1 格' })).toHaveValue('')
  await expect(panel.getByRole('combobox', { name: '第 1 格' }).locator('option')).toHaveText(['選擇', 'a', 'an', 'the'])

  await panel.getByRole('combobox', { name: '第 1 格' }).selectOption('the')
  await panel.getByRole('combobox', { name: '第 2 格' }).selectOption('a')
  await panel.getByRole('combobox', { name: '第 3 格' }).selectOption('a')
  await expect(panel).toContainText('已填 3 / 17 格')
  await expect(panel).toContainText('還有 14 格沒作答')
  if (!process.env.CI) await page.screenshot({ path: testInfo.outputPath('articles-answering.png'), fullPage: true })

  const submitted = page.waitForResponse((r) => /\/api\/me\/exercises\/\d+\/attempts$/.test(r.url()) && r.request().method() === 'POST')
  await panel.getByRole('button', { name: '對答案' }).click()
  expect((await submitted).status()).toBe(200)

  const score = panel.getByRole('status').filter({ hasText: '答對' })
  await expect(score).toContainText('答對 2 / 17')
  await expect(score).toContainText('錯的 15 題已加入錯題')
  await expect(score).toBeFocused()
  await expect(panel.getByRole('combobox', { name: '第 1 格' })).toHaveAccessibleDescription('答對')
  await expect(panel.getByRole('combobox', { name: '第 3 格' })).toHaveAccessibleDescription('答錯，正確答案：the')
  await expect(panel.getByRole('combobox', { name: '第 1 格' })).toBeDisabled()
  await expect(panel.locator('.gap.is-right')).toHaveCount(2)
  await expect(panel.locator('.gap.is-wrong')).toHaveCount(15)
  if (!process.env.CI) await page.screenshot({ path: testInfo.outputPath('articles-checked.png'), fullPage: true })

  const mistakes = (await (await page.request.get('/api/me/mistakes')).json()) as { kind: string; position: number; answers: string[] }[]
  expect(mistakes).toHaveLength(15)
  expect(new Set(mistakes.map((m) => m.kind))).toEqual(new Set(['articles']))
  expect(mistakes.find((m) => m.position === 2)?.answers).toEqual(['the'])

  // 只改錯的：答對的鎖住，錯的清空，改完再對一次
  await panel.getByRole('button', { name: '只改錯的' }).click()
  await expect(panel.getByRole('combobox', { name: '第 3 格' })).toBeFocused()
  await expect(panel.getByRole('combobox', { name: '第 1 格' })).toBeDisabled()
  await panel.getByRole('combobox', { name: '第 3 格' }).selectOption('the')
  await panel.getByRole('button', { name: '對答案' }).click()
  await expect(score).toContainText('答對 3 / 17')

  await page.reload()
  await openPractice(page, '文法')
  await panel.getByRole('button', { name: '冠詞 a / an / the' }).click()
  await expect(panel.getByRole('status').filter({ hasText: '答對' })).toContainText('答對 3 / 17')
  await expect(panel.getByRole('combobox', { name: '第 3 格' })).toHaveValue('the')
})

test('介系詞：下拉選單選介系詞、對答案、看到對錯', async ({ page, request }) => {
  const panel = await openGrammar(page, request)
  await panel.getByRole('button', { name: '介系詞', exact: true }).click()
  await expect(panel.getByRole('combobox')).toHaveCount(17)
  await expect(panel.getByRole('combobox', { name: '第 1 格' }).locator('option'))
    .toHaveText(["\u9078\u64c7", "above", "behind", "beside", "in", "on", "under", "with"])

  await panel.getByRole('combobox', { name: '第 1 格' }).selectOption('on')
  await panel.getByRole('combobox', { name: '第 2 格' }).selectOption('with')
  await panel.getByRole('combobox', { name: '第 3 格' }).selectOption('in')
  await panel.getByRole('button', { name: '對答案' }).click()

  const score = panel.getByRole('status').filter({ hasText: '答對' })
  await expect(score).toContainText('答對 2 / 17')
  await expect(panel.getByRole('combobox', { name: '第 2 格' })).toHaveAccessibleDescription('答對')
  await expect(panel.getByRole('combobox', { name: '第 3 格' })).toHaveAccessibleDescription('答錯，正確答案：under')
  const mistakes = (await (await page.request.get('/api/me/mistakes')).json()) as { kind: string }[]
  expect(mistakes).toHaveLength(15)
  expect(mistakes.every((m) => m.kind === 'prepositions')).toBe(true)
})

test('重組句子：點字詞排句子、可撤回、對答案看到對錯', async ({ page, request }, testInfo) => {
  const panel = await openGrammar(page, request)
  await panel.getByRole('button', { name: '重組句子' }).click()
  await expect(panel.getByRole('listitem')).toHaveCount(10)

  const placed = (n: number) => panel.getByRole('group', { name: `第 ${n} 題，排好的句子` })
  const pool = (n: number) => panel.getByRole('group', { name: `第 ${n} 題，可選的字詞` })
  const tile = (n: number, word: string) => pool(n).getByRole('button', { name: word, exact: true })

  // 第 1 題：打亂的字詞須排成完整的虛構花園句子。
  await expect(placed(1)).toContainText('點下面的字詞，依序排成句子')
  await expect(pool(1).getByRole('button')).toHaveText(['above', 'moonflowers', 'grows', "warm", 'the', 'town', 'Mira'])
  await tile(1, 'above').click()
  await tile(1, 'grows').click()
  await expect(placed(1).getByRole('button')).toHaveText(['above', 'grows'])
  await expect(tile(1, 'above')).toHaveAttribute('aria-disabled', 'true')

  // 撤回：點排好的字詞可以撤回那一個，字詞回到字詞區並取回焦點
  await placed(1).getByRole('button', { name: 'above，撤回' }).click()
  await expect(placed(1).getByRole('button')).toHaveText(['grows'])
  await expect(tile(1, 'above')).not.toHaveAttribute('aria-disabled', 'true')
  await expect(tile(1, 'above')).toBeFocused()
  // 撤回上一個、全部重排
  await panel.getByRole('button', { name: '撤回上一個' }).first().click()
  await expect(placed(1)).toContainText('點下面的字詞，依序排成句子')
  await tile(1, 'grows').click()
  await panel.getByRole('button', { name: '全部重排' }).first().click()
  await expect(placed(1).getByRole('button')).toHaveCount(0)

  for (const word of ['Mira', 'grows', "warm", 'moonflowers', 'above', 'the', 'town']) await tile(1, word).click()
  await expect(placed(1).getByRole('button')).toHaveCount(7)
  await expect(placed(1)).toContainText('.')
  await expect(panel).toContainText('已排好 1 / 10 題')

  // 第 2 題故意排錯順序：把 beetle 放在 The 前面。
  for (const word of ['beetle', 'The', 'carries', 'warm', 'water', 'for', 'Mira']) await tile(2, word).click()
  // 第 3 題只排一半：沒排完算沒作答
  await tile(3, 'Paper').click()
  if (!process.env.CI) await page.screenshot({ path: testInfo.outputPath('jumble-answering.png'), fullPage: true })

  const submitted = page.waitForResponse((r) => /\/api\/me\/exercises\/\d+\/attempts$/.test(r.url()) && r.request().method() === 'POST')
  await panel.getByRole('button', { name: '對答案' }).click()
  const body = (await (await submitted).json()) as { results: { response: string; correct: boolean }[] }
  expect(body.results[0].response).toBe("Mira grows warm moonflowers above the town.")

  const score = panel.getByRole('status').filter({ hasText: '答對' })
  await expect(score).toContainText('答對 1 / 10')
  await expect(score).toContainText('錯的 9 題已加入錯題')
  await expect(score).toBeFocused()
  await expect(panel.locator('.jq.is-right')).toHaveCount(1)
  await expect(panel.locator('.jq.is-wrong')).toHaveCount(9)
  await expect(panel.locator('.jq.is-right .jq-sentence')).toHaveText("Mira grows warm moonflowers above the town.")
  await expect(panel.locator('.jq.is-wrong').nth(0)).toContainText('The beetle carries warm water for Mira.')
  await expect(panel.locator('.jq.is-wrong').nth(0).locator('.jq-sentence')).toHaveText('beetle The carries warm water for Mira.')
  await expect(panel.locator('.jq.is-wrong').nth(1).locator('.jq-empty')).toHaveText('沒有排')
  if (!process.env.CI) await page.screenshot({ path: testInfo.outputPath('jumble-checked.png'), fullPage: true })

  const mistakes = (await (await page.request.get('/api/me/mistakes')).json()) as { kind: string; position: number; answers: string[]; lastResponse: string }[]
  expect(mistakes).toHaveLength(9)
  expect(mistakes.every((m) => m.kind === 'jumble')).toBe(true)
  expect(mistakes.find((m) => m.position === 1)?.answers).toEqual(['The beetle carries warm water for Mira.'])
  expect(mistakes.find((m) => m.position === 2)?.lastResponse).toBe('')

  // 只改錯的：答對的句子鎖住，錯的重排，焦點到第一個要改的題目
  await panel.getByRole('button', { name: '只改錯的' }).click()
  await expect(tile(2, 'Mira')).toBeFocused()
  await expect(panel.locator('.jq-sentence')).toHaveText("Mira grows warm moonflowers above the town.")
  for (const word of ['The', 'beetle', 'carries', 'warm', 'water', 'for', 'Mira']) await tile(2, word).click()
  await panel.getByRole('button', { name: '對答案' }).click()
  await expect(score).toContainText('答對 2 / 10')

  await page.reload()
  await openPractice(page, '文法')
  await panel.getByRole('button', { name: '重組句子' }).click()
  await expect(panel.getByRole('status').filter({ hasText: '答對' })).toContainText('答對 2 / 10')
})

test('手機深色：冠詞與重組句子作答不會橫向溢出', async ({ page, request }, testInfo) => {
  await page.setViewportSize({ width: 390, height: 844 })
  await page.emulateMedia({ colorScheme: 'dark' })
  const panel = await openGrammar(page, request, 'clockwork-fox')
  await panel.getByRole('button', { name: '冠詞 a / an / the' }).click()
  await panel.getByRole('combobox', { name: '第 1 格' }).selectOption('A')
  await panel.getByRole('button', { name: '對答案' }).click()
  await expect(panel.getByRole('status').filter({ hasText: '答對' })).toContainText('答對 1 / 15')
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
  if (!process.env.CI) await page.screenshot({ path: testInfo.outputPath('articles-mobile.png'), fullPage: true })

  await panel.getByRole('button', { name: '重組句子' }).click()
  for (const word of ['more', 'and', 'more', 'clockwork', 'foxes', 'are', 'walking', 'home']) {
    // 同一個字出現兩次（more）：每次點還沒用掉的那一個（已用掉的是 aria-disabled）
    await panel.getByRole('group', { name: '第 1 題，可選的字詞' }).getByRole('button', { name: word, exact: true })
      .and(page.locator(':not([aria-disabled="true"])')).first().click()
  }
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
  if (!process.env.CI) await page.screenshot({ path: testInfo.outputPath('jumble-mobile.png'), fullPage: true })
})
