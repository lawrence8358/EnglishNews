// 以成員身分對需要 PIN 進入的頁面跑 impeccable detect（scripts/ci.ps1 與本機都可用）。
// impeccable detect 直接開網址時沒有成員 cookie，只會看到成員選擇畫面；
// 所以這裡用 Playwright 的 Chromium 開一個帶 DevTools 連接埠的瀏覽器，新增成員並進入、開好頁面，
// 再用 `impeccable detect --cdp` 掃描畫面上的頁面。
// 預設只掃桌面寬度（1280）；設 DETECT_FULL=1 才加掃手機寬度（390）。
// 用法：node e2e/detect-signed-in.mjs <站台網址> <頁面路徑...>
//   例：node e2e/detect-signed-in.mjs http://127.0.0.1:5090 /lessons /lessons/1/level-3
// 路徑後面可以加 @分頁名稱，開好頁面後先切到該分頁再掃描，例如 /lessons/1/level-3@聽力。
// 課程頁改成 4 個分頁（#73）後仍沿用舊名稱：聽力＝閱讀與聽力、文法／選詞／拼字與聽寫＝練習分頁的膠囊、討論題＝討論與筆記（見 openLessonTab）。
// 文法分頁另外填一格、按「對答案」後再掃一次，涵蓋對錯標示的畫面；聽力分頁同樣在聽力選擇題對答案後再掃一次。
import { spawnSync } from 'node:child_process'
import { fileURLToPath } from 'node:url'
import { chromium, request } from '@playwright/test'

const [base, ...paths] = process.argv.slice(2)
if (!base || paths.length === 0) {
  console.error('用法：node e2e/detect-signed-in.mjs <站台網址> <頁面路徑...>')
  process.exit(2)
}

const repoRoot = fileURLToPath(new URL('../../', import.meta.url))
// Windows 用 impeccable.cmd（.cmd 需經由 shell 執行），其他平台用 sh 腳本
const detect = (cdpPort) =>
  process.platform === 'win32'
    ? spawnSync(`".claude\\skills\\impeccable\\scripts\\impeccable.cmd" detect --json --cdp ${cdpPort}`, { cwd: repoRoot, stdio: 'inherit', shell: true })
    : spawnSync('sh', ['.claude/skills/impeccable/scripts/impeccable', 'detect', '--json', '--cdp', String(cdpPort)], { cwd: repoRoot, stdio: 'inherit' })
// 一鍵檢查／CI 只掃桌面寬度，省下每個畫面再掃一次手機寬度的時間（約一半）；本機要完整檢查時設 DETECT_FULL=1
const detectWidths = process.env.DETECT_FULL ? [1280, 390] : [1280]
const port = 9300 + Math.floor(Math.random() * 500)
const browser = await chromium.launch({ args: [`--remote-debugging-port=${port}`] })
let failed = false

/** 舊分頁名稱 → 新的 4 個分頁（練習種類用膠囊切換）。 */
async function openLessonTab(page, tab) {
  if (tab === '聽力') await page.getByRole('tab', { name: '閱讀與聽力' }).click()
  else if (tab === '討論題') await page.getByRole('tab', { name: '討論與筆記' }).click()
  else if (['文法', '選詞', '拼字與聽寫'].includes(tab)) {
    await page.getByRole('tab', { name: '練習', exact: true }).click()
    await page.getByRole('group', { name: '練習種類', exact: true }).getByRole('button', { name: tab, exact: true }).click()
  } else await page.getByRole('tab', { name: tab }).click()
}

