// E2E 用的假原站：把 tests/fixtures/source-site（虛構樣本）與 tests/EnglishNews.Api.Tests/Samples/sync-origin
// （手寫的最小補充樣本）當成原站提供，讓同步在 E2E 中不連網，做法與 API 整合測試的 FakeOriginHandler 相同。
// 路徑對應檔案；/breakingnewsenglish 是 RSS（對應 rss/breakingnewsenglish.xml），/2612/261210-xxx.html 是主課程頁。
//
// 環境變數：
//   FAKE_ORIGIN_PORT      監聽的連接埠（預設 5083）
//   FAKE_ORIGIN_DELAY_MS  每個請求的延遲（預設 0），讓「同步中」的畫面來得及被看到
//   FAKE_ORIGIN_FAIL      逗號分隔的路徑，這些路徑回 404（模擬單一課程抓取失敗）
import { createReadStream, existsSync, statSync } from 'node:fs'
import { createServer } from 'node:http'
import { dirname, extname, join, normalize } from 'node:path'
import { fileURLToPath } from 'node:url'

const repo = join(dirname(fileURLToPath(import.meta.url)), '..', '..')
// 虛構樣本優先，找不到再找補充樣本
const roots = [join(repo, 'tests', 'fixtures', 'source-site'), join(repo, 'tests', 'EnglishNews.Api.Tests', 'Samples', 'sync-origin')]
const aliases = { breakingnewsenglish: 'rss/breakingnewsenglish.xml' }
// 樣本沒有原站的 MP3 與圖片：.mp3 請求回應自製的靜音 MP3，.jpg／.png 回應自製的小圖（與 API 整合測試的假原站相同）
const placeholders = { '.mp3': 'audio/silence.mp3', '.jpg': 'images/placeholder.jpg', '.png': 'images/placeholder.jpg' }
const types = { '.html': 'text/html; charset=utf-8', '.mp3': 'audio/mpeg', '.jpg': 'image/jpeg', '.png': 'image/jpeg' }
const port = Number(process.env.FAKE_ORIGIN_PORT ?? 5083)
const delay = Number(process.env.FAKE_ORIGIN_DELAY_MS ?? 0)
const failing = new Set((process.env.FAKE_ORIGIN_FAIL ?? '').split(',').map((p) => p.trim()).filter(Boolean))

createServer((request, response) => {
  const path = decodeURIComponent(new URL(request.url ?? '/', 'http://localhost').pathname).replace(/^\/+/, '')
  setTimeout(() => {
    const find = (relative) => roots
      .map((root) => ({ root, file: normalize(join(root, relative)) }))
      .find((c) => c.file.startsWith(c.root) && existsSync(c.file) && statSync(c.file).isFile())?.file
    const extension = extname(path).toLowerCase()
    const file = find(aliases[path] ?? path) ?? (placeholders[extension] ? find(placeholders[extension]) : undefined)
    if (failing.has(path) || !file) {
      response.writeHead(404, { 'Content-Type': 'text/plain' }).end('not found')
      return
    }
    response.writeHead(200, { 'Content-Type': types[extension] ?? 'application/xml; charset=utf-8' })
    createReadStream(file).pipe(response)
  }, delay)
}).listen(port, '127.0.0.1', () => console.log(`假原站已啟動：http://127.0.0.1:${port}/ （樣本：${roots.join('、')}）`))
