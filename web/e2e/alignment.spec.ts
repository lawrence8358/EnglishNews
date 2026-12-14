import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { expect, test } from '@playwright/test'
import { ensureLesson, signInViaApi, signInAdminViaApi } from './support'
import { completedSentenceAt, shadowWaitSeconds, timingRatios, sentenceAt } from '../src/sentenceTiming'

test('時間軸比例換算與片頭：沒有時間軸不估算，有時間軸依秒數找句子', () => {
  expect(timingRatios(undefined, 2)).toEqual([])
  const ratios = timingRatios({ sentenceStarts: [7, 12], durationSeconds: 20 }, 2)
  expect(ratios.map(r => r * 40)).toEqual([14, 24, 40])
  expect(sentenceAt(ratios, 6 / 20)).toBe(-1)
  expect(sentenceAt(ratios, 7 / 20)).toBe(0)
  expect(sentenceAt(ratios, 13 / 20)).toBe(1)
})

test('句尾以秒數判定：長片頭、明確句尾、句間空白與慢速不提早停', () => {
  const starts = timingRatios({ sentenceStarts: [12, 24], durationSeconds: 120 }, 2)
  const ends = [16.25 / 120, 28 / 120]
  for (const duration of [120, 240]) {
    const scale = duration / 120
    expect(sentenceAt(starts, 10 * scale / duration)).toBe(-1)
    expect(completedSentenceAt(ends, 10 * scale, duration)).toBe(-1)
    expect(completedSentenceAt(ends, 16.25 * scale - 0.001, duration)).toBe(-1)
    expect(completedSentenceAt(ends, 16.25 * scale, duration)).toBe(0)
    expect(completedSentenceAt(ends, 20 * scale, duration)).toBe(0)
    expect(completedSentenceAt(ends, 28 * scale, duration)).toBe(1)
    expect(shadowWaitSeconds(starts[0], ends[0], duration)).toBeCloseTo(4.25 * scale + 1)
  }
  expect(completedSentenceAt([], 10, 120)).toBe(-1)
  expect(completedSentenceAt(ends, 10, 0)).toBe(-1)
  expect(shadowWaitSeconds(12 / 120, 12.5 / 120, 120)).toBe(2)
  // 舊版只有句首時，仍沿用下一句句首作為句尾，但不把片頭加進句長。
  expect(shadowWaitSeconds(starts[0], starts[1], 120)).toBe(13)
})

