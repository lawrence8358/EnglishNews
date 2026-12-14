import { expect, test } from '@playwright/test'
import { ensureLesson, signInViaApi } from './support'

for (const mobile of [false, true]) {
  test(`討論與筆記：自動儲存、換分頁不遺失、儲存失敗可重試與成員隔離${mobile ? '（手機深色）' : '（桌面）'}`, async ({ page, request }, testInfo) => {
    if (mobile) {
      await page.setViewportSize({ width: 390, height: 844 })
      await page.emulateMedia({ colorScheme: 'dark' })
    }
    const member = await signInViaApi(page)
    const lesson = await ensureLesson(request, 'cloudberry-garden')
    await page.goto(`/lessons/${lesson.id}`)
    await page.getByRole('tab', { name: '討論與筆記', exact: true }).click()
    const note = page.getByLabel('課程筆記', { exact: true })
    const status = page.locator('.writing').getByRole('status')
    const question = page.locator('.writing details').first()
    const answer = page.getByLabel('第 1 題的回答', { exact: true })

    // 打字後自動儲存
    await note.fill('記得複習種子的用法。')
    await expect(status).toHaveText(/^已自動儲存（\d\d:\d\d）$/)
    await question.locator('summary').click()
    await answer.fill('I would plant a cloudberry seed.')
    // 馬上換分頁：還沒存的修改照樣送出
    const saved = page.waitForResponse((r) => r.url().endsWith(`/api/me/lessons/${lesson.id}/writing`) && r.request().method() === 'PUT')
    await page.getByRole('tab', { name: '閱讀與聽力', exact: true }).click()
    expect((await saved).status()).toBe(200)
    await page.reload()
    await page.getByRole('tab', { name: '討論與筆記', exact: true }).click()
    await expect(note).toHaveValue('記得複習種子的用法。')
    await question.locator('summary').click()
    await expect(answer).toHaveValue('I would plant a cloudberry seed.')
    if (!process.env.CI) await page.screenshot({ path: testInfo.outputPath('writing-editing.png'), fullPage: true })

    // 儲存失敗：草稿保留，顯示錯誤與「立即儲存」，重試可成功
    await page.route('**/api/me/lessons/*/writing', route => route.request().method() === 'PUT'
      ? route.fulfill({ status: 503, json: { message: '儲存暫時失敗，請重試。' } }) : route.continue())
    await answer.fill('I would plant two seeds.')
    await expect(page.locator('.writing').getByRole('alert')).toContainText('請重試')
    await expect(status).toHaveText('還沒存起來')
    await expect(answer).toHaveValue('I would plant two seeds.')
    // 上次儲存失敗時離開會先確認；取消就留在原地
    const leave = page.getByRole('link', { name: mobile ? '返回課程清單' : '切換成員', exact: true })
    page.once('dialog', dialog => dialog.dismiss())
    await leave.click()
    await expect(answer).toHaveValue('I would plant two seeds.')
    await page.unroute('**/api/me/lessons/*/writing')
    await page.getByRole('button', { name: '立即儲存', exact: true }).click()
    await expect(status).toHaveText(/^已自動儲存/)
    await expect(page.locator('.writing').getByRole('alert')).toHaveCount(0)
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
    if (!process.env.CI) await page.screenshot({ path: testInfo.outputPath('writing-saved.png'), fullPage: true })

    // 成員隔離：別的成員看不到；換回來仍在
    await signInViaApi(page)
    await page.reload()
    await expect(note).toHaveValue('')
    await page.request.post('/api/session', { data: { memberId: member.id, pin: '1234' } })
    await page.reload()
    await expect(note).toHaveValue('記得複習種子的用法。')
    await question.locator('summary').click()
    await expect(answer).toHaveValue('I would plant two seeds.')

    // 打完字立刻離開：不必確認，修改照樣存起來
    await note.fill('離開前的修改')
    const lastSave = page.waitForResponse((r) => r.url().endsWith(`/api/me/lessons/${lesson.id}/writing`) && r.request().method() === 'PUT')
    await leave.click()
    await expect(page).toHaveURL(mobile ? /\/lessons$/ : /members/)
    expect((await lastSave).status()).toBe(200)
    const writing = await (await page.request.get(`/api/me/lessons/${lesson.id}/writing`)).json()
    expect(writing.note).toBe('離開前的修改')
  })
}
