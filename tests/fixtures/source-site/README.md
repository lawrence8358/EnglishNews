# 虛構原站結構樣本

所有課程文字、標題、題目、解釋及答案均為本專案自行撰寫的虛構故事，沒有附原站內容，也沒有下載原站媒體。網址使用原站主機名稱只為驗證解析器的 URL 規則；測試以假的 HTTP handler 或本機假原站提供檔案。

`scripts/generate-fictional-fixtures.py` 是樣本來源，安裝 Python 的 `reportlab` 後可重新產生 HTML、RSS 與 PDF。Cloudberry 是 Easier（Level 0–3），Clockwork Fox 是 Harder（Level 4–6）；補充同步樣本另含八個虛構課程，RSS 保留十課加三則非課程宣傳項目的結構。

HTML 保留 `#primary article`、雙 br 分段、`p.extra` 難度標籤、`p[align=left]`、`.section` 的 Vocabulary 配對表、`.ClozeBody`、`GapSpanN` 與 Unicode 跳脫的 `I[n][1][m][0]`。聽寫使用 `dict-01` 至 `dict-10` 錨點，還原字母使用 `Words[n]` 與 `xxxNewParaxxx`，排序頁使用 `Segments[n]`。這些是仿製的格式契約，不是原站頁面的複本或完整練習程式。

兩份 PDF 均為自行產生的 27 頁文件，第 27 頁包含 ANSWERS／VOCABULARY 配對答案；其他頁為虛構佔位文字。詞義在 HTML 中故意錯列，須經答案表配對。`audio/silence.mp3` 是自行產生的靜音音檔，`images/placeholder.jpg` 是自行產生的純色圖片。假原站將媒體請求映射到這兩個佔位檔，不測試實際語音內容。

靜音檔產生方式：`ffmpeg -f lavfi -i anullsrc=r=22050:cl=mono -t 0.15 -codec:a libmp3lame -b:a 16k -map_metadata -1 -write_xing 0 audio/silence.mp3`。

聽力頁（`-l.html`、`-0l.html`、`-1l.html`、`-2l.html`、`-4l.html`、`-5l.html`）依原站結構仿製：標題、副標題、每個語速一個 `<audio controls>`（含 ogg 備援來源與其他難度連結）。主課程頁（Level 3／6）有 6 個音檔（中速分英國與北美），其他難度只有 5 個、檔名是 `slug-{level}ss`、`-{level}s`、`-{level}`、`-{level}f`、`-{level}ff`。
