import { expect, test } from '@playwright/test'
import { ensureLesson, signInViaApi, openPractice } from './support'

for (const [label, answer, count] of [
  ['二選一', 'called', 20],
  ['段落選詞填空（一）', 'called', 10],
  ['段落選詞填空（二）', 'came', 10],
] as const) {
  test(`${label}：作答、批改、保存與成員隔離`, async ({ page, request }, testInfo) => {
    await signInViaApi(page)
    const lesson = await ensureLesson(request, 'cloudberry-garden')
    await page.goto(`/lessons/${lesson.id}`)
    await openPractice(page, '選詞')
    const panel = page.getByRole('tabpanel', { name: '練習', exact: true })
    await panel.getByRole('button', { name: label, exact: true }).click()
    await expect(panel.getByRole('combobox')).toHaveCount(count)
    await panel.getByRole('combobox').first().selectOption(answer)
    await panel.getByRole('button', { name: '對答案', exact: true }).click()
    await expect(panel.getByRole('status').filter({ hasText: '答對' })).toContainText(`答對 1 / ${count}`)
    await expect(panel.getByRole('combobox').first()).toHaveAccessibleDescription('答對')
    const mistakes = await (await page.request.get('/api/me/mistakes')).json()
    expect(mistakes).toHaveLength(count - 1)
    await page.setViewportSize({ width: 390, height: 844 })
    await page.emulateMedia({ colorScheme: 'dark' })
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
    if (!process.env.CI) await page.screenshot({ path: testInfo.outputPath('word-choice-mobile.png'), fullPage: true })
    await page.reload()
    await openPractice(page, '選詞')
    await panel.getByRole('button', { name: label, exact: true }).click()
    await expect(panel.getByRole('status').filter({ hasText: '答對' })).toContainText(`答對 1 / ${count}`)
    await panel.getByRole('button', { name: '只改錯的' }).click()
    await expect(panel.getByRole('combobox').first()).toBeDisabled()
    await expect(panel.getByRole('combobox').nth(1)).toBeFocused()
    await panel.getByRole('combobox').nth(1).selectOption({ index: 1 })
    const revised = await panel.getByRole('combobox').nth(1).inputValue()
    await panel.getByRole('button', { name: label === '二選一' ? '段落選詞填空（一）' : '二選一', exact: true }).click()
    await panel.getByRole('button', { name: label, exact: true }).click()
    await expect(panel.getByRole('combobox').nth(1)).toHaveValue(revised)
    await expect(panel.getByRole('button', { name: '對答案', exact: true })).toBeEnabled()
    await signInViaApi(page)
    await page.reload()
    await openPractice(page, '選詞')
    await panel.getByRole('button', { name: label, exact: true }).click()
    await expect(panel.getByRole('combobox').first()).toHaveValue('')
    await expect(panel.getByRole('button', { name: '對答案', exact: true })).toBeEnabled()
  })
}