// 「錯題與單字卡」：先掃沒有單字卡的空狀態，再從課程單字表加兩張卡，掃翻面前、翻面後、作答後與這一輪完成的畫面（寬、窄螢幕各一次）
async function detectReview(page) {
  const scan = async (label) => {
    for (const width of detectWidths) {
      await page.setViewportSize({ width, height: 844 })
      console.log(`impeccable detect 單字卡複習 ${label} ${width}x844`)
      if (detect(port).status !== 0) failed = true
    }
  }
  await page.goto(new URL('/review', base).toString())
  await page.getByRole('heading', { level: 3, name: '還沒有單字卡' }).waitFor()
  await scan('沒有單字卡')

  const lessons = await (await page.request.get(`${base}/api/lessons`)).json()
  const lesson = lessons[0]
  const vocabulary = await (await page.request.get(`${base}/api/lessons/${lesson.id}/vocabulary`)).json()
  for (const entry of vocabulary.entries.slice(0, 2)) {
    const added = await page.request.post(`${base}/api/me/lessons/${lesson.id}/flashcards`, { data: { word: entry.word } })
    if (!added.ok()) throw new Error(`加入單字卡失敗：HTTP ${added.status()}`)
  }
  await page.goto(new URL('/review', base).toString())
  await page.getByRole('button', { name: /翻面看答案/ }).waitFor()
  await scan('翻面前')
  await page.getByRole('button', { name: /翻面看答案/ }).click()
  await scan('翻面後')
  await page.getByRole('button', { name: /^記得/ }).click()
  await page.getByRole('status').filter({ hasText: '下次複習' }).waitFor()
  await scan('作答後')
  await page.getByRole('button', { name: '下一張' }).click()
  await page.getByRole('button', { name: /翻面看答案/ }).click()
  await page.getByRole('button', { name: /^記得/ }).click()
  await page.getByRole('button', { name: '完成這一輪' }).click()
  await page.getByRole('status').filter({ hasText: '今天的單字卡複習完了' }).waitFor()
  await scan('這一輪完成')
  await page.setViewportSize({ width: 1280, height: 800 })
}
try {
  const context = await browser.newContext({ viewport: { width: 1280, height: 800 } })
  const page = await context.newPage()

  const name = `detect${Math.random().toString(36).slice(2, 8)}`
  // 新增成員要管理員身分：用另一個請求環境（自己的 cookie）以管理員新增，被掃描的頁面只帶成員身分。
  // 管理員帳密預設是 scripts/ci.ps1 建立的那一組，可用 DETECT_ADMIN_USER／DETECT_ADMIN_PASSWORD 覆寫。
  const adminApi = await request.newContext({ baseURL: base })
  const adminLogin = await adminApi.post('/api/admin/session', {
    data: { username: process.env.DETECT_ADMIN_USER ?? 'ci-admin', password: process.env.DETECT_ADMIN_PASSWORD ?? 'ci-admin-password' },
  })
  if (!adminLogin.ok()) throw new Error(`管理員登入失敗：HTTP ${adminLogin.status()}`)
  const created = await adminApi.post('/api/members', { data: { name, pin: '1234' } })
  if (!created.ok()) throw new Error(`新增成員失敗：HTTP ${created.status()}`)
  const member = await created.json()
  await adminApi.dispose()
  const session = await page.request.post(`${base}/api/session`, { data: { memberId: member.id, pin: '1234' } })
  if (!session.ok()) throw new Error(`進入失敗：HTTP ${session.status()}`)

  for (const target of paths) {
    const [path, tab] = target.split('@')
    if (path === '/review') {
      await detectReview(page)
      continue
    }
    await page.goto(new URL(path, base).toString())
    if (tab) await openLessonTab(page, tab)
    await page.waitForLoadState('networkidle')
    console.log(`impeccable detect ${page.url()}`)
    // Windows 用 impeccable.cmd（.cmd 需經由 shell 執行），其他平台用 sh 腳本
    const result =
      process.platform === 'win32'
        ? spawnSync(`".claude\\skills\\impeccable\\scripts\\impeccable.cmd" detect --json --cdp ${port}`, { cwd: repoRoot, stdio: 'inherit', shell: true })
        : spawnSync('sh', ['.claude/skills/impeccable/scripts/impeccable', 'detect', '--json', '--cdp', String(port)], { cwd: repoRoot, stdio: 'inherit' })
    if (result.status !== 0) failed = true
    if (path === '/stats') {
      if (detectWidths.includes(390)) {
        await page.setViewportSize({ width: 390, height: 844 })
        console.log('impeccable detect 學習統計 390x844')
        if (detect(port).status !== 0) failed = true
        await page.setViewportSize({ width: 1280, height: 800 })
      }
      continue
    }
    if (path === '/review') {
      // 空狀態、含錯題的列表、作答及結果，均以本站虛構課程檢查。
      // 獨立成員避免種下的作答讓後續文法 detect 看到鎖住的上次結果。
      const reviewMember = await (await page.request.post(`${base}/api/members`, { data: { name: `review${Math.random().toString(36).slice(2, 8)}`, pin: '1234' } })).json()
      await page.request.post(`${base}/api/session`, { data: { memberId: reviewMember.id, pin: '1234' } })
      const lessons = await (await page.request.get(`${base}/api/lessons`)).json()
      const lesson = lessons.find(l => l.slug === 'cloudberry-garden')
      const all = await (await page.request.get(`${base}/api/lessons/${lesson.id}/exercises`)).json()
      const exercise = all.exercises.find(e => e.kind === 'verb-tense')
      await page.request.post(`${base}/api/me/exercises/${exercise.id}/attempts`, { data: { responses: exercise.questions.map(() => '') } })
      await page.reload()
      await page.getByRole('button', { name: '只練錯題', exact: true }).waitFor()
      for (const width of detectWidths) {
        await page.setViewportSize({ width, height: 844 })
        console.log(`impeccable detect 錯題列表 ${width}x844`)
        if (detect(port).status !== 0) failed = true
      }
      await page.getByRole('button', { name: '只練錯題', exact: true }).click()
      await page.getByLabel('你的答案').fill('called')
      for (const width of detectWidths) {
        await page.setViewportSize({ width, height: 844 })
        console.log(`impeccable detect 錯題作答 ${width}x844`)
        if (detect(port).status !== 0) failed = true
      }
      await page.getByRole('button', { name: '對答案', exact: true }).click()
      await page.getByRole('status').filter({ hasText: '連續答對' }).waitFor()
      for (const width of detectWidths) {
        await page.setViewportSize({ width, height: 844 })
        console.log(`impeccable detect 錯題結果 ${width}x844`)
        if (detect(port).status !== 0) failed = true
      }
      await page.setViewportSize({ width: 1280, height: 800 })
      await page.request.post(`${base}/api/session`, { data: { memberId: member.id, pin: '1234' } })
      continue
    }
    if (tab === '討論題') {
      const panel = page.getByRole('tabpanel', { name: '討論與筆記' })
      await panel.getByRole('group', { name: '可選字詞' }).getByRole('button').first().click()
      for (const width of detectWidths) {
        await page.setViewportSize({ width, height: 844 })
        console.log(`impeccable detect 討論題作答中 ${width}x844`)
        if (detect(port).status !== 0) failed = true
      }
      await panel.getByRole('button', { name: '對答案', exact: true }).click()
      await panel.locator('#discussion-score').waitFor()
      for (const width of detectWidths) {
        await page.setViewportSize({ width, height: 844 })
        console.log(`impeccable detect 討論題對答案後 ${width}x844`)
        if (detect(port).status !== 0) failed = true
      }
      await page.setViewportSize({ width: 1280, height: 800 })
      // 自由寫作：展開回答、填入草稿與保存後的狀態，桌面／手機一起檢查。
      await page.getByLabel('課程筆記', { exact: true }).fill('記得複習種子的用法。')
      await page.locator('.writing details summary').first().click()
      await page.getByLabel('第 1 題的回答', { exact: true }).fill('I would plant a cloudberry seed.')
      for (const width of detectWidths) {
        await page.setViewportSize({ width, height: 844 })
        console.log(`impeccable detect 筆記與討論回答編輯中 ${width}x844`)
        if (detect(port).status !== 0) failed = true
      }
      // 自動儲存
      await page.locator('.writing [role="status"]').filter({ hasText: '已自動儲存' }).waitFor()
      for (const width of detectWidths) {
        await page.setViewportSize({ width, height: 844 })
        console.log(`impeccable detect 筆記與討論回答儲存後 ${width}x844`)
        if (detect(port).status !== 0) failed = true
      }
      await page.setViewportSize({ width: 1280, height: 800 })
      continue
    }
    if (tab === '聽力') {
      // 整課播放：標記 A、B 點後的循環區段與狀態文字，寬、窄螢幕各掃一次
      const panel = page.getByRole('tabpanel', { name: '閱讀與聽力' })
      await panel.locator('audio').first().evaluate((a) => { a.currentTime = 0 })
      await panel.getByRole('button', { name: '標記 A 點' }).click()
      await panel.getByRole('button', { name: '播放', exact: true }).click()
      await panel.getByRole('button', { name: '暫停' }).waitFor()
      await panel.getByRole('button', { name: '暫停' }).click()
      await panel.getByRole('button', { name: '標記 B 點' }).click()
      for (const width of [1280, 390]) {
        await page.setViewportSize({ width, height: 844 })
        console.log(`impeccable detect 聽力分頁 A-B 標記後 ${width}x844`)
        if (detect(port).status !== 0) failed = true
      }
      await page.setViewportSize({ width: 1280, height: 800 })
      continue
    }
    if (tab === '選詞') {
      const panel = page.getByRole('tabpanel', { name: '練習' })
      for (const label of ['二選一', '段落選詞填空（一）', '段落選詞填空（二）']) {
        await panel.getByRole('button', { name: label, exact: true }).click()
        await panel.getByRole('combobox').first().selectOption({ index: 1 })
        for (const width of detectWidths) {
          await page.setViewportSize({ width, height: 844 })
          console.log(`impeccable detect ${label} ${width}x844 作答中`)
          if (detect(port).status !== 0) failed = true
        }
        await panel.getByRole('button', { name: '對答案', exact: true }).click()
        await panel.getByRole('status').filter({ hasText: '答對' }).waitFor()
        console.log(`impeccable detect ${label} 批改後`)
        if (detect(port).status !== 0) failed = true
      }
      await page.setViewportSize({ width: 1280, height: 800 })
      continue
    }
    if (tab === '文法') {
      const panel = page.getByRole('tabpanel', { name: '練習' })
      await panel.getByRole('textbox').first().fill('detect')
      await panel.getByRole('button', { name: '對答案' }).click()
      await panel.getByRole('status').filter({ hasText: '答對' }).waitFor()
      console.log(`impeccable detect 文法分頁對答案後 ${page.url()}`)
      if (detect(port).status !== 0) failed = true
      // 冠詞、介系詞（下拉選單）與重組句子（點字詞）各選一個答案、對答案，作答中與對答案後各掃一次
      for (const kind of ['冠詞 a / an / the', '介系詞', '重組句子']) {
        await panel.getByRole('button', { name: kind, exact: true }).click()
        if (kind === '重組句子') {
          await panel.getByRole('group', { name: '第 1 題，可選的字詞' }).getByRole('button').first().click()
        } else {
          await panel.getByRole('combobox').first().selectOption({ index: 1 })
        }
        console.log(`impeccable detect 文法分頁 ${kind} 作答中 ${page.url()}`)
        if (detect(port).status !== 0) failed = true
        await panel.getByRole('button', { name: '對答案' }).click()
        await panel.getByRole('status').filter({ hasText: '答對' }).waitFor()
        console.log(`impeccable detect 文法分頁 ${kind} 對答案後 ${page.url()}`)
        if (detect(port).status !== 0) failed = true
      }
      continue
    }
    if (tab === '拼字與聽寫') {
      // 聽寫：提示與對答案後的逐字標示各掃一次；再切到聽音拼字、去掉字母還原各掃一次
      const panel = page.getByRole('tabpanel', { name: '練習' })
      await panel.getByRole('button', { name: /^提示：第 1 句/ }).click()
      await panel.getByRole('textbox').first().fill('detect sentence')
      await panel.getByRole('button', { name: '對答案' }).click()
      await panel.getByRole('status').filter({ hasText: '答對' }).waitFor()
      console.log(`impeccable detect 聽寫對答案後 ${page.url()}`)
      if (detect(port).status !== 0) failed = true
      for (const kind of ['聽音拼字', '去掉字母還原']) {
        await panel.getByRole('button', { name: new RegExp(`^${kind}`) }).click()
        await panel.getByRole('textbox').first().waitFor()
        await panel.getByRole('textbox').first().fill('detect')
        await panel.getByRole('button', { name: '對答案' }).click()
        await panel.getByRole('status').filter({ hasText: '答對' }).waitFor()
        console.log(`impeccable detect ${kind}對答案後 ${page.url()}`)
        if (detect(port).status !== 0) failed = true
      }
      continue
    }
    if (tab === '聽力') {
      // 聽力練習（聽力選擇題）：選一個答案、按「對答案」後再掃一次，涵蓋對錯標示的畫面
      const practice = page.getByRole('region', { name: '聽力練習' })
      await practice.getByRole('radio').first().check({ force: true })
      await practice.getByRole('button', { name: '對答案' }).click()
      await practice.getByRole('status').filter({ hasText: '答對' }).waitFor()
      console.log(`impeccable detect 聽力練習對答案後 ${page.url()}`)
      if (detect(port).status !== 0) failed = true
      continue
    }
    if (/\/lessons\/\d+/.test(page.url()) && !tab) {
      await page.getByRole('tab', { name: '單字', exact: true }).click()
      await page.getByRole('list', { name: /張單字卡/ }).waitFor()
      // 單字練習（配對題）在單字表下方
      await page.getByRole('region', { name: '單字練習' }).getByRole('combobox').first().waitFor()
      for (const width of detectWidths) {
        await page.setViewportSize({ width, height: 844 })
        console.log(`impeccable detect 單字分頁 ${width}x844`)
        const vocabularyResult = process.platform === 'win32'
          ? spawnSync(`".claude\\skills\\impeccable\\scripts\\impeccable.cmd" detect --json --cdp ${port}`, { cwd: repoRoot, stdio: 'inherit', shell: true })
          : spawnSync('sh', ['.claude/skills/impeccable/scripts/impeccable', 'detect', '--json', '--cdp', String(port)], { cwd: repoRoot, stdio: 'inherit' })
        if (vocabularyResult.status !== 0) failed = true
      }
      await page.setViewportSize({ width: 1280, height: 800 })

      await page.getByRole('region', { name: '單字練習' }).getByRole('button', { name: '對答案', exact: true }).click()
      await page.getByRole('button', { name: '全部翻面', exact: true }).click()
      for (const width of detectWidths) {
        await page.setViewportSize({ width, height: 844 })
        console.log(`impeccable detect 單字釋義展開後 ${width}x844`)
        if (detect(port).status !== 0) failed = true
      }
      await page.setViewportSize({ width: 1280, height: 800 })

      // 閱讀分頁：打開課文裡的單字說明（浮動說明只在開啟時才存在於畫面上），寬、窄螢幕各掃一次
      await page.getByRole('tab', { name: '閱讀與聽力', exact: true }).click()
      await page.locator('button.word').first().click()
      await page.getByRole('dialog').waitFor()
      for (const width of detectWidths) {
        await page.setViewportSize({ width, height: 844 })
        console.log(`impeccable detect 單字說明 ${width}x844`)
        const wordResult = process.platform === 'win32'
          ? spawnSync(`".claude\\skills\\impeccable\\scripts\\impeccable.cmd" detect --json --cdp ${port}`, { cwd: repoRoot, stdio: 'inherit', shell: true })
          : spawnSync('sh', ['.claude/skills/impeccable/scripts/impeccable', 'detect', '--json', '--cdp', String(port)], { cwd: repoRoot, stdio: 'inherit' })
        if (wordResult.status !== 0) failed = true
      }
      await page.setViewportSize({ width: 1280, height: 800 })
    }
  }
} finally {
  await browser.close()
}
process.exit(failed ? 1 : 0)
