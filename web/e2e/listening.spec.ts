import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { expect, test, type Page, type APIRequestContext } from '@playwright/test'
import { ensureLesson, signInViaApi } from './support'

// 閱讀與聽力分頁的播放器（#7、#17，#73 併進閱讀頁）：站台從假原站（tests/fixtures/source-site）同步課程，音檔已存在本機；
// 這裡驗證切換語速／口音、播放、逐句重播、A-B 循環、課文亮句與跟讀，以及網頁任何地方都沒有指向原站的資源。

const silence = readFileSync(fileURLToPath(new URL('../../tests/fixtures/source-site/audio/silence.mp3', import.meta.url)))

/** 把同一段靜音 MP3 重複 n 次（MP3 是一個個獨立的音框，可直接串接），做出較長的音檔。 */
const silenceFor = (copies: number) => Buffer.concat(Array.from({ length: copies }, () => silence))

/** 假的較長音檔，要像真的 API 一樣支援 Range 請求（沒有 Range，瀏覽器不能拖曳進度）。 */
async function serveAudio(page: Page, url: string, copies: number) {
  const body = silenceFor(copies)
  await page.route(url, (route) => {
    const range = /^bytes=(\d*)-(\d*)$/.exec(route.request().headers()['range'] ?? '')
    const headers = { 'Content-Type': 'audio/mpeg', 'Accept-Ranges': 'bytes' }
    if (!range) return route.fulfill({ status: 200, headers, body })
    const start = range[1] ? Number(range[1]) : Math.max(body.length - Number(range[2]), 0)
    const end = range[1] && range[2] ? Math.min(Number(range[2]), body.length - 1) : body.length - 1
    return route.fulfill({
      status: 206,
      headers: { ...headers, 'Content-Range': `bytes ${start}-${end}/${body.length}` },
      body: body.subarray(start, end + 1),
    })
  })
}

/** 開課程頁（預設就是閱讀與聽力分頁），回傳播放器。 */
async function openListening(page: Page, lessonId: number) {
  await page.goto(`/lessons/${lessonId}`)
  const panel = page.getByRole('tabpanel', { name: '閱讀與聽力' }).getByRole('region', { name: '聽這一課' })
  await expect(panel.getByRole('button', { name: '播放', exact: true })).toBeVisible()
  return panel
}

test('播放器預設北美中速，切換語速後播放', async ({ page, request }) => {
  await signInViaApi(page)
  const lesson = await ensureLesson(request, 'cloudberry-garden')
  const panel = await openListening(page, lesson.id)

  // 6 種語速／口音，預設北美中速；音檔由本站提供
  const speeds = panel.getByRole('group', { name: '語速與口音' }).getByRole('radio')
  await expect(speeds).toHaveCount(6)
  await expect(panel.getByRole('radio', { name: '中速（北美）' })).toBeChecked()
  await expect(panel.getByText('北美・中速')).toBeVisible()
  await expect(panel.locator('audio')).toHaveAttribute('src', `/api/lessons/${lesson.id}/audio/medium-american`)

  // 切換到「快」：音檔位址跟著換（瀏覽器一換音檔就會預先載入，所以先開始等回應再切換）
  const audioResponse = page.waitForResponse((r) => r.url().includes(`/api/lessons/${lesson.id}/audio/faster`) && [200, 206].includes(r.status()))
  await panel.getByRole('radio', { name: '快', exact: true }).check()
  await expect(panel.locator('audio')).toHaveAttribute('src', `/api/lessons/${lesson.id}/audio/faster`)
  await expect(panel.getByText('快速', { exact: true })).toBeVisible()

  // 播放：音檔由本站提供（瀏覽器以 Range 請求取得），播完後按鈕變成「重播」
  await audioResponse
  await panel.getByRole('button', { name: '播放', exact: true }).click()
  await expect(panel.getByRole('button', { name: '重播' })).toBeVisible()
  await expect(panel.locator('audio')).toHaveJSProperty('ended', true)

})

