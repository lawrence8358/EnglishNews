import { mkdir, writeFile } from 'node:fs/promises'
import { fileURLToPath } from 'node:url'
import { crc32, deflateSync, inflateSync } from 'node:zlib'
import { expect, test, type Locator } from '@playwright/test'

// 重壓 PNG 的 IDAT（像素不變），避免新增圖片處理套件或依賴外部工具。
function compressPng(png: Buffer): Buffer {
  const chunks: Buffer[] = []
  const imageData: Buffer[] = []
  for (let offset = 8; offset < png.length;) {
    const length = png.readUInt32BE(offset)
    const chunk = png.subarray(offset, offset + length + 12)
    if (chunk.toString('ascii', 4, 8) === 'IDAT') imageData.push(chunk.subarray(8, -4))
    else chunks.push(chunk)
    offset += length + 12
  }
  const data = deflateSync(inflateSync(Buffer.concat(imageData)), { level: 9 })
  const idat = Buffer.alloc(data.length + 12)
  idat.writeUInt32BE(data.length)
  idat.write('IDAT', 4, 'ascii')
  data.copy(idat, 8)
  idat.writeUInt32BE(crc32(idat.subarray(4, -4)), idat.length - 4)
  chunks.splice(chunks.findIndex(chunk => chunk.toString('ascii', 4, 8) === 'IEND'), 0, idat)
  const compressed = Buffer.concat([png.subarray(0, 8), ...chunks])
  return compressed.length < png.length ? compressed : png
}

