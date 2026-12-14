import { createServer } from 'node:http'
import { readFile } from 'node:fs/promises'
import { fileURLToPath } from 'node:url'
import { extname, resolve, sep } from 'node:path'

// 僅供 E2E 的假原站：API 仍走真正的同步、解析與 SQLite，沒有攔截前端 API。
// 樣本沒有原站的 MP3 與圖片：.mp3 請求回應自製的靜音 MP3（audio/silence.mp3），.jpg／.png 回應 images/placeholder.jpg。
const placeholders = { '.mp3': ['audio/silence.mp3', 'audio/mpeg'], '.jpg': ['images/placeholder.jpg', 'image/jpeg'], '.png': ['images/placeholder.jpg', 'image/jpeg'] }
const root = fileURLToPath(new URL('../../tests/fixtures/source-site/', import.meta.url))
const server = createServer(async (req, res) => {
  let path = new URL(req.url, 'http://localhost').pathname
  if (path === '/rss') {
    res.setHeader('Content-Type', 'application/rss+xml')
    const rss = await readFile(resolve(root, 'rss/breakingnewsenglish.xml'), 'utf8')
    res.end(rss.replace(/<item\b[^>]*>[\s\S]*?<\/item>/g, item =>
      /261210-cloudberry-garden\.html|261207-clockwork-fox\.html/.test(item) ? item : ''))
    return
  }
  try {
    const placeholder = placeholders[extname(path).toLowerCase()]
    path = resolve(root, '.' + decodeURIComponent(path))
    if (!path.startsWith(resolve(root) + sep)) throw new Error('路徑不合法')
    let body
    try { body = await readFile(path) } catch (error) {
      if (!placeholder) throw error
      body = await readFile(resolve(root, placeholder[0]))
    }
    if (placeholder) res.setHeader('Content-Type', placeholder[1])
    res.end(body)
  } catch { res.writeHead(404); res.end() }
})
server.listen(Number(process.env.E2E_FIXTURE_ORIGIN_PORT ?? 5098), '127.0.0.1')