test('切換語速時從相同的進度比例接著播放', async ({ page, request }) => {
  await signInViaApi(page)
  const lesson = await ensureLesson(request, 'cloudberry-garden')
  // 慢速約 10 秒、快速約 5 秒：同一個秒數不是課文的同一處，所以要依比例換算
  await serveAudio(page, `**/api/lessons/${lesson.id}/audio/slower`, 48)
  await serveAudio(page, `**/api/lessons/${lesson.id}/audio/faster`, 24)
  const panel = await openListening(page, lesson.id)

  await panel.getByRole('radio', { name: '慢', exact: true }).check()
  const audio = panel.locator('audio')
  await expect.poll(() => audio.evaluate((a: HTMLAudioElement) => a.duration)).toBeGreaterThan(9)

  // 拖到 40% 的位置（暫停中）
  const slow = await audio.evaluate((a: HTMLAudioElement) => a.duration)
  await panel.getByRole('slider', { name: '播放進度' }).evaluate((input: HTMLInputElement, seconds) => {
    input.value = String(seconds)
    input.dispatchEvent(new Event('input', { bubbles: true }))
  }, Math.floor(slow * 0.4))
  await expect.poll(() => audio.evaluate((a: HTMLAudioElement) => a.currentTime)).toBeGreaterThan(3.5)

  await panel.getByRole('radio', { name: '快', exact: true }).check()
  await expect.poll(() => audio.evaluate((a: HTMLAudioElement) => a.duration)).toBeLessThan(slow * 0.6)
  const fast = await audio.evaluate((a: HTMLAudioElement) => a.duration)
  const position = await audio.evaluate((a: HTMLAudioElement) => a.currentTime)
  expect(position / fast).toBeGreaterThan(0.3)
  expect(position / fast).toBeLessThan(0.5)
  // 暫停中切換，換好之後仍是暫停
  await expect(panel.getByRole('button', { name: '播放', exact: true })).toBeVisible()
})

test('播放控制可用鍵盤操作', async ({ page, request }) => {
  await signInViaApi(page)
  const lesson = await ensureLesson(request, 'cloudberry-garden')
  await serveAudio(page, `**/api/lessons/${lesson.id}/audio/medium-american`, 96)
  const panel = await openListening(page, lesson.id)
  const audio = panel.locator('audio')
  await expect.poll(() => audio.evaluate((a: HTMLAudioElement) => a.duration)).toBeGreaterThan(15)

  // Tab 走到播放鈕，空白鍵播放、再按一次暫停
  const play = panel.getByRole('button', { name: '播放', exact: true })
  await play.focus()
  await page.keyboard.press('Space')
  await expect(panel.getByRole('button', { name: '暫停' })).toBeVisible()
  await expect(audio).toHaveJSProperty('paused', false)
  await page.keyboard.press('Space')
  await expect(panel.getByRole('button', { name: '播放', exact: true })).toBeVisible()
  await expect(audio).toHaveJSProperty('paused', true)

  // ← → 快退、快進 5 秒
  await page.keyboard.press('ArrowRight')
  await expect.poll(() => audio.evaluate((a: HTMLAudioElement) => Math.round(a.currentTime))).toBeGreaterThanOrEqual(5)
  await page.keyboard.press('ArrowRight')
  await expect.poll(() => audio.evaluate((a: HTMLAudioElement) => Math.round(a.currentTime))).toBeGreaterThanOrEqual(10)
  await page.keyboard.press('ArrowLeft')
  await expect.poll(() => audio.evaluate((a: HTMLAudioElement) => Math.round(a.currentTime))).toBeLessThan(10)

  // 進度條可用方向鍵微調，並有可讀的時間文字
  const seek = panel.getByRole('slider', { name: '播放進度' })
  await seek.focus()
  const before = await audio.evaluate((a: HTMLAudioElement) => a.currentTime)
  await page.keyboard.press('ArrowRight')
  await expect.poll(() => audio.evaluate((a: HTMLAudioElement) => a.currentTime)).toBeGreaterThan(before)
  await expect(seek).toHaveAttribute('aria-valuetext', /^\d+:\d\d，共 0:\d\d$/)

  // 語速／口音是單選群組：方向鍵換下一個
  const american = panel.getByRole('radio', { name: '中速（北美）' })
  await american.focus()
  await page.keyboard.press('ArrowRight')
  await expect(panel.getByRole('radio', { name: '中速（英國）' })).toBeChecked()
  await expect(panel.locator('audio')).toHaveAttribute('src', `/api/lessons/${lesson.id}/audio/medium-british`)
})