// 與一般 E2E 分開，只有明確執行 screenshots 指令才會更新版控內圖片。
// 真正同步 repo 的自製課程，沒有攔截或偽造產品 API。
test('重拍 README 的虛構課程示範', async ({ page }) => {
  test.setTimeout(180_000)
  const output = fileURLToPath(new URL('../../docs/images/', import.meta.url))
  await mkdir(output, { recursive: true })
  const shot = async (name: string, target?: Locator) => {
    await page.evaluate(() => document.fonts.ready)
    await expect(page.getByText(/正在載入|正在整理學習紀錄/)).toHaveCount(0)
    let png: Buffer
    if (target) {
      await page.setViewportSize({ width: 1280, height: 900 })
      await target.evaluate(el => el.scrollIntoView({ block: 'start' }))
      // 課程分頁列會吸附在頂端，預留空間，讓區塊標題與儲存狀態完整入鏡。
      await page.evaluate(() => scrollBy(0, -120))
      const box = (await target.boundingBox())!
      png = await page.screenshot({ animations: 'disabled', clip: { x: box.x, y: Math.max(0, box.y), width: box.width, height: Math.min(box.height, 900 - Math.max(0, box.y)) } })
      await page.setViewportSize({ width: 1280, height: 960 })
    }
    else {
      await page.evaluate(() => scrollTo(0, 0))
      png = await page.screenshot({ animations: 'disabled' })
    }
    await writeFile(`${output}${name}.png`, compressPng(png))
  }
  const mobileShot = async (name: string) => {
    await page.setViewportSize({ width: 390, height: 844 })
    await shot(name)
    await page.setViewportSize({ width: 1280, height: 960 })
  }

  await page.goto('/setup')
  await expect(page.getByRole('heading', { level: 1 })).toBeVisible()
  await shot('setup') // 所有密碼欄留白
  expect((await page.request.post('/api/admin/setup', { data: { username: 'sampleadmin', password: 'sample-admin-password' } })).status()).toBe(201)
  const started = await page.request.post('/api/sync')
  expect(started.status()).toBe(202)
  const { runId } = await started.json()
  await expect.poll(async () => (await (await page.request.get(`/api/sync/runs/${runId}`)).json()).status, { timeout: 60_000 }).toBe('Succeeded')
  const lessons = await (await page.request.get('/api/lessons')).json()
  expect(lessons.map((l: { slug: string }) => l.slug).sort()).toEqual(['clockwork-fox', 'cloudberry-garden'])
  const lesson = lessons.find((l: { slug: string }) => l.slug === 'cloudberry-garden')
  const member = await (await page.request.post('/api/members', { data: { name: '範例小樹', pin: '1234' } })).json()
  expect((await page.request.post('/api/session', { data: { memberId: member.id, pin: '1234' } })).status()).toBe(200)
  await page.request.post('/api/members', { data: { name: '範例小花', pin: '5678' } })
  await page.goto('/members')
  await expect(page.getByRole('button', { name: /範例小花/ })).toBeVisible()
  await shot('members')
  await mobileShot('members-mobile')
  await page.request.delete('/api/admin/session')
  await page.goto('/lessons')
  await expect(page.getByRole('link', { name: lesson.title, exact: true })).toBeVisible()
  await shot('lessons')
  await mobileShot('lessons-mobile')
  await page.goto(`/lessons/${lesson.id}/level-3`)
  // 課程頁改成 4 個分頁（#73）：文法、拼字與聽寫、選詞在「練習」裡用膠囊切換
  const tab = async (name: string) => {
    const practice = ['文法', '拼字與聽寫', '選詞'].includes(name)
    const tabName = practice ? '練習' : name
    await page.getByRole('tab', { name: tabName, exact: true }).click()
    if (practice) await page.getByRole('group', { name: '練習種類', exact: true }).getByRole('button', { name, exact: true }).click()
    await expect(page.getByRole('tabpanel', { name: tabName, exact: true })).toBeVisible()
  }
  await expect(page.locator('.reading .sentence').first()).toBeVisible()
  await expect(page.getByRole('button', { name: '標記 A 點' })).toBeEnabled()
  await shot('reading')
  await page.locator('select[aria-label="外觀"]:visible').selectOption('dark')
  await shot('reading-dark')
  await page.locator('select[aria-label="外觀"]:visible').selectOption('light')
  await mobileShot('reading-mobile')
  await page.setViewportSize({ width: 390, height: 844 })
  await page.getByRole('button', { name: '展開播放器', exact: true }).click()
  await shot('listening-mobile')
  await page.getByRole('button', { name: '收合播放器', exact: true }).click()
  await page.setViewportSize({ width: 1280, height: 960 })
  await page.getByRole('tabpanel', { name: '閱讀與聽力', exact: true }).getByRole('button', { name: 'journal', exact: true }).first().click()
  await expect(page.getByRole('dialog', { name: 'journal' })).toBeVisible()
  await shot('word-lookup')
  await page.getByRole('button', { name: '加入單字卡', exact: true }).click()
  await page.keyboard.press('Escape')
  await expect(page.getByRole('button', { name: '標記 A 點' })).toBeEnabled()
  await shot('listening')
  await page.getByRole('radio', { name: '逐句重播', exact: true }).check()
  await shot('sentence-replay')
  await tab('單字')
  await expect(page.getByRole('list', { name: '本課 14 張單字卡' }).getByRole('listitem')).toHaveCount(14)
  await shot('vocabulary')
  const practice = page.getByRole('region', { name: '單字練習', exact: true })
  await practice.getByRole('button', { name: '對答案', exact: true }).click()
  await expect(practice.getByText(/答對 0/)).toBeVisible()
  await shot('pdf-answers', practice)
  await tab('文法')
  await expect(page.getByRole('button', { name: '對答案', exact: true })).toBeEnabled()
  await page.getByRole('tabpanel', { name: '練習' }).getByRole('textbox').first().fill('called')
  await page.getByRole('button', { name: '對答案', exact: true }).click()
  await expect(page.locator('.verdict').first()).toBeVisible()
  await shot('grammar')
  await mobileShot('grammar-mobile')
  await tab('拼字與聽寫')
  await expect(page.getByRole('button', { name: /^聽音拼字 \d+ 字$/ })).toBeVisible()
  await shot('dictation')
  await page.getByRole('button', { name: /^聽音拼字 \d+ 字$/ }).click()
  await shot('spelling')
  await tab('選詞')
  await shot('word-choice')
  await tab('討論與筆記')
  await page.getByLabel('課程筆記', { exact: true }).fill('範例筆記：明天再複習 journal 和 harvest。')
  await page.locator('.writing details').first().locator('summary').click()
  await page.getByLabel('第 1 題的回答', { exact: true }).fill('I would plant a cloudberry seed.')
  await expect(page.locator('.writing').getByRole('status')).toHaveText(/^已自動儲存/)
  await shot('discussion')
  await shot('notes', page.locator('.writing'))
  await page.goto('/review')
  await expect(page.getByRole('button', { name: /翻面看答案/ })).toBeVisible()
  await shot('mistakes', page.getByRole('region', { name: '錯題本' }))
  await page.getByRole('button', { name: /翻面看答案/ }).click()
  await shot('flashcards', page.locator('.flashcards'))
  await mobileShot('flashcards-mobile')
  await page.goto('/stats')
  await expect(page.getByRole('heading', { level: 1, name: '學習統計' })).toBeVisible()
  await shot('stats')
  await mobileShot('stats-mobile')
  await page.goto('/settings')
  await shot('settings')
  expect((await page.request.post('/api/admin/session', { data: { username: 'sampleadmin', password: 'sample-admin-password' } })).status()).toBe(200)
  await page.goto('/admin/members')
  await expect(page.getByText('範例小花', { exact: true })).toBeVisible()
  await shot('admin-members')
  await page.goto('/admin/sync')
  await expect(page.getByRole('heading', { name: '補抓舊課程', exact: true })).toBeVisible()
  await page.getByLabel('要補抓的月份').fill('2026-11')
  await shot('sync')
  await mobileShot('sync-mobile')
})
