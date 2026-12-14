import { expect, test } from '@playwright/test'
import { ensureLesson, signInViaApi } from './support'

// 課程頁（#6）：站台從假原站（tests/fixtures/source-site 的虛構樣本）同步課程後，從清單進入課程、切換難度、速讀。

test('從清單進入課程、切換難度、啟動與暫停速讀', async ({ page, request }) => {
  await signInViaApi(page)
  const lesson = await ensureLesson(request, 'cloudberry-garden')

  await page.goto('/lessons')
  await page.getByRole('link', { name: /Cloudberry opens a rooftop garden/ }).click()

  // 沒指定難度時進到這一課的預設難度（Easier 課是 Level 3），網址反映課程與難度
  await expect(page).toHaveURL(new RegExp(`/lessons/${lesson.id}/level-3$`))
  await expect(page.getByRole('heading', { level: 1, name: "Cloudberry opens a rooftop garden" })).toBeVisible()
  await expect(page.getByText('Easier', { exact: true })).toBeVisible()
  await expect(page.getByText(/2026 年 12 月 10 日・約 \d+ 字/)).toBeVisible()

  const levels = page.getByRole('navigation', { name: '難度' })
  await expect(levels.getByRole('link')).toHaveText(['0', '1', '2', '3'])
  await expect(levels.getByRole('link', { name: '難度 3' })).toHaveAttribute('aria-current', 'page')
  const reading = page.getByRole('tabpanel', { name: '閱讀與聽力' })
  await expect(reading).toContainText("A rooftop greenhouse has been called Cloudberry")

  // 切換難度：網址與課文跟著換，重新整理後仍是同一個難度
  await levels.getByRole('link', { name: '難度 1' }).click()
  await expect(page).toHaveURL(new RegExp(`/lessons/${lesson.id}/level-1$`))
  await expect(levels.getByRole('link', { name: '難度 1' })).toHaveAttribute('aria-current', 'page')
  await expect(reading).toContainText("Cloudberry floats above the town on a quiet morning.")
  await page.reload()
  await expect(reading).toContainText("Cloudberry floats above the town on a quiet morning.")

  // 速讀：選每分鐘 300 字並開始，句子逐句亮起
  const speed = page.getByRole('complementary', { name: '速讀模式' })
  await speed.getByRole('radio', { name: '300' }).check()
  await speed.getByRole('button', { name: '開始' }).click()
  const current = reading.locator('.sentence.is-current')
  await expect(current).toHaveText("Cloudberry floats above the town on a quiet morning.")
  await expect(speed.getByText(/^第 1 \/ \d+ 句$/)).toBeVisible()
  await expect(current).toHaveText('Mira keeps a garden on its roof.', { timeout: 10_000 })

  // 暫停：停在目前這一句，不再往下
  await speed.getByRole('button', { name: '暫停' }).click()
  await expect(speed.getByText(/^第 2 \/ \d+ 句・已暫停$/)).toBeVisible()
  await page.waitForTimeout(3_000)
  await expect(current).toHaveText('Mira keeps a garden on its roof.')

  // 繼續後往下一句
  await speed.getByRole('button', { name: '繼續' }).click()
  await expect(current).toHaveText('The beetle brings a watering can to every seed box.', { timeout: 10_000 })
})

test('閱讀與聽力分頁的播放器：依難度播放對應音檔、可換語速，速讀面板註明沒有聲音', async ({ page, request }) => {
  await signInViaApi(page)
  const lesson = await ensureLesson(request, 'cloudberry-garden')

  // 預設難度（Level 3）：北美中速，音檔由本站提供；播放器和課文在同一個分頁
  await page.goto(`/lessons/${lesson.id}`)
  const reading = page.getByRole('tabpanel', { name: '閱讀與聽力' })
  await expect(reading).toContainText('A rooftop greenhouse has been called Cloudberry')
  const player = reading.getByRole('region', { name: '聽這一課' })
  const speeds = player.getByRole('group', { name: '語速與口音' }).getByRole('radio')
  await expect(speeds).toHaveCount(6)
  await expect(player.getByRole('radio', { name: '中速（北美）' })).toBeChecked()
  await expect(player.locator('audio')).toHaveAttribute('src', `/api/lessons/${lesson.id}/audio/medium-american`)
  await expect(player).toContainText('難度 3')

  // 換語速：音檔位址跟著換
  await player.getByRole('radio', { name: '快', exact: true }).check()
  await expect(player.locator('audio')).toHaveAttribute('src', `/api/lessons/${lesson.id}/audio/faster`)

  // 切到難度 0：播放器換成這個難度的音檔（5 種語速，沒有北美／英國之分），語速盡量維持
  // 瀏覽器一換音檔就會預先載入，所以先開始等回應再切換難度
  const levelAudio = page.waitForResponse((r) => r.url().includes(`/api/lessons/${lesson.id}/audio/faster?level=0`) && [200, 206].includes(r.status()))
  await page.getByRole('navigation', { name: '難度' }).getByRole('link', { name: '難度 0' }).click()
  await expect(player).toContainText('難度 0')
  await expect(speeds).toHaveCount(5)
  await expect(player.getByRole('radio', { name: '快', exact: true })).toBeChecked()
  await expect(player.locator('audio')).toHaveAttribute('src', `/api/lessons/${lesson.id}/audio/faster?level=0`)
  await levelAudio

  // 速讀模式只有文字：面板上明講，避免以為壞掉
  const speed = reading.getByRole('complementary', { name: '速讀模式' })
  await expect(speed).toContainText('此模式只有文字，沒有聲音。要聽請用播放器。')
})

