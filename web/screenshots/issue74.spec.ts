import { mkdir } from 'node:fs/promises'
import { spawnSync } from 'node:child_process'
import { fileURLToPath } from 'node:url'
import { expect, test } from '@playwright/test'

test('重拍 #74 複習、統計與筆記的桌機／手機淺深色', async ({ page }) => {
  test.setTimeout(180_000)
  const output = fileURLToPath(new URL('../../docs/images/issue74/', import.meta.url))
  await mkdir(output, { recursive: true })
  function detect() {
    const port = process.env.ISSUE74_DETECT_CDP
    if (!port) return
    const root = fileURLToPath(new URL('../../', import.meta.url))
    const result = process.platform === 'win32'
      ? spawnSync(`".agents\\skills\\impeccable\\scripts\\impeccable.cmd" detect --json --cdp ${port}`, { cwd: root, stdio: 'inherit', shell: true })
      : spawnSync('sh', ['.agents/skills/impeccable/scripts/impeccable', 'detect', '--json', '--cdp', port], { cwd: root, stdio: 'inherit' })
    expect(result.status).toBe(0)
  }
  await page.goto('/setup')
  expect((await page.request.post('/api/admin/setup', { data: { username: 'sampleadmin', password: 'sample-admin-password' } })).status()).toBe(201)
  const sync = await (await page.request.post('/api/sync')).json()
  await expect.poll(async () => (await (await page.request.get(`/api/sync/runs/${sync.runId}`)).json()).status, { timeout: 60_000 }).toBe('Succeeded')
  const probe = await (await page.request.post('/api/members', { data: { name: '答案檢查', pin: '1234' } })).json()
  await page.request.post('/api/session', { data: { memberId: probe.id, pin: '1234' } })
  const courses = await (await page.request.get('/api/me/lessons')).json()
  const course = courses.find((l: { slug: string }) => l.slug === 'cloudberry-garden')
  const data = await (await page.request.get(`/api/lessons/${course.id}/exercises`)).json()
  const responses = new Map<number, string[]>()
  for (const exercise of data.exercises.filter((e: { hasAnswers: boolean }) => e.hasAnswers)) {
    const checked = await (await page.request.post(`/api/me/exercises/${exercise.id}/attempts`, { data: { responses: exercise.questions.map(() => '') } })).json()
    if (checked.results) responses.set(exercise.id, checked.results.map((r: { answers: string[] }) => r.answers[0] ?? ''))
  }
  const member = await (await page.request.post('/api/members', { data: { name: '範例小樹', pin: '1234' } })).json()
  await page.request.post('/api/session', { data: { memberId: member.id, pin: '1234' } })
  const lessons = await (await page.request.get('/api/me/lessons')).json()
  const lesson = lessons.find((l: { slug: string }) => l.slug === 'cloudberry-garden')
  const writingUrl = `/api/me/lessons/${lesson.id}/writing`
  const writing = await (await page.request.get(writingUrl)).json()
  await page.request.put(writingUrl, { data: { note: '明天再複習 journal 和 harvest。記得先想一想，再翻面看答案。', answers: { [writing.questions[0].id]: 'I would plant a cloudberry seed and some mint for tea.' } } })
  for (const word of ['journal', 'harvest']) await page.request.post(`/api/me/lessons/${lesson.id}/flashcards`, { data: { word } })
  for (const exercise of data.exercises.filter((e: { hasAnswers: boolean }) => e.hasAnswers)) {
    await page.request.post(`/api/me/exercises/${exercise.id}/attempts`, { data: { responses: responses.get(exercise.id)?.map((answer, i) => i < 2 && exercise.kind === 'verb-tense' ? 'are' : answer) } })
  }
  await page.request.delete('/api/admin/session')
  for (const theme of ['light', 'dark']) {
    await page.addInitScript(theme => localStorage.setItem('englishnews-theme', theme), theme)
    for (const [name, width, height] of [['desktop', 1440, 900], ['mobile', 390, 844]] as const) {
      await page.setViewportSize({ width, height })
      for (const route of ['review', 'stats', 'notes']) {
        await page.goto(`/${route}`)
        if (route === 'review') await page.getByRole('button', { name: /翻面看答案/ }).click()
        if (route === 'stats') await expect(page.locator('.day')).toHaveCount(84)
        if (route === 'notes') { await expect(page.locator('.note-entry')).toHaveCount(2); if (name === 'desktop') await page.locator('.note-entry').last().click() }
        await page.evaluate(() => document.fonts.ready)
        await page.evaluate(() => window.scrollTo(0, 0))
        await page.screenshot({ path: `${output}${route}-${name}-${theme}.png`, fullPage: true, animations: 'disabled' })
        detect()
        if (route === 'notes' && name === 'mobile') {
          await page.locator('.note-entry').last().click()
          await page.evaluate(() => window.scrollTo(0, 0))
          await page.screenshot({ path: `${output}${route}-${name}-${theme}-editor.png`, fullPage: true, animations: 'disabled' })
          detect()
        }
        if (route === 'review' && name === 'mobile') {
          await page.getByRole('button', { name: /^錯題本/ }).click()
          await page.screenshot({ path: `${output}${route}-${name}-${theme}-mistakes.png`, fullPage: true, animations: 'disabled' })
          detect()
        }
      }
    }
  }
})