test('前端頁面沒有任何指向原站的音檔、圖片或連結，也沒有連到站外的請求', async ({ page, request }) => {
  await signInViaApi(page)
  const lesson = await ensureLesson(request, 'cloudberry-garden')
  const site = new URL(test.info().project.use.baseURL!)
  const outside: string[] = []
  page.on('request', (r) => {
    const url = new URL(r.url())
    if (['http:', 'https:'].includes(url.protocol) && url.host !== site.host) outside.push(r.url())
  })

  const checkLinks = async () => {
    const urls = await page.evaluate(() =>
      [...document.querySelectorAll('audio, source, img, a, link, script, iframe')].flatMap((e) =>
        ['src', 'href'].map((a) => e.getAttribute(a)).filter((v): v is string => !!v),
      ),
    )
    for (const url of urls) expect(url, '頁面不可指向原站').not.toMatch(/breakingnewsenglish/i)
    for (const url of urls.filter((u) => /^https?:/i.test(u))) {
      expect(new URL(url).host, `${url} 不是本站的位址`).toBe(site.host)
    }
  }

  await page.goto('/lessons')
  await expect(page.getByRole('link', { name: /Cloudberry/ })).toBeVisible()
  await checkLinks()

  await openListening(page, lesson.id)
  await checkLinks()
  for (const tab of ['單字', '練習', '討論與筆記', '閱讀與聽力']) {
    await page.getByRole('tab', { name: tab }).click()
    await checkLinks()
  }
  expect(outside, '不應有連到站外的請求').toEqual([])
})

// ── 逐句重播、A-B 循環、課文亮句（#17、#73） ───────────────────────────────

/** 拖進度條到第 seconds 秒（暫停中）。 */
async function seekSlider(panel: ReturnType<Page['getByRole']>, seconds: number) {
  await panel.getByRole('slider', { name: '播放進度' }).evaluate((input: HTMLInputElement, value) => {
    input.value = String(value)
    input.dispatchEvent(new Event('input', { bubbles: true }))
  }, seconds)
}