test('手機：播放器貼在底部、可收合，捲到最後不擋住課文', async ({ page, request }) => {
  await page.setViewportSize({ width: 390, height: 844 })
  await page.emulateMedia({ colorScheme: 'dark' })
  await signInViaApi(page)
  const lesson = await ensureLesson(request, 'cloudberry-garden')
  await page.goto(`/lessons/${lesson.id}`)

  const reading = page.getByRole('tabpanel', { name: '閱讀與聽力' })
  const player = reading.getByRole('region', { name: '聽這一課' })
  await expect(player.getByRole('button', { name: '播放', exact: true })).toBeVisible()
  // 課程頁不顯示四個底部分頁，底部讓給播放器
  await expect(page.getByRole('navigation', { name: '手機分頁' })).toBeHidden()

  // 收合時：播放鍵與 A-B 在，語速與開關收起來；貼在畫面底部
  const speeds = player.getByRole('group', { name: '語速與口音' })
  await expect(speeds).toBeHidden()
  const box = await player.boundingBox()
  expect(box!.y + box!.height).toBeGreaterThan(844 - 60)
  expect(box!.height).toBeLessThan(300)

  // 展開：看得到語速與口音；再收合
  const handle = player.getByRole('button', { name: '展開播放器' })
  await handle.click()
  await expect(speeds).toBeVisible()
  await player.getByRole('button', { name: '收合播放器' }).click()
  await expect(speeds).toBeHidden()

  // 捲到最底：播放器回到課文下方，最後一句完整可見、沒有被蓋住
  await page.evaluate(() => window.scrollTo(0, document.documentElement.scrollHeight))
  const last = reading.locator('.sentence').last()
  const lastBox = await last.boundingBox()
  const playerBox = await player.boundingBox()
  expect(lastBox!.y + lastBox!.height).toBeLessThanOrEqual(playerBox!.y)
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
})

test('Harder 課只有 Level 4–6，網址指定不存在的難度時換成預設難度', async ({ page, request }) => {
  await signInViaApi(page)
  const lesson = await ensureLesson(request, 'clockwork-fox')

  await page.goto(`/lessons/${lesson.id}/level-2`)

  await expect(page).toHaveURL(new RegExp(`/lessons/${lesson.id}/level-6$`))
  await expect(page.getByText('Harder', { exact: true })).toBeVisible()
  await expect(page.getByRole('navigation', { name: '難度' }).getByRole('link')).toHaveText(['4', '5', '6'])
  await page.getByRole('navigation', { name: '難度' }).getByRole('link', { name: '難度 4' }).click()
  await expect(page.getByRole('tabpanel', { name: '閱讀' })).toContainText('A clockwork fox is exploring a tunnel below the bakery.')
})

