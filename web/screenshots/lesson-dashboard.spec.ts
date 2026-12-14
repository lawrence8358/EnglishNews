import { mkdir } from 'node:fs/promises'
import { fileURLToPath } from 'node:url'
import { expect, test } from '@playwright/test'

test('課程清單桌機手機淺深色截圖', async ({ page }) => {
  test.setTimeout(120_000)
  const output = fileURLToPath(new URL('../../docs/images/issue72/', import.meta.url))
  await mkdir(output, { recursive: true })
  await page.goto('/setup')
  expect((await page.request.post('/api/admin/setup', { data: { username: 'sampleadmin', password: 'sample-admin-password' } })).status()).toBe(201)
  const sync = await (await page.request.post('/api/sync')).json()
  await expect.poll(async () => (await (await page.request.get(`/api/sync/runs/${sync.runId}`)).json()).status, { timeout: 60_000 }).toBe('Succeeded')
  const member = await (await page.request.post('/api/members', { data: { name: '範例小樹', pin: '1234' } })).json()
  await page.request.post('/api/session', { data: { memberId: member.id, pin: '1234' } })
  const lessons = await (await page.request.get('/api/me/lessons')).json()
  const lesson = lessons.find((l: { difficulty: string }) => l.difficulty === 'Easier')
  expect((await page.request.put(`/api/me/lessons/${lesson.id}/reading-position`, { data: { level: 3, paragraph: 2 } })).status()).toBe(204)
  const vocabulary = await (await page.request.get(`/api/lessons/${lesson.id}/vocabulary`)).json()
  if (vocabulary.entries.length) await page.request.post(`/api/me/lessons/${lesson.id}/flashcards`, { data: { word: vocabulary.entries[0].word } })
  await page.request.delete('/api/admin/session')
  await page.goto('/lessons')
  await expect(page.locator('.lesson-row')).toHaveCount(2)
  await expect(page.getByRole('region', { name: '繼續上次' })).toBeVisible()
  await expect(page.getByRole('heading', { name: '今天的複習', exact: true })).toBeVisible()
  for (const theme of ['light', 'dark']) {
    await page.setViewportSize({ width: 1440, height: 900 })
    await page.getByLabel('外觀', { exact: true }).filter({ visible: true }).selectOption(theme)
    for (const [name, width, height] of [['desktop', 1440, 900], ['mobile', 390, 844]] as const) {
      await page.setViewportSize({ width, height })
      await page.evaluate(() => document.fonts.ready)
      await page.screenshot({ path: `${output}${name}-${theme}.png`, fullPage: true, animations: 'disabled' })
    }
  }
})
