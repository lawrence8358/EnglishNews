import { expect, test } from '@playwright/test'
import { ensureLesson, signInViaApi } from './support'

for (const mobile of [false, true]) {
  test(`討論題：點選重複字詞、撤回與重來、批改及保存${mobile ? '（手機深色）' : '（桌面）'}`, async ({ page, request }, testInfo) => {
    if (mobile) {
      await page.setViewportSize({ width: 390, height: 844 })
      await page.emulateMedia({ colorScheme: 'dark' })
    }
    await signInViaApi(page)
    const lesson = await ensureLesson(request, 'cloudberry-garden')
    await page.goto(`/lessons/${lesson.id}`)
    await page.getByRole('tab', { name: '討論與筆記', exact: true }).click()
    const panel = page.getByRole('tabpanel', { name: '討論與筆記' })
    const pool = panel.getByRole('group', { name: '可選字詞' })
    const answer = panel.getByRole('status', { name: '排好的問句' })
    await pool.getByRole('button', { name: 'you', exact: true }).first().click()
    await pool.getByRole('button', { name: 'you', exact: true }).last().click()
    await expect(answer).toHaveText('you you')
    await panel.getByRole('button', { name: '撤回最後一個' }).click()
    await expect(answer).toHaveText('you')
    await panel.getByRole('button', { name: '重來本題' }).click()
    await expect(answer).toContainText('從下方字詞開始排列')
    for (const word of 'Which seed would you plant if you lived on a cloud ?'.split(' ')) {
      await pool.getByRole('button', { name: word, exact: true, disabled: false }).first().click()
    }
    await panel.getByRole('button', { name: '下一題' }).click()
    await expect(panel.getByRole('heading', { name: '第 2 / 20 題' })).toBeVisible()
    await panel.getByRole('button', { name: '上一題' }).click()
    await expect(answer).toHaveText('Which seed would you plant if you lived on a cloud ?')
    if (!process.env.CI) await page.screenshot({ path: testInfo.outputPath('discussion-answering.png'), fullPage: true })
    await panel.getByRole('button', { name: '對答案', exact: true }).click()
    await expect(panel.locator('#discussion-score')).toContainText('答對 1 / 20')
    await expect(panel.locator('#discussion-score')).toBeFocused()
    await expect(panel.locator('.verdict')).toHaveText('答對')
    await panel.getByRole('button', { name: '下一題' }).click()
    await expect(panel.locator('.verdict')).toContainText('答錯，正確答案：')
    const mistakes = await (await page.request.get('/api/me/mistakes')).json()
    expect(mistakes).toHaveLength(19)
    expect(mistakes.every((m: { kind: string }) => m.kind === 'discussion-questions')).toBe(true)
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
    if (!process.env.CI) await page.screenshot({ path: testInfo.outputPath('discussion-checked.png'), fullPage: true })
    await page.reload()
    await page.getByRole('tab', { name: '討論與筆記', exact: true }).click()
    await expect(panel.locator('#discussion-score')).toContainText('答對 1 / 20')
    await expect(answer).toHaveText('Which seed would you plant if you lived on a cloud ?')
    // 共用 ExercisePanel 的訂正流程：答對題保留並鎖定，只清除錯題。
    await panel.getByRole('button', { name: '只改錯的' }).click()
    await expect(answer).toHaveText('Which seed would you plant if you lived on a cloud ?')
    await expect(pool.getByRole('button', { disabled: false })).toHaveCount(0)
    await panel.getByRole('button', { name: '下一題' }).click()
    await expect(answer).toContainText('從下方字詞開始排列')
    for (const word of "How could a beetle carry a watering can ?".split(' ')) {
      await pool.getByRole('button', { name: word, exact: true, disabled: false }).first().click()
    }
    await panel.getByRole('button', { name: '對答案', exact: true }).click()
    await expect(panel.locator('#discussion-score')).toContainText('答對 2 / 20')
    await panel.getByRole('button', { name: '全部重做' }).click()
    await expect(answer).toContainText('從下方字詞開始排列')
    await expect(panel.getByRole('button', { name: '對答案', exact: true })).toBeEnabled()
  })
}