test('A-B 循環：標記起點與終點後循環播放，可清除', async ({ page, request }) => {
  await signInViaApi(page)
  const lesson = await ensureLesson(request, 'cloudberry-garden')
  await serveAudio(page, `**/api/lessons/${lesson.id}/audio/medium-american`, 96)
  const panel = await openListening(page, lesson.id)
  const audio = panel.locator('audio')
  await expect.poll(() => audio.evaluate((a: HTMLAudioElement) => a.duration)).toBeGreaterThan(15)
  // 原生音訊裝置在多瀏覽器並行時可能已回報 play，卻不推進 currentTime。
  // 只替換外部媒體時間軸；頁面操作、Vue 事件及真正的 40 ms 循環計時器都照常執行。
  const now = new Date('2026-12-13T00:00:00Z')
  await page.clock.install({ time: now })
  await page.clock.pauseAt(new Date(now.getTime() + 1_000))
  await audio.evaluate((a: HTMLAudioElement) => {
    let position = 0
    let startedAt: number | null = null
    const currentTime = () => position + (startedAt === null ? 0 : (Date.now() - startedAt) / 1_000)
    Object.defineProperties(a, {
      currentTime: {
        get: currentTime,
        set: (value: number) => {
          position = value
          if (startedAt !== null) startedAt = Date.now()
          a.dispatchEvent(new Event('timeupdate'))
        },
      },
      paused: { get: () => startedAt === null },
    })
    a.play = async () => {
      // 保留慢啟動案例，取樣必須等這段完成。
      await new Promise((resolve) => setTimeout(resolve, 1_800))
      startedAt = Date.now()
      a.dispatchEvent(new Event('play'))
      a.dispatchEvent(new Event('playing'))
    }
    a.pause = () => {
      position = currentTime()
      startedAt = null
      a.dispatchEvent(new Event('pause'))
    }
    setInterval(() => a.dispatchEvent(new Event('timeupdate')), 250)
  })
  const status = panel.getByRole('status').filter({ hasText: /A-B 循環|A 點|循環中|B 點/ })

  // 還沒標記時說明怎麼用；B 點要在 A 點之後
  await expect(status).toContainText('播到想練的段落開頭按「A 點」')
  await expect(panel.getByRole('button', { name: '清除 A-B' })).toBeDisabled()
  await panel.getByRole('button', { name: '標記 B 點' }).click()
  await expect(status).toContainText('先標記 A 點，再標記 B 點')

  // 標記 A（約 2 秒）、B（約 4 秒）
  await seekSlider(panel, 2)
  await panel.getByRole('button', { name: '標記 A 點' }).click()
  await expect(status).toContainText(/^A 點 0:02\.\d/)
  await panel.getByRole('button', { name: '標記 B 點' }).click()
  await expect(status).toContainText('B 點要在 A 點之後')
  await seekSlider(panel, 4)
  await panel.getByRole('button', { name: '標記 B 點' }).click()
  await expect(status).toContainText(/^循環中：A 0:02\.\d → B 0:04\.\d/)
  await expect(panel.getByRole('button', { name: '清除 A-B' })).toBeEnabled()
  // 標記好 B 點就回到 A 點等著播放
  await expect.poll(() => audio.evaluate((a: HTMLAudioElement) => a.currentTime)).toBeLessThan(2.5)

  // 慢啟動完成後才觀察完整循環，測試不依賴音訊硬體或 OS 的實時計時精度。
  await panel.getByRole('button', { name: '播放', exact: true }).click()
  await page.clock.runFor(1_800)
  await expect(audio).toHaveJSProperty('paused', false)
  const sampling = await audio.evaluateHandle((a: HTMLAudioElement) => {
    const samples: number[] = []
    const timer = setInterval(() => samples.push(a.currentTime), 50)
    return { samples, timer }
  })
  await page.clock.runFor(3_000)
  const samples = await sampling.evaluate(({ samples, timer }) => {
    clearInterval(timer)
    return samples
  })
  await sampling.dispose()
  expect(Math.max(...samples)).toBeLessThan(4.5)
  expect(Math.min(...samples)).toBeGreaterThan(1.9)
  expect(samples.some((s, i) => i > 0 && s < samples[i - 1] - 1), '應該至少跳回過 A 點一次').toBe(true)
  await expect(audio).toHaveJSProperty('paused', false)

  // 清除後不再循環：位置可以越過原本的 B 點
  await panel.getByRole('button', { name: '清除 A-B' }).click()
  await expect(status).toContainText('播到想練的段落開頭按「A 點」')
  await expect(panel.getByRole('button', { name: '清除 A-B' })).toBeDisabled()
  await seekSlider(panel, 3)
  await page.clock.runFor(2_000)
  await expect.poll(() => audio.evaluate((a: HTMLAudioElement) => a.currentTime), { timeout: 6_000 }).toBeGreaterThan(4.6)
})

/** 讓音檔的 currentTime 由頁面時鐘推進（不依賴音訊硬體），播放與暫停照常觸發事件。 */
async function fakeMediaClock(page: Page, audio: ReturnType<Page['locator']>, duration?: number) {
  const now = new Date('2026-12-13T00:00:00Z')
  await page.clock.install({ time: now })
  await page.clock.pauseAt(new Date(now.getTime() + 1_000))
  await audio.evaluate((a: HTMLAudioElement, duration) => {
    if (duration !== undefined) {
      Object.defineProperty(a, 'duration', { value: duration })
      a.dispatchEvent(new Event('loadedmetadata'))
    }
    let position = 0
    let startedAt: number | null = null
    const currentTime = () => Math.min(position + (startedAt === null ? 0 : (Date.now() - startedAt) / 1_000), a.duration)
    Object.defineProperties(a, {
      currentTime: {
        get: currentTime,
        set: (value: number) => {
          position = value
          if (startedAt !== null) startedAt = Date.now()
          a.dispatchEvent(new Event('timeupdate'))
        },
      },
      paused: { get: () => startedAt === null },
    })
    a.play = async () => {
      startedAt = Date.now()
      a.dispatchEvent(new Event('play'))
    }
    a.pause = () => {
      position = currentTime()
      startedAt = null
      a.dispatchEvent(new Event('pause'))
    }
    setInterval(() => a.dispatchEvent(new Event('timeupdate')), 250)
  }, duration)
}

