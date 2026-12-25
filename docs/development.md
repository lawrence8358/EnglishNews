[回到使用說明](../README.md)

# 開發與部署說明

個人英文新聞複習站：定期抓取 [Breaking News English](https://breakingnewsenglish.com) 課程，去除廣告後整理成可複習的內容（**僅供家庭個人學習使用**：預設在本機／內網提供；若要部署到公開網路，請先讀「[公開部署注意事項](#公開部署注意事項)」——所有課程內容都需要登入）。

- 後端：.NET 10（ASP.NET Core Minimal API、排程元件、EF Core 10 + SQLite）
- 前端：Vue 3 + Vite + TypeScript，風格以 [impeccable](../.claude/skills/impeccable) 固定（見 [`PRODUCT.md`](../PRODUCT.md)）
- 規格與工作項目：[GitHub Issues](https://github.com/your-account/EnglishNews/issues)；畫面雛型：`docs/prototype/index.html`

## 專案結構

```
EnglishNews.slnx
src/
  EnglishNews.Core/     課程領域核心與資料存取（EF Core + SQLite、設定、連原站的 HttpClient）
  EnglishNews.Worker/   排程元件（BackgroundService），由 Web 主機掛入同一個行程
  EnglishNews.Web/      ASP.NET Core 主機：/api 端點 + 前端靜態檔（SPA fallback）
tests/
  EnglishNews.Api.Tests/  API 整合測試（WebApplicationFactory＋暫存 SQLite＋假原站）
web/                    Vue 3 前端與 Playwright E2E
tools/aligner/          家裡電腦執行的逐句時間軸對齊工具（Python；見該資料夾的 README）
docs/                   雛型、架構決策紀錄（docs/adr）
```

## 需求

- 家裡電腦的逐句時間軸對齊工具另有說明：[`tools/aligner/README.md`](../tools/aligner/README.md)（Python，不在網站內執行）。
- [.NET SDK 10](https://dotnet.microsoft.com/download/dotnet/10.0)（`global.json` 指定 10.0.100 以上）
- [Node.js 24](https://nodejs.org/)（含 npm；建置前端與跑 E2E 用）

## 啟動（一個指令）

```bash
dotnet run --project src/EnglishNews.Web
```

這個指令會：

1. 自動安裝前端套件並建置 Vue 前端，輸出到 `src/EnglishNews.Web/wwwroot`（前端沒有變動時會略過）；
2. 啟動 API、前端靜態檔與排程元件（同一個行程）；
3. 啟動時自動建立 SQLite 資料庫並套用 EF Core migration。

打開 <http://localhost:5080>：第一次進站沒有管理員，會先導到 `/setup` 建立管理員；成員（名字＋4 位數 PIN）由管理員在成員選擇頁新增，之後家人進站先選成員、輸入 PIN。「系統狀態」頁（`/status`）會呼叫 `GET /api/health` 並顯示 API、資料庫、排程的狀態。

### 部署形式：同一個站台、同一個行程

- 前端建置產物由 ASP.NET Core 直接從同一個 origin 提供，不需要 CORS。
- 前端路由（例如 `/lessons`）直接開啟或重新整理時，伺服器回傳 `index.html`（SPA fallback）；不存在的 `/api/*` 路徑回 404，不會落入前端頁面。
- **排程（Worker）與 Web 主機跑在同一個行程**，以 hosted service 掛入，對外只有一個站台、一個連接埠。決定理由見 [ADR-0001](adr/0001-worker-與-web-同一行程.md)。

### 設定

設定放在 `src/EnglishNews.Web/appsettings.json` 的 `EnglishNews` 區段，也可以用環境變數覆寫（巢狀以雙底線 `__` 分隔）：

| 設定 | 環境變數 | 預設值 | 說明 |
| --- | --- | --- | --- |
| `EnglishNews:DataRoot` | `EnglishNews__DataRoot` | Windows：`%LOCALAPPDATA%/EnglishNews`；Docker：`/data` | 所有執行期資料的根目錄；留空使用預設值 |
| `EnglishNews:OriginBaseUrl` | `EnglishNews__OriginBaseUrl` | `https://www.breakingnewsenglish.com/` | 原站網址 |
| `EnglishNews:PinThrottle:FreeAttempts` | `EnglishNews__PinThrottle__FreeAttempts` | `3` | 同一位成員連續輸錯幾次以內不延遲 |
| `EnglishNews:PinThrottle:BaseDelay` | `EnglishNews__PinThrottle__BaseDelay` | `00:00:00.5` | 超過後第一次的延遲，之後每次加倍 |
| `EnglishNews:PinThrottle:MaxDelay` | `EnglishNews__PinThrottle__MaxDelay` | `00:00:05` | 延遲上限 |
| `EnglishNews:Sync:RssUrl` | `EnglishNews__Sync__RssUrl` | `https://feeds.feedburner.com/breakingnewsenglish` | 原站 RSS |
| `EnglishNews:Sync:Cron` | `EnglishNews__Sync__Cron` | `0 0 6 * * ?` | 同步排程的預設值（Quartz cron：秒 分 時 日 月 星期），預設每天 06:00。只在資料庫還沒有排程設定時使用；在排程管理頁改過頻率後以資料庫為準 |
| `EnglishNews:Sync:TimeZone` | `EnglishNews__Sync__TimeZone` | （主機本地時區） | 排程時區，例如 `Asia/Taipei` |
| `EnglishNews:Fetch:RequestInterval` | `EnglishNews__Fetch__RequestInterval` | `00:00:02` | 對原站兩次請求之間的最短間隔 |
| `EnglishNews:Fetch:MaxAttempts` | `EnglishNews__Fetch__MaxAttempts` | `3` | 每個網址最多嘗試幾次（只有暫時性錯誤：5xx、408、429、連線失敗、逾時才重試） |
| `EnglishNews:Fetch:RetryBaseDelay` | `EnglishNews__Fetch__RetryBaseDelay` | `00:00:02` | 重試等待時間，之後每次加倍 |
| `EnglishNews:Proxy:KnownProxies` | `EnglishNews__Proxy__KnownProxies__0`、`__1`… | （空） | 信任的反向代理 IP；沒設定任何代理時只信任本機（loopback）。見「公開部署注意事項」 |
| `EnglishNews:Proxy:KnownNetworks` | `EnglishNews__Proxy__KnownNetworks__0`、`__1`… | （空） | 信任的反向代理網段（CIDR，例如 `172.16.0.0/12`） |
| `EnglishNews:Proxy:ForwardLimit` | `EnglishNews__Proxy__ForwardLimit` | `1` | 最多處理幾層代理（`X-Forwarded-For` 從右邊數回來） |
| `EnglishNews:LoginRateLimit:PermitLimit` | `EnglishNews__LoginRateLimit__PermitLimit` | `10` | 登入類端點每個時間窗內，同一個 IP 最多幾次嘗試（不論成功失敗），超過回 `429` |
| `EnglishNews:LoginRateLimit:Window` | `EnglishNews__LoginRateLimit__Window` | `00:01:00` | 登入速率限制的時間窗 |

資料夾不存在時啟動會自動建立，log 會印出實際使用的資料根目錄。建議設定程式碼目錄外的絕對路徑；若設定相對路徑，以應用程式內容根目錄（`src/EnglishNews.Web`）為基準。Docker 以 .NET 官方映像的 `DOTNET_RUNNING_IN_CONTAINER=true` 判斷，預設 `/data`；其他非 Windows 主機使用作業系統的本機應用程式資料夾下的 `EnglishNews`。監聽位址可用 `ASPNETCORE_URLS` 調整（預設 `http://localhost:5080`，見 `Properties/launchSettings.json`）。

## 資料與備份

所有執行期資料集中在資料根目錄，與程式碼、建置產物分開，只要備份這個資料夾：

```text
EnglishNews/               Windows 預設 %LOCALAPPDATA%/EnglishNews；Docker 預設 /data
  database/
    englishnews.db        課程、成員、設定與同步紀錄
    englishnews.db-wal    SQLite 寫入日誌（執行時可能存在）
    englishnews.db-shm    SQLite 共用記憶體檔（執行時可能存在）
  media/                  本機下載的 MP3、圖片與 PDF
    raw/                  原始 HTML，保留原站的相對路徑
  keys/                   登入 cookie 的簽章金鑰
```

- **備份**：先停止站台（Docker 先停止容器），再完整複製資料根目錄到備份位置。不要在站台寫入時單獨複製 `.db`，尚未 checkpoint 的資料可能仍在 WAL，會得到不完整的備份。
- **不停站備份**：資料庫必須使用 SQLite 線上備份（例如 `sqlite3 <資料根目錄>/database/englishnews.db ".backup '<備份位置>/database/englishnews.db'"`；先建立備份資料夾），再複製 `media/` 與 `keys/`。如需資料庫與檔案完全一致的時間點，仍應先停站再備份。
- **還原或搬移**：停止站台，將完整備份還原至空的目標資料夾，確認執行站台的帳號有讀寫權限；設定 `EnglishNews:DataRoot` 或環境變數 `EnglishNews__DataRoot` 為目標絕對路徑，再啟動。Docker 將此資料夾掛載到 `/data`。不要將備份資料庫覆蓋在仍有舊 WAL 的資料夾中。
- **既有資料升級**：舊的 `DatabasePath`／`MediaPath` 不再生效，程式不自動搬移。先停站，把舊 `.db` 與存在的 `-wal`、`-shm` 搬入 `database/`（檔名改為 `englishnews.db` 及其對應後綴），舊媒體資料夾完整搬到 `media/`，舊資料庫同層的 `keys/` 搬到根目錄的 `keys/`，再指定新資料根目錄啟動。搬移前保留原始備份。

`keys/` 必須和資料庫一起備份與還原，否則既有登入會失效，需要重新輸入 PIN。程式碼不在備份範圍內。

## 家庭成員身分

- 每位成員一組 4 位數 PIN；進站先選成員、輸入 PIN。PIN 以 ASP.NET Core Identity 的 `PasswordHasher`（加鹽、PBKDF2）雜湊後儲存，資料庫裡沒有明碼。連續輸錯超過 3 次，每次驗證前會先延遲（逐次加倍、最長 5 秒），不鎖帳號。
- 驗證成功後發 `en_member` cookie（HttpOnly、SameSite=Lax、有效 60 天）記住目前成員。cookie 的簽章金鑰存在資料根目錄的 `keys/`，容器重啟或更新映像後既有的登入不會失效；**備份或搬移資料時要連 `keys/` 一起帶走**，否則大家要重新輸入 PIN。
- 改 PIN 或刪除成員後，其他裝置上的舊登入立即失效。
- API：`GET /api/members`（成員清單，成員選擇畫面用）、`POST/DELETE /api/session`（以 PIN 進入／切換、登出）不需身分；`POST /api/members`（新增成員）要管理員身分（公開部署時不能讓路人自己註冊）；`/api/me` 底下（目前成員、改名、改 PIN、刪除，以及之後所有個人資料）一律要求成員身分，沒有通過 PIN 驗證回 401。排程管理（`/api/sync/*`）與管理員端點（`/api/admin/*`，除了狀態、首次設定、登入）要求管理員身分，見下一節。系統狀態（`/api/health`）不需身分。
- 新的個人資料端點請掛在 `MemberEndpoints.MapMe` 回傳的 `/api/me` 群組上，資料表以 `MemberId` 外鍵（cascade）掛在成員下，可參考 `MemberSetting`。新增任何端點（不只個人資料）都要在 `tests/EnglishNews.Api.Tests/Security/RouteAuthorizationTests.cs` 的白名單補一行，標明需要的身分；沒標授權或沒列入白名單，測試會失敗（見「公開部署注意事項」）。

## 系統管理員

主人用一組管理員帳號密碼，協助家人重設忘記的 PIN、管理同步排程。管理員和家庭成員是兩種分開的身分：不是家庭成員，沒有學習進度，登入後不會變成任何成員（兩種身分各自的 cookie，同一個瀏覽器可以同時有）。

- **首次設定**：系統裡還沒有管理員時，前端任何頁面都先導到 `/setup`，設定管理員帳號（英數字、點、底線、連字號，最多 30 字，不分大小寫）與密碼（至少 8 個字元）。建好後自動以管理員登入，`/setup` 就不能再用（`POST /api/admin/setup` 回 `409`）。資料庫主鍵固定為 1，同時送出兩次也只會建成一個。
- **管理員登入**：成員選擇頁有「管理員登入」入口（`/admin/login`）。密碼以 ASP.NET Core Identity 的 `PasswordHasher`（加鹽、PBKDF2）雜湊儲存。連續輸錯超過 3 次，每次驗證前先延遲（逐次加倍、最長 5 秒，和家人 PIN 同一組 `EnglishNews:PinThrottle` 設定），帳號打錯也算；不鎖帳號。登入 cookie `en_admin`（HttpOnly、SameSite=Lax）滑動 12 小時有效，和成員 cookie 共用同一份簽章金鑰（`keys/`）。
- **成員管理**（`/admin/members`）：看到所有成員，替任何成員設定新的 PIN（成員之後只能用新 PIN 進入，收藏、進度、錯題等學習資料保留；他其他裝置上的舊登入失效），或刪除成員（個人資料一併刪除）。
- **管理員帳號**（`/admin/account`）：修改自己的密碼（要輸入目前的密碼，其他裝置上的管理員登入失效）、登出。
- **管理功能只給管理員**：排程管理頁與 `/api/sync/*`（手動同步、同步紀錄、同步狀態、改頻率）、`/api/admin/*` 的管理端點。沒有任何身分回 `401`；只有家人身分（不是管理員）回 `403`。一般成員在畫面上看不到管理入口，直接開管理頁會被導向管理員登入。側邊欄的「上次同步」也只有管理員看得到。

| 端點 | 說明 |
| --- | --- |
| `GET /api/admin/status` | 不需身分。`setupRequired`（需要首次設定）、`signedIn`、`username` |
| `POST /api/admin/setup` | 不需身分，只有還沒有管理員時可用：`{"username","password"}`，成功 `201` 並自動登入；已經有管理員回 `409` |
| `POST/DELETE /api/admin/session` | 管理員登入（帳密錯誤 `401`）／登出 |
| `POST /api/admin/password` | 管理員：`{"oldPassword","newPassword"}` 改自己的密碼 |
| `GET /api/admin/members` | 管理員：所有成員（id、名稱、建立時間） |
| `POST /api/admin/members/{id}/pin` | 管理員：`{"pin":"1234"}` 重設成員的 PIN |
| `DELETE /api/admin/members/{id}` | 管理員：刪除成員與其個人資料 |

### 忘記管理員密碼

在主機上用指令重設（直接改資料庫，不經過網站，網站開著也可以執行）：

```bash
# 新密碼放在參數；沒帶參數時會提示輸入
dotnet run --project src/EnglishNews.Web -- reset-admin-password "新的密碼"
```

指令會印出管理員帳號（順便解決忘記帳號），並讓其他裝置上的管理員登入失效；密碼規則同首次設定（至少 8 個字元）。還沒有設定過管理員時，指令會提示直接開網站做首次設定。以 Docker 部署後，等價的做法是在容器內執行同一個指令（`dotnet EnglishNews.Web.dll reset-admin-password "新的密碼"`），資料庫與資料夾設定沿用容器的環境變數。

## 同步（RSS → 課程）

排程（Quartz.NET，與站台同一個行程）依同步頻率觸發同步，也可以用 API 立即同步（`/api/sync/*` 只有管理員能呼叫）。頻率存在資料庫，沒有設定過時用 `EnglishNews:Sync:Cron`（預設每天 06:00）：

1. 讀 RSS，略過姊妹站宣傳（連到其他網站的項目）；
2. 資料庫還沒有的課，抓主課程頁並把原始 HTML 存到 `{DataRoot}/media/raw/{原站路徑}`（已保存的頁面不會重抓，可供重新解析）；
3. 依主課程頁連到的難度頁判斷 Easier（`-0/-1/-2`，主課程頁為 Level 3）或 Harder（`-4/-5`，主課程頁為 Level 6），建立課程；
4. 抓各難度課文頁（各 Level 頁與 `-r.html`，同樣保存原始 HTML），解析出各難度的課文段落（見下方「課文解析」）；
5. 下載各難度的聽力音檔與課程圖片到本機（見下方「音檔與圖片」）；排在練習之前，同步中途被中斷（站台重啟）時本文音檔不會被漏掉；
6. 寫同步紀錄：觸發方式、時間、新增課數、每個失敗項目與原因。一課失敗不影響其他課。

課文解析失敗或課文頁抓不到時，課程照樣建立（課程頁顯示「內容解析失敗」），原因寫進同步紀錄；
之後每次同步若 RSS 仍有這一課，會再試一次（已保存的頁面不重抓）。

### 補抓指定月份的舊課程

在排程管理頁（`/admin/sync`）的「補抓舊課程」選年月、按「補抓這個月」，或呼叫 `POST /api/sync/backfill`。補抓沿用同一個同步流程（同一個 `SyncCoordinator` 鎖、節流、重試、解析、下載音檔與圖片），差別只在課程清單的來源：

- 清單來自原站的「封存區間頁」：原站沒有單月列表頁，封存頁是四個月一頁的區間頁 `yyMM-yyMM.html`，區間固定為 11–02、03–06、07–10（例如 2026 年 11 月與 2027 年 1 月都在 `2611-2702.html`，2026 年 8 月在 `2607-2610.html`，2012 年 4 月在 `1203-1206.html`）。系統依目標月份算出所屬區間頁並抓下，解析器只留 href 以目標 `YYMM/` 開頭的課程連結（`YYMM/YYMMDD-slug[-後綴].html`，標題取連結文字），略過各難度頁（`-0`、`-1`、`-2`、`-4`、`-5`）、同一區間頁內其他月份與非課程連結，再照一般同步的 Easier／Harder 規則分級。區間頁每次都重抓，不用本機保存的版本。
- 只新增資料庫還沒有的課程；已經完整下載的課程不會重抓任何頁面。補抓沒有 RSS 的摘要，改用主課程頁的描述。
- 同步紀錄的觸發方式是「補抓」，並記下月份（`targetMonth`，例如 `2026-11`）。補抓與一般同步（排程、立即同步）互斥：任一個在跑時，另一個被拒絕（`409`），不排隊。
- 月份必須是 `yyyy-MM`、不早於 2000 年（原站網址只有兩位數年份）、不晚於本月，否則回 `400` 與說明，不會開始同步。區間頁讀不到時整次補抓失敗，失敗項目是那個頁面網址；頁面讀得到但找不到任何課程連結時紀錄為「部分失敗」。
- 升級會套用 migration `AddBackfillSyncRun`（`SyncRuns` 新增可為空的 `TargetMonth` 欄位）。

### 音檔與圖片

網站任何地方都不外連原站資源：MP3 與課程圖片在同步時下載到 `{DataRoot}/media/`，API 只提供本機檔案，回應裡沒有任何原站網址。

- 每個難度各有一頁聽力頁、各自的音檔（原站的「閱讀」頁本身沒有音檔，播放器的音檔都來自聽力頁）：
  - 主課程頁（Easier 課 Level 3、Harder 課 Level 6）的聽力頁 `-l.html`：5 種語速，其中中速有北美、英國兩種口音，共 6 個 MP3（`slug-ss`＝最慢、`-s`＝慢、`-a`＝中速北美、`slug`＝中速英國、`-f`＝快、`-ff`＝最快）。
  - 其他難度（Easier 課 Level 0–2、Harder 課 Level 4–5）各有 `-0l.html`、`-1l.html`、`-2l.html`、`-4l.html`、`-5l.html`：5 個 MP3，檔名是 `slug-{level}ss`、`-{level}s`、`-{level}`（中速，沒有口音之分）、`-{level}f`、`-{level}ff`。原站沒有那一頁（404）就是沒有那個難度的音檔，不算失敗。
  - 存到 `media/audio/{YYMM}/{原檔名}.mp3`，資料庫（`LessonAudios`）記難度（`Level`）、語速／口音種類與相對路徑。
- 課程圖片取自主課程頁的 og:image，存到 `media/images/{原站路徑}`。
- 已下載的檔案（資料庫有記錄且檔案還在）再次同步不會重抓；一課的音檔或圖片有任何失敗時，成功的檔案保留，失敗原因寫進同步紀錄，下次同步只補抓缺的。課程的 `mediaStatus` 為 `Ready` 之前，每次同步都會再檢查這一課。已經存在的舊課在升級後第一次同步會自動補下載，不必人工重設：migration `LessonAudioLevels` 把既有音檔標成主課程頁的難度、並把媒體狀態改回待下載；另外即使狀態是 `Ready`，只要主課程頁沒有任何音檔記錄、或記錄的檔案不在媒體資料夾（備份還原、手動清掉），同步也會當成缺檔補抓。
- 下載同樣經過節流（每個請求間隔約 2 秒）與重試，所以一課約多 40 個請求（Easier 課：4 個聽力頁、21 個 MP3、1 張圖；Harder 課：3 個聽力頁、16 個 MP3、1 張圖）。
- 聽寫單句音檔與聽音拼字音檔由練習的同步下載（見「練習題與錯題」）。

| 端點 | 說明 |
| --- | --- |
| `GET /api/lessons/{id}/audio?level=n` | 閱讀與聽力分頁用：`status`（`Ready`／`Pending`／`Failed`）、`error`、`level`（這些音檔所屬的難度）、`tracks`（這個難度每個音檔的 `kind`、`speed`、`accent`、`url`、`sizeBytes`，由慢到快；原站沒有那個難度的音檔時為空）、`imageUrl`（沒有圖片為 `null`）。沒給 `level` 是主課程頁（Level 3／6）；難度不屬於這一課回 `400`（`invalid_level`）。主課程頁的音檔網址不帶 `?level`，其他難度的帶 `?level=n` |
| `GET /api/lessons/{id}/audio/{kind}?level=n` | 音檔本身（`audio/mpeg`），支援 Range：回 `Accept-Ranges: bytes`，帶 `Range` 時回 `206` 與 `Content-Range`，範圍不合法回 `416`。`kind` 為 `slowest`、`slower`、`medium-american`、`medium-british`（只有主課程頁有口音之分）、`medium`（其他難度的中速）、`faster`、`fastest`；沒有這種音檔或這一課回 `404` |
| `GET /api/lessons/{id}/image` | 課程圖片；沒有圖片回 `404` |
| `GET /api/lessons/{id}/sentences` | 逐句重播用（#17）：`sentences`（依句序排列，每句 `position`、`text`、`audioUrl`）。句子與音檔就是聽寫的 10 句答案句與單句音檔，只列出「音檔已下載、答案句也解析到」的句子；這一課沒有聽寫或音檔都還沒下載時為空陣列。全家共用的課程內容（需成員或管理員身分，沒登入回 `401`），不含個人資料，不含原站網址；課程不存在回 `404` |

### 課程頁的分頁（#73）

課程頁有 4 個分頁：**閱讀與聽力**（課文＋播放器＋速讀）、**單字**（單字卡＋單字練習）、**練習**（文法、拼字與聽寫、選詞、閱讀練習、聽力練習，用膠囊切換）、**討論與筆記**（重組問句＋筆記與討論回答，自動儲存）。分頁記在網址：`?tab=vocabulary`、`?tab=practice&kind=spelling`（`kind` 為 `grammar`（預設）、`spelling`、`words`、`reading`、`listening`）、`?tab=discussion`；閱讀與聽力是預設，不加參數。改版前的分頁名稱（`?tab=listening`、`grammar`、`spelling`、`words`）開啟時換成新網址。換難度時保留分頁參數；只換查詢參數的換頁不再向伺服器確認身分（`router.ts`）。

「讀到第幾段」（給課程清單的「繼續上次」）用 #72 的 `useReadingProgress`（`web/src/readingProgress.ts`）：捲動、速讀亮句與整課播放換段都會記錄目前段落；段落有 `#paragraph-N` 錨點，從「繼續閱讀」進來會捲到該段，`scroll-margin-top` 避開頂端黏住的分頁。

### 播放器（閱讀與聽力分頁）

播放器在課文右欄（桌機，捲動時固定），手機貼在畫面底部、預設收合（只留播放方式、播放鍵與進度；拉把手展開語速、口音與開關），捲到最後會回到課文下方，不擋住任何字；課程頁在手機上不顯示四個底部分頁。功能：播放／暫停、進度條（可拖曳）與時間、6 個語速／口音選項（最慢、慢、中速北美、中速英國、快、最快，預設北美中速）。**切換語速／口音時，從相同的進度比例接著播放**（各語速長度不同，同一個秒數不是課文的同一處；原本在播放就繼續播放，暫停就維持暫停，還沒播過就從頭），決定理由見 [ADR-0003](adr/0003-切換語速時依進度比例接續播放.md)。鍵盤操作：Tab 走到播放鈕，空白鍵／Enter 播放與暫停，← → 快退、快進 5 秒；進度條用方向鍵微調；語速／口音是單選群組，用方向鍵切換。

#### 逐句重播、A-B 循環、課文亮句、跟讀（#17、#73）

- **播放方式**（單選群組，有聽寫音檔的課才出現）：「整課播放」是上面的播放器；「逐句重播」一次播一句——原站沒有逐句時間軸，所以不切整課音檔，直接播聽寫的 10 段單句音檔（`GET /api/lessons/{id}/sentences`）。逐句模式顯示「第 N / 10 句」與該句文字，有「上一句」「下一句」（直接播放新的那一句）與「重播這一句」；走到頭尾時對應按鈕停用，焦點交給「重播這一句」。
- **A-B 循環**（整課播放）：播到想練的段落開頭按「標記 A 點」，到結尾按「標記 B 點」，進度條上畫出這一段，並從 A 點起重複播放；「清除 A-B」取消。A、B 點由使用者自己標記（原站沒有逐句時間軸），B 點至少要在 A 點之後 0.5 秒。切換語速時 A、B 點依進度比例換算到新音檔。
- **課文亮句**：整課播放時，正在播的句子在課文裡用桃色標出，播放中自動捲到看得到的位置；點課文的句子（不是單字）從那一句開始播。句子位置依字數比例估算（音檔沒有逐句時間軸），見 [ADR-0006](adr/0006-播放中句子依字數比例估算位置.md)。逐句模式則由它控制要不要顯示該句文字。預設開，**狀態在同一課內保留**（切換分頁、難度後仍保持；只記在記憶體，重新整理回到預設）。
- **跟讀模式**（整課播放）：每播完一句停下來，留下約那一句長度再多 1 秒的時間讓人跟著唸，再自動接著播；等待中按播放可直接繼續。
- 鍵盤：全部是原生按鈕、單選群組與 `role="switch"`，Tab 走到後用空白鍵／Enter 操作。
- 決定理由與取捨見 [ADR-0004](adr/0004-逐句重播用聽寫單句音檔_a-b-點由使用者標記.md)。

### 課文解析

- 解析器在 `src/EnglishNews.Core/Parsing/ReadingParser.cs`（AngleSharp）。各 Level 頁的課文在 `#primary article`，段落以 `<br><br>` 分隔；`-r.html`（All 4／3 Graded Readings）每個難度以 `p.extra`「… - Level N」開頭，課文是其後的 `p[align=left]`。
- 各 Level 頁是主要來源；某個 Level 頁抓不到或沒有課文時，改用 `-r.html` 的同一難度。兩處都沒有就整課標成解析失敗（不保留只有部分難度的課文）。
- 只取課文區塊，並先移除區塊內的腳本、廣告、分享按鈕與宣傳文字，輸出純文字段落。句子切分（速讀逐句亮起用）與字數在 `ReadingText.cs`。
- 解析器修正後，管理員可以用 `POST /api/lessons/{id}/reparse` 以保存的原始 HTML 重新解析，不會連原站；原始 HTML 不見的難度會標成解析失敗並寫明原因。

同一時間只會有一個同步；正在同步時再觸發會被拒絕（排程觸發則略過這次）。

| 端點 | 說明 |
| --- | --- |
| `POST /api/sync` | 立即同步。背景執行，回 `202` 與 `runId`；已有同步在跑時回 `409` |
| `POST /api/sync/backfill` | 補抓指定月份的舊課程：`{"month":"2026-11"}`（`yyyy-MM`）。月份格式不對、早於 2000 年或晚於本月回 `400` 與說明；與一般同步互斥，已有同步在跑時回 `409`；否則背景執行，回 `202` 與 `runId` |
| `GET /api/sync/runs?limit=20` | 最近的同步紀錄（新到舊），含失敗項目與原因 |
| `GET /api/sync/runs/{id}` | 單一次同步紀錄 |
| `GET /api/sync/status` | 目前是否在同步（`running`、`runningRunId`）、最近一次完成的同步（`lastRun`）、已下載課程數（`lessonCount`），給側邊欄與排程管理頁用 |
| `GET /api/sync/schedule` | 目前的同步頻率：`kind`（`Daily`／`EveryHours`／`Custom`）、`time`、`everyHours`、`cron`、`timeZone`、下次觸發時間 `nextFireTime` |
| `PUT /api/sync/schedule` | 修改同步頻率：`{"kind":"Daily","time":"06:00"}` 或 `{"kind":"EveryHours","everyHours":6}`（可選 1、2、3、4、6、8、12 小時，從 00:00 起整點對齊）。存進資料庫並讓排程立即改用新頻率，不需重啟；不合法的值回 `400` |
| `GET /api/lessons` | 課程清單（新到舊） |
| `GET /api/lessons/{id}` | 課程頁標頭與難度：`levels`（Easier `[0,1,2,3]`、Harder `[4,5,6]`）、`defaultLevel`、`contentStatus`（`Ready`／`Pending`／`Failed`）、`contentError` |
| `GET /api/lessons/{id}/levels/{level}` | 某個難度的課文：段落、每段的句子、每句標出的本課單字（`marks`，見下方「點單字看意思」）、字數。這一課沒有的難度回 `404`；課文還沒有或解析失敗回 `409`（`code` 為 `content_pending`／`content_failed`） |
| `GET /api/lessons/{id}/levels/{level}/note-sheet` | 這個難度的課文筆記單（PDF 附件），見「[課文筆記單](#課文筆記單)」。錯誤與上一列相同 |
| `POST /api/lessons/{id}/reparse` | 用保存的原始 HTML 重新解析課文（不連原站），回傳更新後的課程；只限管理員 |

前端課程頁的網址是 `/lessons/{id}/level-{n}`；`/lessons/{id}` 會換成該課的預設難度（Level 3 或 6）。

### 課文筆記單

「閱讀與聽力」分頁的難度切換右方有「PDF」按鈕，下載目前難度的課文筆記單（用語見 [`GLOSSARY.md`](../GLOSSARY.md)，決定與取捨見 [ADR-0008](adr/0008-後端產生課文筆記單.md)）。不提供原站的 PDF。

- 端點：`GET /api/lessons/{id}/levels/{level}/note-sheet`，成員或管理員可用。回傳 `application/pdf` 附件，檔名 `{yyyy-MM-dd}-{slug}-level-{難度}.pdf`，`Cache-Control: no-store`。每次即時產生，不存檔，也不記錄學習活動。
- 前端以 fetch 取得 PDF 再存檔（`web/src/noteSheetDownload.ts`），檔名取自 `Content-Disposition`。產生期間按鈕顯示「產生中」且不能重複按，難度以按下當時為準；失敗時在按鈕下方顯示訊息；401 導向成員選擇；換課或離開課程頁就取消。
- 其他分頁只隱藏按鈕並保留它的寬度，難度切換才不會移位。
- 課文與單字標示由 `LessonLevelReader`（`src/EnglishNews.Web/Api/`）讀取，和課文端點共用，所以內容與錯誤代碼一致。
- 排版在 `LessonNoteSheet`（`src/EnglishNews.Core/NoteSheets/`），使用 QuestPDF（Community 授權，限個人使用；改由公司或組織使用要重新確認資格）。
- 版面：A4 直式、黑白與灰階。第一頁頁首是難度、課程日期、字數與「姓名」「日期」手寫欄；每頁頁尾是課名、難度與頁碼。課文 12.5pt、行距 1.75 倍，本課單字加點線底線；課文超過一頁時自然換頁，不縮小字級。
- 手寫筆記區（橫線間距 9mm）接在課文之後：課文結束後該頁還有三分之一頁（99mm）以上就填滿剩餘空間，不足時移到新的一頁並占滿整頁。
- 字型 Noto Sans TC 與 OFL 授權文字隨程式輸出到 `fonts/`，不使用系統字型，容器不必安裝字型。更換字型時要一併更新授權文字與 ADR-0008 的來源表。

### 點單字看意思、加入單字卡

閱讀與聽力分頁中，本課單字表的字在課文裡以綠色點線底線標出（v2 設計稿的樣式）；點一下（或用 Tab 走到單字按 Enter／空白鍵）顯示意思與本課例句，可加入我的單字卡。說明卡插在該單字所在段落的下方（不浮在課文上、不遮住任何文字，寬窄螢幕相同）；Esc、「關閉」或點別處收起（Esc／關閉會把焦點還給被點的單字）；開啟時會暫停速讀。**意思與例句只來自課程自己的單字表，不接外部字典。**

標示由 API 在 `GET /api/lessons/{id}/levels/{level}` 回傳：每個段落多一個 `marks`，`marks[i]` 對應 `sentences[i]`，是 `[{start, end, word}]`（`start` 含、`end` 不含，句子內的字元位置；`word` 是單字表的條目）。課程沒有單字資料時 `marks` 都是空陣列，課文照常顯示。比對規則在 `VocabularyMatcher`（`src/EnglishNews.Core/Parsing/`），刻意簡單、可預期：

- 不分大小寫，只看字母與數字；連字號、撇號、空白都當分隔（`long-term` 與 `long term` 等價，`world's` 的 `s` 單獨一字、不影響 `world`）。
- 片語（`heads of state`）要連續的字都符合；片語與單字重疊時標較長的。每個字各自可有詞形變化（`head of state` 也標到）。
- 單字表常列變化後的形式（`topped`、`ranked`、`opting`），較簡單的難度用原形（`top`、`rank`、`opt`）：單字表的字先還原成可能的原形（去 `-ing`、`-ed`、`-s`／`-es`／`-ies`、`-ied`，處理結尾字母重複與 `-e`），再產生變化形（`-s`／`-es`／`-ies`、`-ed`／`-d`／`-ied`、`-ing`，含結尾字母重複與去 `e`）。例：`topped` 標到 `top`、`topped`、`tops`、`topping`；`economy` 標到 `economies`；`decide` 標到 `decided`、`deciding`。
- 數十組常見不規則動詞整組互通（`go／went／gone／goes／going` 等）。
- 兩個字母以下的字只比對完全相同的字（`a` 不會配到 `as`）；單字表的字要結尾是 `s` 且至少 5 個字母才還原複數（`news` 不會標到 `new`）。
- 不查字典、不做詞性分析，所以同形異義（例如名詞 `list` 與動詞 `list`）一律標示；刻意接受少量多標，也不漏標本課單字。

單字卡依成員保存（`/api/me` 底下，需要成員身分，沒有通過 PIN 驗證回 `401`）：

| 端點 | 說明 |
| --- | --- |
| `POST /api/me/lessons/{id}/flashcards` | 把本課單字表的字加入我的單字卡，body `{"word":"magazine"}`（不分大小寫，前後空白會去掉）。第一次加入回 `201`，已經加過回 `200` 與既有的卡，**重複加入或兩個裝置同時加入都不會產生重複卡片**；不在本課單字表的字回 `400`（`word-not-in-lesson`），不存在的課程回 `404` |
| `GET /api/me/flashcards?lessonId=` | 我的單字卡（新到舊）；`lessonId` 可省略。`no-store` |
| `GET /api/me/flashcards/review` | 今天的單字卡複習：`cards` 只有今天到期的卡（最早到期的在前）、`dueCount`、`totalCount`；沒有到期的卡時 `nextDueAt` 是最近一張卡的下次到期時間（沒有任何單字卡為 `null`）。`no-store` |
| `POST /api/me/flashcards/{id}/review` | 作答，body `{"remembered":true}`，回傳更新後的卡與 `dueToday`（今天還會再出現）。沒指定 `remembered` 回 `400`（`invalid-review`）；不是自己的卡或不存在回 `404` |

卡片內容是加入當下單字表的快照（`word`、`definition`、`example`），之後課程重新解析也不會改變或消失；同一位成員在同一課同一個字只有一張（資料庫唯一索引保證），不同課的同一個字各一張。刪除成員時單字卡一併刪除。

#### 單字卡間隔重複複習（#18）

「錯題與單字卡」頁（`/review`）依我的單字卡複習：只出今天到期的卡，翻面看答案後選「記得／不記得」（鍵盤：空白鍵／Enter 翻面、`1` 不記得、`2` 記得、Enter 下一張），作答後顯示下次複習日。排程是 **SM-2 的簡化版**（只有記得與不記得兩種作答），狀態存在單字卡本身（`DueAt`、`IntervalDays`、`Repetitions`、`EaseFactor`、`Lapses`），演算法在 `src/EnglishNews.Core/Reviewing/FlashcardScheduler.cs`：

| 作答 | 結果 |
| --- | --- |
| 記得 | 連續記得第 1 次隔 1 天、第 2 次隔 3 天，之後「上次間隔 × 難度係數」（四捨五入、至少多 1 天，難度係數起始 2.5 不變）。到期時間是那一天的 00:00 |
| 不記得 | 連續次數與間隔歸零，卡片馬上到期（這一輪會排到最後再出現一次）；難度係數降 0.2（下限 1.3），之後間隔成長變慢 |

新加入的卡馬上到期。「今天」依站台時區的日曆日計算（用 `TZ` 設定，Docker 預設 `Asia/Taipei`），今天到期＝到期時間早於明天 00:00；沒有到期的卡時，頁面顯示下次複習日。每位成員的排程各自保存，互不影響。每次作答也會寫進學習統計（`source=flashcard`，記得算答對一題），與卡片排程在同一次儲存。

### 排程管理頁

網址 `/admin/sync`（側邊欄「排程管理」，只有管理員看得到入口）：同步紀錄（時間、觸發方式排程／手動／補抓、結果、新增課數，失敗項目可展開看原因；補抓的紀錄會寫出月份）、「立即同步」（同步中按鈕顯示執行中，再按會提示已有同步在執行）、「補抓舊課程」（選年月後補抓，見下）、調整同步頻率（每天幾點，或每隔幾小時）。管理員的側邊欄底部顯示上次同步時間與新增課數。設定檔的 cron 若不是這兩種樣式（只可能來自設定檔），頁面顯示為「自訂排程」，在頁面儲存後改用頁面的設定。

### 課程清單與個人紀錄

`/lessons` 提供標題或摘要單字搜尋、全部／Easier／Harder／還沒做完／已收藏篩選，以及成員各自的收藏與進度。清單連到 `/lessons/{id}`（課程內容由 #6 提供）。

個人化清單使用 `GET /api/me/lessons`，收藏與進度端點都位於既有的 `/api/me` 驗證群組。進度依練習完成度計算：可以對答案的練習中，成員至少交過一次作答的比例。完整查詢參數、狀態碼與重跑方式見 [課程清單 API 契約](api-lessons.md)。

### 練習題與錯題（#10）

所有練習共用同一套流程：同步時抓取並保存練習頁的原始 HTML → 解析題目與答案 → API 提供不含答案的題目 → 成員提交作答，由答案批改（`AnswerChecker`）回傳每題對錯與正確答案 → 作答紀錄與錯題依成員保存。目前接上的是動詞時態填空（`-grammar.html`，Hot Potatoes JCloze）：題目在 `.ClozeBody` 的 `GapSpan`，題目說明的字庫依序是每一格要變化的原形動詞，答案在頁內 JS 陣列 `I[n][1][m][0]`（`\uXXXX` 跳脫，可有多個可接受答案），解析器在 `Parsing/HotPotatoesParser.cs`。

文法分頁目前有四種練習（`ExerciseKinds` 登記頁面後綴、對外名稱、解析與比對方式；新題型照這裡加）：

| 練習 | `kind` | 原站頁面 | 題目與作答 | 批改 |
| --- | --- | --- | --- | --- |
| 動詞時態填空 | `verb-tense` | `-grammar.html` | 課文空格打字，提示是原形動詞 | 不分大小寫、空白與彎引號正規化 |
| 冠詞 a / an / the | `articles` | `-articles.html` | 課文空格從下拉選單選（選項取自每格的 `<select>`，題目的 `options`） | 同上 |
| 介系詞 | `prepositions` | `-prepositions.html` | 同冠詞 | 同上 |
| 重組句子 | `jumble` | `-jumble.html` | 每題一串打亂的字詞（`options`，去掉編號；句尾單獨的標點是 `suffix`，固定接在作答後面），前端點字詞依序排成句子、點已排好的字詞撤回；作答是排好的整句，沒排完算沒作答 | 不分大小寫（原站把句首字詞改小寫出題）、標點前的空白忽略 |

冠詞、介系詞頁的字庫只是下拉選項的總表，解析器不當作逐格提示；重組句子的答案是頁內 `I[n][1][0][0]` 的整句。三種新練習也是各自一個練習、各自計入課程進度。升級（migration `AddQuestionSuffix`）後，已整理過練習的既有課程會改回「尚未抓取」，下次同步（排程或「立即同步」）補抓新練習頁，已保存的練習頁不重抓。

- 原站沒有某種練習頁（404）時這一課就沒有那種練習，不算同步失敗；其他抓取或解析錯誤記入同步紀錄，下次同步重試。重新解析（`POST /api/lessons/{id}/reparse`）也會重建練習，題目就地更新，成員的作答與錯題不受影響。
- 動詞時態的比對：不分大小寫、去掉前後空白、連續空白視為一個、彎引號視為直引號；沒作答算錯。
- 解析不到答案時：整個練習都沒有答案就標示「此題沒有答案」（`hasAnswers: false`，不能對答案、不計入進度）；只有部分題目沒有答案時那幾題的 `correct` 為 `null`，不算對也不算錯。
- 答錯的題目自動成為成員的錯題（同一題只有一筆，再錯累加次數）；第 3 期的錯題本與只練錯題會用到它。

| 端點 | 說明 |
| --- | --- |
| `GET /api/lessons/{id}/exercises` | 一課的練習（不含答案）：`status`（`Pending`／`Ready`／`Failed`）、`error`、`exercises`（`id`、`kind`、`hasAnswers`、`wordBank`（配對題是右欄選項）、`questions`（`position`、`prompt`、`hint`、`options`（選詞的候選字、選擇題與是非題的選項）、`after`、`audioUrl`、`suffix`）、`ending`、`audioUrl`、`answerProblem`（對應不到答案的原因）） |
| `GET /api/me/lessons/{id}/exercises` | 目前成員在這一課各練習最近一次的作答與批改結果（離開再回來看得到） |
| `POST /api/me/exercises/{exerciseId}/attempts` | 提交作答 `{"responses":["named", ...]}`（每題一個，沒作答送空字串，每題最多 600 字），回傳 `correctCount`、`questionCount` 與每題 `response`、`correct`、`answers`；題數不符或太長回 `400`，此題沒有答案回 `409`（`code` 為 `no_answers`） |
| `GET /api/me/mistakes` | 目前成員的錯題（最近答錯的在前），含課程、題目、提示、最後的作答、正確答案與答錯次數 |

課程頁的「文法」分頁：課文中的空格直接填，括號裡是要變化的動詞；Enter 跳到下一格。按「對答案」後每格標示對錯，錯的附上正確答案，可以「只改錯的」（答對的保留）或「全部重做」。

### 拼字與聽寫（#13）

課程頁的「拼字與聽寫」分頁有三種練習，沿用上面的練習題主幹（同一套題目 API、批改、作答紀錄與錯題收集）：

| 練習（`kind`） | 原站頁面 | 題目與答案 | 作答與批改 |
| --- | --- | --- | --- |
| 聽寫（`dictation`） | `-dictations.html`（答案句，`Answer to Dictation N` 後的段落）、`-dictation-01..10.html`（單句聽寫頁，取音檔連結） | 10 題，每題一句；題目沒有文字，只有單句音檔 | 整句逐字比對 |
| 聽音拼字（`spelling`） | `-spelling.html`（Hot Potatoes JCloze，一行一題；答案在 `I` 陣列；音檔 `slug-sp.mp3`） | 12 題，每題是一行文字裡的一個空格（`prompt` 是空格前、`after` 是空格後） | 單字，同動詞時態的比對規則 |
| 去掉字母還原（`no-letters`） | `-rb.html`（TexToys Rhubarb，整篇課文在頁內 `Words[n]`） | 每句一題；題目是只剩標點與字數的遮罩（字母換成 `*`），答案是原句；聽本課的聽力音檔（中速北美／英國）作答，沒有另外的音檔 | 整句逐字比對 |

- **整句比對**（`Exercises/SentenceText.cs`）：只比對「字」，標點與大小寫全部忽略，撇號也忽略（`world's` 與 `worlds` 相同），連字號與破折號視為字與字的分隔（`highest-ranked` 與 `highest ranked` 相同），`4,901` 與 `4901` 相同；沒作答算錯。批改結果的每題另有 `marks`：依作答順序的逐字標示 `status`（`correct` 對、`wrong` 拼錯並附 `expected`、`missing` 漏寫、`extra` 多寫），其他題型 `marks` 為 `null`。畫面用它標出錯字位置。
- **音檔**：同步時下載單句聽寫音檔與拼字音檔到媒體資料夾（`audio/2612/…`），已下載的不重抓；音檔下載失敗不影響題目，失敗原因記入同步紀錄（該課練習狀態為 `Failed`），下次同步只補缺的檔案。題目回傳的 `audioUrl`（題目層級）與 `audioUrl`（練習層級）是本站提供的位址，支援 `Range`，沒有或還沒下載時為 `null`。聽寫頁不存在時（404）依原站命名規則（`slug-NN.mp3`）找音檔。
- **提示**：`GET /api/exercises/{exerciseId}/questions/{position}/hint?level=N` 回傳 `level`、`maxLevel`、`text`：第 N 級每個字露出前 N 個字母、其餘以 `_` 表示（標點照原樣），最大級就是完整答案。動詞時態填空沒有提示（`404`），沒有答案的題目回 `409`。
- 同一個作答仍是整個練習一次提交（`POST /api/me/exercises/{exerciseId}/attempts`）：沒填的題算錯並成為錯題。每題作答最多 600 字（整句的最長一句約 300 字）。
- 既有的課程升級後，migration 會把它們的練習狀態改回 `Pending`，下次同步補抓這三種練習（已保存的頁面不重抓）。

### 主課程頁的練習與 PDF 答案（#14）

主課程頁上的練習答案不在頁面上：原站只放在 `slug.pdf` 約第 27 頁的 ANSWERS。同步時下載 PDF 存到 `{MediaPath}/source/`（**只用來解析答案，不提供原站 PDF 的下載入口**；可下載的只有自製的[課文筆記單](#課文筆記單)），由 `Parsing/MainPageExerciseParser.cs` 依固定區塊 id 解析題目，再和答案對應：

| 練習（`kind`） | 主課程頁區塊 | 答案來源 | 分頁 |
| --- | --- | --- | --- |
| 單字配對（`vocabulary-match`） | Vocabulary 表 | PDF「VOCABULARY」 | 單字 |
| 同義字配對（`synonym-match`） | `#before-reading-listening` | PDF「SYNONYM MATCH」 | 單字 |
| 片語配對（`phrase-match`） | `#before-reading-listening` | 課文：左欄接上右欄後出現在課文中（可能不只一個答案） | 單字 |
| 是非題（`true-false`） | `#before-reading-listening` | PDF「TRUE / FALSE」 | 閱讀 |
| 閱讀選擇題（`reading-quiz`） | `#multiple-choice-quiz` | PDF「MULTIPLE CHOICE - QUIZ」 | 閱讀 |
| 聽力選擇題（`listening-choice`） | `#listening-guess-the-answers` | 課文：題幹接上選項後出現在課文中，必須只有一個 | 聽力 |
| 聽力填空（`listening-gap`） | `#listening-fill-gaps` | 課文：以每格前後的字定位，必須唯一對應 | 聽力 |

- PDF 寫「ALL OTHER EXERCISES：自己對照第 2 頁課文」，所以片語配對與兩種聽力題的答案由本課課文（主課程頁的 Level 3／6）推出。PDF 的配對答案是字母，存成右欄的選項文字；作答時送出選中的選項文字，比對不分大小寫。聽力填空另外忽略標點。
- 對應不到答案（PDF 沒有那個區段、題數對不上、課文中找不到或不只一個符合）的題目沒有答案，標示「此題沒有答案」（整個練習都沒有時不能對答案、不計入進度）；原因寫進同步紀錄（「此題沒有答案：…」）與練習的 `answerProblem`。這是原站內容的問題，重試也不會變，所以不算同步失敗、不重試。
- PDF 取不到（例如 HTTP 404 或暫時性錯誤）是同步失敗：PDF 來源的練習先列出題目但沒有答案，下次同步重試。主課程頁沒有任何 PDF 來源的練習時不下載 PDF。
- 主課程頁的理解問答（自由作答）、Words in the right order、段落填字（`#gap-fill`）不在這一票範圍。
- 練習題主幹不變：新的題型只在 `ExerciseKind` 登記、批改規則加在 `AnswerChecker`；題目與答案就地更新，重新解析不影響成員的作答與錯題。
- 課程頁：單字分頁的單字卡下方是「單字練習」（下拉選出右欄選項，右側列出全部選項，已選過的變淡；單字卡背面的釋義要先做完單字配對才顯示，所以兩者放在同一個分頁）；「練習」分頁的「聽力練習」（選擇題與填空）與「閱讀練習」（是非題與選擇題）。對答案、只改錯的、全部重做的操作和文法相同。
- 進度依練習完成度計算，主課程頁的練習也算在內：每一種可以對答案的練習都交過一次作答才是「已完成」。
- 既有的課程升級後，migration 同樣把練習狀態改回 `Pending`，下次同步用已保存的主課程頁補上這些練習（只需要下載 PDF）。
- 提示端點不提供主課程頁的練習（回 `404`）：提示會直接露出選項或答案。

## 公開部署注意事項

站台預設給家人在內網使用。要放到公開網路（例如 VPS 上，前面有 Cloudflare 與反向代理）時，因為原站版權不允許公開轉載，**沒登入就必須看不到任何課程內容**。程式已經做到下面幾點；部署時請照清單確認。決定理由見 [ADR-0005](adr/0005-公開部署的存取控制.md)。

### 1. 所有內容都要登入

- `/api` 底下的端點**預設要求成員或管理員身分**，沒登入回 `401`：課程清單、課程內容、單字、練習題、句子、MP3 與圖片，以及系統狀態頁。
- 只有進站需要的最少端點是匿名的：`GET /api/health`（健康檢查）、`GET /api/members`（成員選擇要列出名字）、`POST/DELETE /api/session`（成員 PIN 登入／登出）、`GET /api/admin/status`、`POST /api/admin/setup`（首次設定）、`POST/DELETE /api/admin/session`（管理員登入／登出），再加 `robots.txt` 與前端頁面本身（只是殼，不含課程內容）。
- **新增成員只有管理員能做**（`POST /api/members`），訪客不能自己註冊——否則註冊後就看得到課程內容。
- 前端未登入時只看得到首次設定、成員選擇與管理員登入頁；直接開課程頁、系統狀態頁的網址會被導到成員選擇頁。
- **路由權限白名單測試**（`RouteAuthorizationTests`）把所有端點逐一列出需要的身分：新增端點若沒有明確標授權（匿名要寫 `AllowAnonymous()`），或沒有列入白名單，測試就失敗；也會逐一以未登入身分呼叫所有要求身分的端點，確認一律 `401`。

### 2. 首次設定要搶在公開之前

第一個打開站台的人可以建立管理員（`/setup`）。**請在站台對外開放（DNS、反向代理）之前**，先在本機或內網完成首次設定，再把站台開放出去。

### 3. 不讓搜尋引擎收錄

每個回應（API、靜態檔、前端頁面）都帶 `X-Robots-Tag: noindex, nofollow`，`/robots.txt` 回 `Disallow: /`，`index.html` 也有 `<meta name="robots">`。

### 4. 反向代理

- 程式啟用 Forwarded Headers：採用代理送來的 `X-Forwarded-For`（用戶端 IP，登入速率限制依它計算）與 `X-Forwarded-Proto`（是不是 https）。
- **只信任設定的代理**。預設只信任本機（loopback）；代理與站台不在同一台機器（例如 Docker 的另一個容器）時，必須設定代理的 IP 或網段，否則 `X-Forwarded-*` 會被忽略（所有人看起來都是代理的 IP、cookie 也不會是 Secure）：

  ```yaml
  # docker-compose（VPS 上自行維護的設定）的 environment 區段
  EnglishNews__Proxy__KnownNetworks__0: "172.16.0.0/12"   # Docker 預設的容器網段；或用 KnownProxies__0 填代理的確切 IP
  ```

- 在 https 下（代理送 `X-Forwarded-Proto: https`），登入 cookie（`en_member`、`en_admin`）一律帶 `Secure`、`HttpOnly`、`SameSite=Lax`；http（內網）時不帶 `Secure`，仍可使用。
- **HTTPS 重新導向與 HSTS 交給代理**，程式內不強制。代理要把用戶端的 IP 與協定轉述給站台，以 nginx 為例（站台前面有 Cloudflare 時，先用 `ngx_http_realip_module` 把 `CF-Connecting-IP` 還原成真正的訪客 IP，再轉述，速率限制才是依訪客而不是 Cloudflare 節點計算）：

  ```nginx
  # 信任 Cloudflare 的位址範圍（https://www.cloudflare.com/ips/ 的清單，需定期更新）
  set_real_ip_from 173.245.48.0/20;   # …其餘範圍照清單補齊
  real_ip_header CF-Connecting-IP;

  server {
      listen 443 ssl;
      server_name english.example.com;
      location / {
          proxy_pass http://127.0.0.1:5080;
          proxy_set_header Host $host;
          proxy_set_header X-Forwarded-For $remote_addr;   # 覆寫，不要沿用用戶端自己帶的
          proxy_set_header X-Forwarded-Proto $scheme;
      }
  }
  ```

- 站台的連接埠不要直接對外開放，只讓代理連得到（否則可繞過代理直接連線）。

### 5. 登入速率限制

成員 PIN 登入、管理員登入與首次設定這三個端點依來源 IP 限速：每個 IP 每分鐘最多 10 次嘗試（不論成功失敗），超過回 `429 Too Many Requests`，帶 `Retry-After` 與 `{"code":"too-many-requests"}`，連正確的密碼也會被擋到時間窗結束。次數與時間窗可用 `EnglishNews:LoginRateLimit` 調整。它是記憶體內的計數（單一實例），重新啟動會歸零。成員 PIN 原有的「連續輸錯逐次延遲」仍然有效（見 [ADR-0002](adr/0002-成員身分以_cookie_與_pin_雜湊實作.md)）。

4 位數 PIN 只有一萬種組合，公開網路上它的防線就是這個速率限制加上延遲；管理員請使用夠長的密碼。

### 6. 上線前檢查清單

- [ ] 先在內網完成首次設定（建立管理員），並建立家人成員。
- [ ] 站台連接埠只讓反向代理連得到；代理有轉述 `X-Forwarded-For`、`X-Forwarded-Proto`，並設定了 `EnglishNews:Proxy`。
- [ ] 以 `curl -i https://你的網域/api/lessons` 確認回 `401`、`curl -i https://你的網域/robots.txt` 回 `Disallow: /`、回應有 `X-Robots-Tag: noindex, nofollow`。
- [ ] 登入後瀏覽器開發者工具確認 `en_member` cookie 有 `Secure`、`HttpOnly`。
- [ ] `data/`（含 `keys/`）有備份。

## Docker 部署

整個系統（Vue 前端、API、排程）打包成單一映像、單一容器、單一連接埠，前端與 API 同一個 origin。資料庫、媒體與登入金鑰放在獨立的資料 volume，更新發布檔不覆蓋資料。

CI 只在 main 測試成功後產生 `englishnews-site` 發布檔，不建 Docker 映像。VPS 上的 Dockerfile、docker-compose 與主機設定由主人在 `~/docker/apps` 維護；CD 只把發布檔複製到設定的目錄，再使用 VPS 既有 compose 重建並啟動容器，不從 repo 複製或覆寫這些設定。Release 使用的路徑必須是展開後的絕對路徑。部署、健康檢查與備份流程見 [VPS 部署說明](../deploy/vps/README.md)。

repo 中的 [Dockerfile](deploy/Dockerfile) 與 [docker-compose.yml](deploy/docker-compose.yml) 已移到 `docs/deploy/`，僅作本機原始碼建置的參考範例；範例值不代表 VPS 正式設定，也不供 CI／CD 使用。需要本機試跑時，先依 [範例說明](deploy/README.md) 更換資料路徑，再從 repo 根目錄執行：

```bash
docker compose -f docs/deploy/docker-compose.yml up -d --build
```

範例只綁定 `127.0.0.1:5080`，以非 root 使用者（UID 1654）執行，健康檢查呼叫 `/api/health`。第一次進站先在 `/setup` 建立管理員，再新增家人成員。Linux 的資料目錄須讓 UID 1654 可寫入；備份前先停容器，完整保留資料目錄的 `database/`、`media/`、`keys/`。

## 開發模式

後端與前端開發伺服器分開跑，前端的 `/api` 會經 Vite proxy 轉發到後端：

```bash
# 終端機 1：API（含排程）
dotnet run --project src/EnglishNews.Web

# 終端機 2：前端開發伺服器 http://localhost:5173（熱更新）
cd web
npm install
npm run dev
```

後端不在預設的 `http://localhost:5080` 時，用環境變數指定：`API_PROXY_TARGET=http://localhost:8080 npm run dev`。

## 測試

```bash
# API 整合測試（暫存 SQLite、假原站，不連網）
dotnet test -p:SkipFrontendBuild=true

# Playwright E2E：打真正的同站台（需先建置前端；第一次要安裝瀏覽器）
cd web
npm run build
npm run e2e:install
npm run e2e
```

- **API 整合測試**用 `WebApplicationFactory` 啟動主機，只設定每個測試各自的暫存 `EnglishNews:DataRoot`，不碰預設資料位置；連原站的 `HttpClient`（`OriginHttpClient.Name`）被換成 `FakeOriginHandler`，依請求路徑讀取 `tests/EnglishNews.Api.Tests/Samples/origin/` 下的樣本檔。要新增樣本，把檔案放進該資料夾（路徑對應原站網址）即可。同步測試先讀 `tests/fixtures/source-site/` 的自製虛構樣本（RSS 與兩課），RSS 中其餘課程的主課程頁讀 `Samples/sync-origin/` 的自製補充樣本，並以 `FakeOriginHandler.FailNext`／`Hold` 模擬原站暫時性失敗與卡住的請求；測試中抓取間隔與重試等待都設為 0。
- **課文解析樣本測試**（`ReadingParserTests`）直接把 `tests/fixtures/source-site/` 的虛構頁面餵給解析器，檢查段落與「不含廣告與宣傳文字」；課程內容的整合測試在 `LessonContentTests`。樣本的產生方式與格式契約見該目錄的 README。
- **E2E** 由 Playwright 自動啟動站台（暫存資料庫）與 Vite 開發伺服器，分別驗證正式的同站台結構與開發 proxy。同步與排程管理的 E2E（`e2e/sync-admin.spec.ts`）用另一個獨立的站台（連接埠 5082、自己的資料庫）與假原站（`e2e/fake-origin.mjs`，連接埠 5083，讀 `tests/fixtures/source-site/` 與 `Samples/sync-origin/` 的樣本檔、每個請求延遲 300 ms、`copper-bells` 固定失敗），不連網，也不會讓其他 E2E 的資料庫出現同步來的課程。系統還沒有管理員時所有頁面都導向首次設定，所以共用站台（5081、5082）在測試開始前由 `e2e/global-setup.ts` 先建好一位 E2E 管理員（`e2e/support.ts` 的 `E2E_ADMIN`，需要管理功能的測試以 `signInAdminViaApi` 登入）；首次設定本身由 `e2e/admin.spec.ts` 在另一個空資料庫的站台（5084）上驗證。 同一台機器同時跑多份 E2E 時，可用下方「本機一鍵執行相同檢查」表格中的環境變數換連接埠。
- 課程清單與課程頁 E2E 另啟動只讀 repo 樣本的本機假原站（`e2e/fixture-origin.mjs`），透過真正的 `POST /api/sync` 匯入兩課（含各難度課文），前端仍呼叫真正 API；不連原站、不直接灌資料庫。課程頁 E2E（`e2e/lesson.spec.ts`）從清單進入課程、切換難度、啟動速讀，文法分頁 E2E（`e2e/grammar.spec.ts`）作答、對答案、看到對錯，重新整理後仍看得到上次結果，並確認清單進度依已作答的練習比例更新；冠詞、介系詞、重組句子的 E2E（`e2e/grammar-kinds.spec.ts`）各完成一次作答與對答案（含重組句子的撤回）。
- **E2E 的同步一律由管理員觸發，並等同步完成**：測試共用同一個站台、平行執行，`ensureLesson`（`e2e/support.ts`）回傳前會等到沒有同步在跑。課程一寫進資料庫就會出現在清單，但這時音檔與練習還在下載；只看「課程在不在清單」會讓另一個測試的同步尚未完成時，聽力分頁落在「音檔還沒有下載」而找不到播放鈕（曾造成聽力鍵盤測試偶爾失敗，需要重試才過）。
- 前端畫面需通過 `.claude/skills/impeccable/scripts/impeccable detect`（本機 `ci.ps1 -Job Full`／`-Job E2E` 會對跑起來的站台執行；pipeline 不跑）。需要成員身分的頁面（課程清單、課程頁）用 `node web/e2e/detect-signed-in.mjs <站台網址> <路徑...>` 以成員進入後掃描。

## 選詞練習

課程頁「選詞」提供二選一與段落選詞填空（一）、（二），分別同步原站 `-word-pairs.html`、`-jc-a.html`、`-jc-b.html`。沿用練習題主幹的批改、作答紀錄、成員錯題與進度。原站未提供某頁時不顯示該題型；沒有標準答案時明確標示「此題沒有答案」。

`GET /api/lessons/{id}/exercises` 新增種類 `word-pairs`、`paragraph-choice-a`、`paragraph-choice-b`，每題新增 `options` 陣列（自由填空為空陣列）。二選一保留原站選項；段落選詞字庫來自原站答案陣列，依字母排序，不提供答案與空格的對應。提交仍使用 `POST /api/me/exercises/{exerciseId}/attempts` 的 `responses` 陣列；只有批改結果回傳 `answers`。

首次更新套用 `WordChoiceOptions` migration，舊題目的選項預設空陣列。已同步的課程要再按「立即同步」，才會補抓新增的練習頁；使用重新解析只會讀已保存在本機的頁面。

## 資料庫 migration

```bash
dotnet tool restore
dotnet ef migrations add <名稱> --project src/EnglishNews.Core --output-dir Data/Migrations
```

啟動時會自動套用尚未執行的 migration。CI 會檢查 model 與 migration 是否一致。

## CI（Azure DevOps）

根目錄的 `azure-pipelines.yml` **只在 main 合併後執行**（`pr: none`，PR 不觸發 Azure）：功能在本機驗證完就直接合併，不等 PR 的 Azure 檢查。**合併前必須在本機跑 `pwsh -NoProfile -File ./scripts/ci.ps1 -Job Full`（含 impeccable detect 與 Playwright E2E）全部通過**，Azure 只是合併後的把關與發布。Azure 只有一個 Microsoft-hosted agent，單一 `ci` job 只配置 agent 一次，避免檢查完成後發布又重新排隊。

main 設定 `trigger.batch: true`：建置期間的新提交會合併成下一次建置，該次包含所有尚未建置的變更；已開始的建置仍會完成。

同一個 job 依序執行：

1. **.NET**：依 `global.json` 安裝 SDK、Release 建置、檢查 migration、跑全部 .NET 測試。
2. **前端**：安裝 Node.js 24、`npm ci`、型別檢查與建置（發布檔需要建好的前端）。**impeccable detect 與 Playwright E2E 不在 pipeline 跑**（太花時間），由開發者在本機以 `-Job Full` 或 `-Job E2E` 執行。
3. **發布步驟**：main 的 IndividualCI／BatchedCI 全部檢查成功後，執行 `ci.ps1 -Job Publish`，以 `dotnet publish --no-build --no-restore` 沿用已完成的 Release 建置與前端，只保留 Linux x64 與 ARM64 的原生程式庫（見 ADR-0008），確認含 `EnglishNews.Web.dll`、`wwwroot/index.html` 與這兩種平台的程式庫，再以既有 `PublishBuildArtifacts@1` 上傳 `englishnews-site`。artifact 名稱、類型與根目錄結構不變，Release 設定不需調整。CI 不建 Docker 映像，CD 只複製發布檔並使用 VPS 上由主人維護的 compose 啟動容器。部署步驟見 [VPS 部署說明](../deploy/vps/README.md)。

本機可在一鍵檢查成功後執行 `pwsh -NoProfile -File ./scripts/ci.ps1 -Job Publish`，驗證部署檔；預設目錄為 `TestResults/site-publish/`，可用 `-PublishDirectory <目錄>` 指定。單獨發布不重新建置，需先完成前述 Release 與前端建置。

全部 .NET 測試保留；NuGet 快取鍵包含 SDK、套件、專案、來源與工具版本，npm 沿用 lockfile 快取，每次仍執行 `npm ci`。pipeline 不安裝 Playwright 瀏覽器，也不跑 detect／E2E。.NET 測試結果發布到該次 pipeline 的 Tests 頁籤（TRX），測試失敗時也會發布。

### 在 Azure DevOps 建立 pipeline

1. 建立可讀取 `<your-account>/EnglishNews` 並回報 PR 狀態的 GitHub service connection：可在 **Project settings → Service connections → New service connection → GitHub → Authorize** 使用 OAuth；若使用 Azure Pipelines GitHub App，先將 App 安裝到此 repo，新增 pipeline 時會自動使用 App 連線。兩種方式與所需權限見 [Microsoft GitHub 連線說明](https://learn.microsoft.com/azure/devops/pipelines/repos/github?view=azure-devops)。
2. 開啟 **Pipelines → New pipeline → GitHub**，選擇上述連線及 `<your-account>/EnglishNews`，再選 **Existing Azure Pipelines YAML file**，分支選 main、路徑選 `/azure-pipelines.yml`，儲存並執行。首次執行若提示授權，允許此 pipeline 使用該連線。
3. 確認組織有 Microsoft-hosted agent 的平行工作額度，再確認 main push 會觸發。PR 不觸發 Azure，所以不要把 Azure Pipelines 的檢查設為 GitHub main 的必要檢查（否則 PR 會一直等不到狀態）；並移除舊 GitHub Actions 的必要檢查。

GitHub Actions 工作流程已移除；Azure DevOps 的連線與 pipeline 需要由 repo 主人在自己的組織建立。

### 本機一鍵執行檢查

先安裝上述 .NET SDK、Node.js 24 與 [PowerShell 7](https://learn.microsoft.com/powershell/scripting/install/installing-powershell)。在 repo 根目錄執行（Windows、Linux、macOS 相同）：

```powershell
pwsh -NoProfile -File ./scripts/ci.ps1
```

不帶參數（`-Job All`）就是 pipeline 跑的檢查：.NET 建置／測試、migration 檢查、`npm ci` 與前端建置。**合併前請跑完整檢查 `-Job Full`**（= `All` ＋ `E2E` ＋ 對齊工具的單元測試，需要 PATH 上有 Python 3.11 以上，只用標準函式庫）；`-Job Aligner` 是可選的對齊工具檢查：單元測試加上會下載並執行語音模型的整合測試，要先用 [`tools/aligner`](../tools/aligner/README.md) 的設定腳本裝好工具的 Python 環境（或以 `ALIGNER_PYTHON` 指定）；`-Job E2E` 只跑 Playwright Chromium 安裝、impeccable detect 與全部 Playwright E2E。任何步驟失敗都回傳非零結束碼。detect 預設只掃桌面寬度（1280），要加掃手機寬度（390）時設 `DETECT_FULL=1`；腳本以 `CI=true` 執行，E2E 不截圖，只在失敗時留 Playwright 的失敗截圖與追蹤。首次跑 E2E 需可下載套件、Chromium 與 impeccable 引擎；Linux 安裝瀏覽器系統相依套件時可能需要 sudo。連接埠 5090（detect）、5081／5082／5083／5084／5098／5174（E2E；5098 也在 detect 時給樣本假原站用）須未被占用，另外 detect 的瀏覽器會用 9300–9799 之間隨機一個 DevTools 連接埠；使用獨立暫存資料庫，不會修改開發資料。

本機結果在 `TestResults/dotnet/`（TRX）、`web/test-results/`（JUnit、失敗截圖與追蹤）及 `web/playwright-report/`（HTML）。需要分開重跑時，可傳入 `-Job Dotnet`、`-Job Frontend`（只有 `npm ci` 與前端建置）或 `-Job E2E`。

平行開發時，可在各自終端機設定以下環境變數後執行相同指令，避免與其他工作目錄共用連接埠；直接跑 Playwright 也讀取相同的 E2E 變數。未設定時仍使用原本預設值，Azure pipeline 不需調整。

| 環境變數 | 預設連接埠 | 用途 |
| --- | --- | --- |
| `E2E_SITE_PORT` | 5081 | 同站台 E2E |
| `E2E_SYNC_SITE_PORT` | 5082 | 同步／排程 E2E |
| `E2E_ADMIN_SITE_PORT` | 5084 | 管理員首次設定 E2E |
| `E2E_FAKE_ORIGIN_PORT` | 5083 | 同步用假原站 |
| `E2E_FIXTURE_ORIGIN_PORT` | 5098 | 課程清單、課程頁與 detect 用的樣本假原站 |
| `E2E_DEV_PORT` | 5174 | Vite proxy E2E |
| `E2E_DETECT_PORT` | 5090 | impeccable detect |

例如在 PowerShell 使用另一組連接埠（Bash 則以 `export 名稱=值` 設定）：

```powershell
$env:E2E_SITE_PORT = '6081'
$env:E2E_SYNC_SITE_PORT = '6082'
$env:E2E_ADMIN_SITE_PORT = '6084'
$env:E2E_FAKE_ORIGIN_PORT = '6083'
$env:E2E_FIXTURE_ORIGIN_PORT = '6098'
$env:E2E_DEV_PORT = '6174'
$env:E2E_DETECT_PORT = '6090'
pwsh -NoProfile -File ./scripts/ci.ps1
```

## 版權與使用範圍

原站禁止轉載與直接連結 MP3。本系統只供家庭個人學習，只在本機／內網使用；MP3 與圖片一律下載存本機，不外連原站資源。

## 免責與版權

本專案不附任何 Breaking News English 原站的課程內容、標題、圖片、PDF 或音檔。測試與雛型使用自行撰寫的虛構內容及自製媒體佔位檔。原站內容的權利屬於原權利人；使用者應自行確認並遵守原站使用條款與適用法令，自行承擔使用方式的責任，僅限個人學習，請勿轉載、散布或公開提供抓取的內容。

## 重拍使用說明截圖

在 `web/` 執行：

```powershell
npm ci
npx playwright install chromium
npm run screenshots
```

需要與開發相同的 .NET SDK 與 Node.js。`npm run screenshots` 會建置前端，以 `playwright.screenshots.config.ts` 啟動獨立的假原站與真正的 ASP.NET Core 站台，透過真實同步、登入與作答流程產生 `docs/images/*.png`。Playwright 會建置後端並在結束時關閉兩個伺服器。每次都建立全新暫存資料庫，不會讀取平常使用的站台或家人的資料；不接受沿用既有伺服器。暫存資料夾位於系統暫存目錄的 `englishnews-readme-*`，不用時可刪除。

預設使用 5081 與 5098；若已占用，可以設定 `E2E_SITE_PORT` 與 `E2E_FIXTURE_ORIGIN_PORT`，例如本次驗證使用 18081 與 18098。其餘一鍵檢查的連接埠設定沿用上表。

截圖規格：1280 × 960 桌面、390 × 844 手機，以淺色為主，閱讀頁另有同畫面的深色對照；局部示範依實際區塊裁切，最高 900 像素。PNG 以 Node.js 內建 zlib 最高壓縮等級重壓 IDAT，保留原始像素，不需安裝圖片工具。避免整頁長截圖讓 README 難讀；手機圖在 README 以 390 像素寬顯示。圖片由 `web/screenshots/readme.spec.ts` 產生，不在一般 E2E 或 CI 中改寫。

僅使用 `tests/fixtures/source-site/` 內的自製虛構課程 Cloudberry 與 Clockwork Fox、自製靜音 MP3 及純色佔位圖片。成員一律為「範例小樹」「範例小花」，密碼欄留白；瀏覽器內容截圖不包含網址列。請勿改成真實原站、私人資料庫或真實成員。更新後先逐張檢查，再提交圖片與腳本；不得發布原站課文、真實課名、私人名稱、PIN、主機位址或網域。