test('有時間軸才亮句、點句跳轉與課文逐句重播；北美不套用英國結果', async ({ page, request }) => {
  await signInViaApi(page)
  const lesson = await ensureLesson(request, 'cloudberry-garden')
  const level = await (await request.get(`/api/lessons/${lesson.id}/levels/3`)).json()
  const count = level.paragraphs.flatMap((p: { sentences: string[] }) => p.sentences).length
  await page.route(new RegExp(`/api/lessons/${lesson.id}/audio(?:\\?.*)?$`), async route => {
    const response = await route.fetch()
    const json = await response.json()
    for (const track of json.tracks) if (track.kind === 'medium-british') {
      track.timing = { sentenceStarts: Array.from({ length: count }, (_, i) => 10 + i * 3), sentenceEnds: null, durationSeconds: 100 }
    }
    await route.fulfill({ response, json })
  })
  const silence = readFileSync(fileURLToPath(new URL('../../tests/fixtures/source-site/audio/silence.mp3', import.meta.url)))
  const body = Buffer.concat(Array.from({ length: 96 }, () => silence))
  await page.route(`**/api/lessons/${lesson.id}/audio/*`, route => {
    const start = Number(/^bytes=(\d+)-/.exec(route.request().headers()['range'] ?? '')?.[1] ?? 0)
    return route.fulfill({ status: 206, headers: { 'Content-Type': 'audio/mpeg', 'Accept-Ranges': 'bytes', 'Content-Range': `bytes ${start}-${body.length - 1}/${body.length}` }, body: body.subarray(start) })
  })
  await page.goto(`/lessons/${lesson.id}`)
  const panel = page.getByRole('region', { name: '聽這一課' })
  const highlight = panel.getByRole('switch', { name: '課文亮句' })
  await expect(highlight).toHaveCount(0)
  await expect(panel.getByRole('radio', { name: '逐句重播' })).toHaveCount(0)
  const lit = page.locator('.sentence.is-playing')
  await expect(lit).toHaveCount(0)
  await panel.getByRole('radio', { name: '中速（英國）' }).check()
  await expect(highlight).toBeEnabled()
  const audio = panel.locator('audio').first()
  await expect.poll(() => audio.evaluate((a: HTMLAudioElement) => a.duration)).toBeGreaterThan(15)
  const duration = await audio.evaluate((a: HTMLAudioElement) => a.duration)
  // 片頭仍不亮句，進入已對齊起點才亮第一句。
  await audio.evaluate((a: HTMLAudioElement) => { a.currentTime = a.duration * 0.05; a.dispatchEvent(new Event('play')); a.dispatchEvent(new Event('timeupdate')) })
  await expect(lit).toHaveCount(0)
  await audio.evaluate((a: HTMLAudioElement) => { a.currentTime = a.duration * 0.105; a.dispatchEvent(new Event('timeupdate')) })
  await expect(lit).toHaveText(await page.locator('.sentence').first().innerText())
  const fourth = page.locator('.sentence').nth(3)
  await fourth.dispatchEvent('click')
  await expect(lit).toHaveText(await fourth.innerText())
  expect(await audio.evaluate((a: HTMLAudioElement) => a.currentTime)).toBeCloseTo(duration * 0.19, 0)
  await page.screenshot({ path: 'test-results/aligned-reading.png', fullPage: true })
  await panel.getByRole('radio', { name: '逐句重播' }).check()
  await expect(panel.getByText(`第 1 / ${count} 句`)).toBeVisible()
  await panel.getByRole('button', { name: '播放這一句' }).click()
  const replay = panel.locator('audio').nth(1)
  await expect.poll(() => replay.evaluate((a: HTMLAudioElement) => a.currentTime)).toBeGreaterThan(duration * 0.09)
  await expect(panel.getByRole('button', { name: '重播這一句', exact: true }).first()).toBeVisible()
  await panel.getByRole('radio', { name: '整課播放' }).check()
  await panel.getByRole('radio', { name: '中速（北美）' }).check()
  await expect(highlight).toHaveCount(0)
  await expect(lit).toHaveCount(0)
})

test('管理頁提供一次性權杖與停用、重新產生操作', async ({ page }) => {
  await signInAdminViaApi(page)
  await page.setViewportSize({ width: 390, height: 844 })
  await page.goto('/admin/account')
  await expect(page.getByRole('heading', { name: '逐句時間軸' })).toBeVisible()
  await page.getByRole('button', { name: '建立對齊工具權杖' }).click()
  const input = page.getByLabel('新權杖（只顯示這一次）')
  await expect(input).toHaveValue(/^[a-f0-9]{64}$/)
  const old = await input.inputValue()
  await page.getByRole('button', { name: /^重新產生權杖/ }).last().click()
  await expect(input).not.toHaveValue(old)
  await page.getByRole('button', { name: '已複製，隱藏權杖' }).click()
  await expect(input).toHaveCount(0)
  await page.getByRole('button', { name: /^停用權杖/ }).first().click()
  await page.screenshot({ path: 'test-results/aligner-admin-mobile.png', fullPage: true })
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true)
  await page.setViewportSize({ width: 1280, height: 844 })
  await page.emulateMedia({ colorScheme: 'dark' })
  await page.screenshot({ path: 'test-results/aligner-admin-desktop-dark.png', fullPage: true })
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true)
})