/** 明確提供對齊結果，這兩個既有播放測試不再依賴字數估算。 */
async function alignedTrack(page: Page, request: APIRequestContext, id: number, longIntro = false) {
  const level = await (await request.get(`/api/lessons/${id}/levels/3`)).json()
  const count = level.paragraphs.flatMap((p: { sentences: string[] }) => p.sentences).length
  const json = await (await request.get(`/api/lessons/${id}/audio?level=3`)).json()
  for (const track of json.tracks) if (track.kind === 'medium-american') {
    track.timing = longIntro
      ? { sentenceStarts: Array.from({ length: count }, (_, i) => 12 + i * 100 / count), sentenceEnds: Array.from({ length: count }, (_, i) => i === count - 1 ? 120 : 16.25 + i * 100 / count), durationSeconds: 120 }
      : { sentenceStarts: Array.from({ length: count }, (_, i) => (i + 1) * 100 / (count + 1)), sentenceEnds: null, durationSeconds: 100 }
  }
  await page.route(new RegExp(`/api/lessons/${id}/audio(?:\\?level=3)?$`), route => route.fulfill({ json }))
}

test('課文亮句：播放時標出正在播的句子，點句子從那句開始播；開關在同一課內保留', async ({ page, request }) => {
  await signInViaApi(page)
  const lesson = await ensureLesson(request, 'cloudberry-garden')
  await alignedTrack(page, request, lesson.id)
  await serveAudio(page, `**/api/lessons/${lesson.id}/audio/medium-american`, 96)
  const panel = await openListening(page, lesson.id)
  const reading = page.getByRole('tabpanel', { name: '閱讀與聽力' })
  const audio = panel.locator('audio')
  await expect.poll(() => audio.evaluate((a: HTMLAudioElement) => a.duration)).toBeGreaterThan(15)
  const highlight = panel.getByRole('switch', { name: '課文亮句' })
  await expect(highlight).toBeChecked()
  await fakeMediaClock(page, audio)

  // 還沒播放：沒有句子亮起
  const lit = reading.locator('.sentence.is-playing')
  await expect(lit).toHaveCount(0)

  // 點第 4 句（點句子本身、不是單字）：從那句開始播，那句亮起
  const fourth = reading.locator('.sentence').nth(3)
  // 句子是行內元素、可能跨行：直接對它送出點擊（點在句子本身，不是裡面的單字）
  await fourth.dispatchEvent('click')
  await expect(panel.getByRole('button', { name: '暫停' })).toBeVisible()
  await expect(lit).toHaveCount(1)
  await expect(lit).toHaveText(await fourth.innerText())
  const at = await audio.evaluate((a: HTMLAudioElement) => a.currentTime / a.duration)
  expect(at).toBeGreaterThan(0.1)
  expect(at).toBeLessThan(0.6)

  // 播下去會換到後面的句子
  const before = await lit.innerText()
  await page.clock.runFor(8_000)
  await expect(lit).not.toHaveText(before)

  // 關掉課文亮句：不再標示；換分頁、換難度後回來仍是關閉
  await highlight.click()
  await expect(highlight).not.toBeChecked()
  await expect(lit).toHaveCount(0)
  await page.getByRole('tab', { name: '單字', exact: true }).click()
  await page.getByRole('tab', { name: '閱讀與聽力' }).click()
  await expect(page.getByRole('switch', { name: '課文亮句' })).not.toBeChecked()
  await page.getByRole('navigation', { name: '難度' }).getByRole('link', { name: '難度 1' }).click()
  await expect(page.getByRole('switch', { name: '課文亮句' })).toHaveCount(0)


})