test('四個分頁：可用方向鍵切換，分頁記在網址；練習用膠囊切換種類', async ({ page, request }) => {
  await signInViaApi(page)
  const lesson = await ensureLesson(request, 'cloudberry-garden')
  await page.goto(`/lessons/${lesson.id}`)

  const tabs = page.getByRole('tablist', { name: '課程內容' })
  await expect(tabs.getByRole('tab')).toHaveText(['閱讀與聽力', '單字', '練習', '討論與筆記'])
  await expect(tabs.getByRole('tab', { name: '閱讀與聽力' })).toHaveAttribute('aria-selected', 'true')

  await tabs.getByRole('tab', { name: '單字' }).press('ArrowRight')
  await tabs.getByRole('tab', { name: '單字' }).press('ArrowRight')
  await expect(tabs.getByRole('tab', { name: '練習' })).toBeFocused()
  await expect(tabs.getByRole('tab', { name: '練習' })).toHaveAttribute('aria-selected', 'true')
  await expect(page).toHaveURL(new RegExp(`/lessons/${lesson.id}/level-3\\?tab=practice$`))

  // 練習：預設文法，膠囊切到選詞，網址跟著換；重新整理後還在選詞
  const kinds = page.getByRole('group', { name: '練習種類', exact: true })
  await expect(kinds.getByRole('button')).toHaveText(['文法', '拼字與聽寫', '選詞', '閱讀練習', '聽力練習'])
  await expect(kinds.getByRole('button', { name: '文法' })).toHaveAttribute('aria-pressed', 'true')
  await kinds.getByRole('button', { name: '選詞' }).click()
  await expect(page).toHaveURL(/\?tab=practice&kind=words$/)
  await page.reload()
  await expect(page.getByRole('tabpanel', { name: '練習' }).getByRole('button', { name: '二選一', exact: true })).toBeVisible()

  // 換難度：仍停在同一個分頁與練習
  await page.getByRole('navigation', { name: '難度' }).getByRole('link', { name: '難度 1' }).click()
  await expect(page).toHaveURL(new RegExp(`/lessons/${lesson.id}/level-1\\?tab=practice&kind=words$`))
  await expect(kinds.getByRole('button', { name: '選詞' })).toHaveAttribute('aria-pressed', 'true')

  // 回到閱讀與聽力：網址不帶分頁參數
  await tabs.getByRole('tab', { name: '閱讀與聽力' }).click()
  await expect(page).toHaveURL(new RegExp(`/lessons/${lesson.id}/level-1$`))
})

test('改版前的分頁網址導到新分頁', async ({ page, request }) => {
  await signInViaApi(page)
  const lesson = await ensureLesson(request, 'cloudberry-garden')

  await page.goto(`/lessons/${lesson.id}/level-3?tab=spelling`)
  await expect(page).toHaveURL(/\?tab=practice&kind=spelling$/)
  await expect(page.getByRole('group', { name: '練習種類', exact: true }).getByRole('button', { name: '拼字與聽寫' })).toHaveAttribute('aria-pressed', 'true')

  await page.goto(`/lessons/${lesson.id}/level-3?tab=listening`)
  await expect(page).toHaveURL(new RegExp(`/lessons/${lesson.id}/level-3$`))
  await expect(page.getByRole('tab', { name: '閱讀與聽力' })).toHaveAttribute('aria-selected', 'true')

  await page.goto(`/lessons/${lesson.id}?tab=grammar`)
  await expect(page).toHaveURL(new RegExp(`/lessons/${lesson.id}/level-3\\?tab=practice$`))
  await expect(page.getByRole('group', { name: '練習種類', exact: true }).getByRole('button', { name: '文法' })).toHaveAttribute('aria-pressed', 'true')

  await page.goto(`/lessons/${lesson.id}/level-3?tab=discussion`)
  await expect(page.getByRole('tab', { name: '討論與筆記' })).toHaveAttribute('aria-selected', 'true')
})

test('解析失敗的課程顯示「內容解析失敗」與原因，而不是空白', async ({ page, request }) => {
  await signInViaApi(page)
  const lesson = await ensureLesson(request, 'cloudberry-garden')
  const reason = '課文解析失敗：Level 1（2612/261210-cloudberry-garden-1.html）找不到課文區塊（article）'
  await page.route(`**/api/lessons/${lesson.id}`, async (route) => {
    const response = await route.fetch()
    await route.fulfill({ response, json: { ...(await response.json()), contentStatus: 'Failed', contentError: reason } })
  })

  await page.goto(`/lessons/${lesson.id}/level-3`)

  const reading = page.getByRole('tabpanel', { name: '閱讀' })
  await expect(reading.getByRole('heading', { name: '內容解析失敗' })).toBeVisible()
  await reading.getByText('失敗原因').click()
  await expect(reading).toContainText(reason)
  await expect(page.getByRole('heading', { level: 1, name: "Cloudberry opens a rooftop garden" })).toBeVisible()
  await expect(page.getByRole('link', { name: '課程清單' }).last()).toBeVisible()
  // 每個難度都讀不到，不顯示難度切換
  await expect(page.getByRole('navigation', { name: '難度' })).toHaveCount(0)
})

test('找不到的課程顯示提示', async ({ page }) => {
  await signInViaApi(page)
  await page.goto('/lessons/999999')
  await expect(page.getByRole('heading', { level: 1, name: '找不到這一課' })).toBeVisible()
})