test('跟讀模式：每播完一句停下來，留時間跟著唸，再自動接著播', async ({ page, request }) => {
  await signInViaApi(page)
  const lesson = await ensureLesson(request, 'cloudberry-garden')
  await alignedTrack(page, request, lesson.id, true)
  await serveAudio(page, `**/api/lessons/${lesson.id}/audio/medium-american`, 96)
  const panel = await openListening(page, lesson.id)
  const audio = panel.locator('audio')
  await expect.poll(() => audio.evaluate((a: HTMLAudioElement) => a.duration)).toBeGreaterThan(15)
  await fakeMediaClock(page, audio, 120)

  const shadow = panel.getByRole('switch', { name: '跟讀模式' })
  await shadow.click()
  await expect(shadow).toBeChecked()
  const status = panel.getByRole('status').filter({ hasText: /跟著唸|換你唸/ })
  await expect(status).toContainText('每播完一句會停一下')

  // 120 秒音檔：12 秒片頭，第一句 12–16.25 秒；明確句尾早於下一句。
  await panel.getByRole('button', { name: '播放', exact: true }).click()
  await page.clock.runFor(10_000)
  await expect(audio).toHaveJSProperty('paused', false)
  await expect(page.locator('.sentence.is-playing')).toHaveCount(0)
  await page.clock.runFor(6_200)
  await expect(audio).toHaveJSProperty('paused', false)
  await expect(status).toContainText('每播完一句會停一下')
  await page.clock.runFor(100)
  await expect(status).toContainText('換你唸第 1 句，6 秒後接著播')
  await expect(audio).toHaveJSProperty('paused', true)
  await expect(page.locator('.sentence.is-playing')).toHaveText(await page.locator('.sentence').first().innerText())
  const paused = await audio.evaluate((a: HTMLAudioElement) => a.currentTime)
  expect(paused).toBeGreaterThanOrEqual(16.25)
  expect(paused).toBeLessThan(16.30)
  await page.screenshot({ path: test.info().outputPath('shadowing-wait.png'), fullPage: true })

  // 實際等待 4.25 + 1 = 5.25 秒，倒數顯示進位不應延長等待，也不含片頭或句間空白。
  await page.clock.runFor(5_200)
  await expect(audio).toHaveJSProperty('paused', true)
  await page.clock.runFor(80)
  await expect(panel.getByRole('button', { name: '暫停' })).toBeVisible()
  await page.clock.runFor(300)
  expect(await audio.evaluate((a: HTMLAudioElement) => a.currentTime)).toBeGreaterThan(paused)

  // 關掉跟讀：不再停下來
  await shadow.click()
  await expect(status).toHaveCount(0)

  // 在第一句之後的空白重新開啟，不應補停已播完的第一句。
  await shadow.click()
  await page.clock.runFor(80)
  await expect(audio).toHaveJSProperty('paused', false)
  await expect(status).toContainText('每播完一句會停一下')

  // 最後一句剛好在音檔尾端：瀏覽器先發 ended 仍須留下跟讀時間，結束後不自動重播。
  await seekSlider(panel, 119)
  await audio.evaluate((a: HTMLAudioElement) => {
    a.currentTime = a.duration
    a.dispatchEvent(new Event('ended'))
  })
  const count = await page.locator('.sentence').count()
  await expect(status).toContainText(`換你唸第 ${count} 句`)
  await page.clock.runFor(120_000)
  await expect(status).toContainText('每播完一句會停一下')
  await expect(audio).toHaveJSProperty('paused', true)
  await expect(panel.getByRole('button', { name: '重播', exact: true })).toBeVisible()
  // 重播整課後重新計算已播句子，第一句仍須停。
  await panel.getByRole('button', { name: '重播', exact: true }).click()
  await page.clock.runFor(16_300)
  await expect(status).toContainText('換你唸第 1 句')
})

test('逐句重播排除長片頭，播到明確句尾才停止', async ({ page, request }) => {
  await signInViaApi(page)
  const lesson = await ensureLesson(request, 'cloudberry-garden')
  await alignedTrack(page, request, lesson.id, true)
  await serveAudio(page, `**/api/lessons/${lesson.id}/audio/medium-american`, 96)
  const panel = await openListening(page, lesson.id)
  await panel.getByRole('radio', { name: '逐句重播' }).check()
  const audio = panel.locator('audio').nth(1)
  await expect.poll(() => audio.evaluate((a: HTMLAudioElement) => a.readyState)).toBeGreaterThan(0)
  await fakeMediaClock(page, audio, 120)
  await panel.getByRole('button', { name: '播放這一句' }).click()
  expect(await audio.evaluate((a: HTMLAudioElement) => a.currentTime)).toBeCloseTo(12)
  await page.clock.runFor(4_000)
  await expect(audio).toHaveJSProperty('paused', false)
  // 逐句模式由 timeupdate（250 ms）判定，不扣除整段音檔的百分比。
  await page.clock.runFor(250)
  await expect(audio).toHaveJSProperty('paused', true)
  expect(await audio.evaluate((a: HTMLAudioElement) => a.currentTime)).toBeCloseTo(16.25)
})

test('A-B 循環控制能用鍵盤操作', async ({ page, request }) => {
  await signInViaApi(page)
  const lesson = await ensureLesson(request, 'cloudberry-garden')
  await serveAudio(page, `**/api/lessons/${lesson.id}/audio/medium-american`, 96)
  const panel = await openListening(page, lesson.id)
  const audio = panel.locator('audio')
  await expect.poll(() => audio.evaluate((a: HTMLAudioElement) => a.duration)).toBeGreaterThan(15)

  // 尚無時間軸的整課播放不提供課文亮句。
  const subtitle = panel.getByRole('switch', { name: '課文亮句' })
  await expect(subtitle).toHaveCount(0)

  // A-B 循環：播放鈕上 → 快進到 5 秒，Tab 到「標記 A 點」按 Enter；再快進、標記 B 點、清除
  await panel.getByRole('button', { name: '播放', exact: true }).focus()
  await page.keyboard.press('ArrowRight')
  await expect.poll(() => audio.evaluate((a: HTMLAudioElement) => a.currentTime)).toBeGreaterThanOrEqual(5)
  const markA = panel.getByRole('button', { name: '標記 A 點' })
  await markA.focus()
  await page.keyboard.press('Enter')
  await expect(panel.getByText(/^A 點 0:05\./)).toBeVisible()
  await panel.getByRole('button', { name: '播放', exact: true }).focus()
  await page.keyboard.press('ArrowRight')
  await expect.poll(() => audio.evaluate((a: HTMLAudioElement) => a.currentTime)).toBeGreaterThanOrEqual(10)
  const markB = panel.getByRole('button', { name: '標記 B 點' })
  await markB.focus()
  await page.keyboard.press('Space')
  await expect(panel.getByText(/^循環中：A 0:05\.\d → B 0:10\.\d/)).toBeVisible()
  const clear = panel.getByRole('button', { name: '清除 A-B' })
  await clear.focus()
  await page.keyboard.press('Enter')
  await expect(clear).toBeDisabled()


})

for (const width of [390, 1280]) {
  test(`沒有精準時間軸時，播放不亮句、不捲動，點句子不跳播（${width}px）`, async ({ page, request }, testInfo) => {
    await page.setViewportSize({ width, height: 844 })
    await signInViaApi(page, width === 390 ? '範例小樹' : '範例小花')
    const lesson = await ensureLesson(request, 'cloudberry-garden')
    await serveAudio(page, `**/api/lessons/${lesson.id}/audio/medium-american`, 96)
    const panel = await openListening(page, lesson.id)
    const audio = panel.locator('audio')
    await expect.poll(() => audio.evaluate((a: HTMLAudioElement) => a.duration)).toBeGreaterThan(15)
    await fakeMediaClock(page, audio)
    // 沒有時間軸時，不提供任何逐句控制。
    await expect(panel.getByRole('switch', { name: '課文亮句' })).toHaveCount(0)
    await expect(panel.getByRole('switch', { name: '跟讀模式' })).toHaveCount(0)
    await expect(panel.getByRole('radio', { name: '逐句重播' })).toHaveCount(0)
    await expect(page.getByText(/亮起來的是正在播放的句子|點句子可以從那裡開始聽/)).toHaveCount(0)
    await panel.getByRole('button', { name: '播放', exact: true }).click()
    const beforeScroll = await page.evaluate(() => window.scrollY)
    await page.clock.runFor(8_000)
    await expect(panel.getByRole('button', { name: '暫停' })).toBeVisible()
    await expect(page.locator('.sentence.is-playing')).toHaveCount(0)
    expect(await page.evaluate(() => window.scrollY)).toBe(beforeScroll)
    const position = await audio.evaluate((a: HTMLAudioElement) => a.currentTime)
    await page.locator('.sentence').nth(3).dispatchEvent('click')
    expect(await audio.evaluate((a: HTMLAudioElement) => a.currentTime)).toBe(position)
    await seekSlider(panel, 15)
    await page.clock.runFor(5_000)
    await expect(page.locator('.sentence.is-playing')).toHaveCount(0)
    await expect(panel.getByRole('button', { name: '暫停' })).toBeVisible()
    await page.screenshot({ path: testInfo.outputPath(`reading-listening-${width}.png`), fullPage: true })
    await testInfo.attach(`閱讀與聽力 ${width}px`, { path: testInfo.outputPath(`reading-listening-${width}.png`), contentType: 'image/png' })
  })
}
