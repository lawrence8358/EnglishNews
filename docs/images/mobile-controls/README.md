# 手機按鈕與 PIN 修正對照

使用真正的 ASP.NET Core 站台、全新暫存資料庫與虛構成員「範例小樹」，截圖尺寸為 390 × 844，PIN 卡片另作局部裁切；PIN 一律留白。沒有原站內容或私人資料。

`before/` 由 origin/main `23eaf9c` 的前端建置拍攝，`after/` 由本次修正拍攝。淺／深色皆透過瀏覽器偏好設定切換。

| 畫面 | 修改前（淺／深） | 修改後（淺／深） |
| --- | --- | --- |
| 筆記空狀態 | [淺色](before/notes-light.png)／[深色](before/notes-dark.png) | [淺色](after/notes-light.png)／[深色](after/notes-dark.png) |
| 統計頁底部 | [淺色](before/stats-light.png)／[深色](before/stats-dark.png) | [淺色](after/stats-light.png)／[深色](after/stats-dark.png) |
| 登入 PIN 卡片 | [淺色](before/pin-light.png)／[深色](before/pin-dark.png) | [淺色](after/pin-light.png)／[深色](after/pin-dark.png) |

重拍修改後截圖（先在 repo 根目錄完成前端建置，再於 `web/` 執行）：

```powershell
npx playwright test --config playwright.mobile-controls.config.ts
```

預設寫入 `after/`；要更新基準，應先檢出指定基準並建置，再設定 `CAPTURE_PHASE=before`。連接埠沿用 `E2E_SITE_PORT` 與 `E2E_FIXTURE_ORIGIN_PORT`。

Playwright 驗證 `inputmode`、焦點、實體鍵盤與自製鍵盤登入，不會模擬手機系統鍵盤本身；Android Chrome／iOS Safari 的實際鍵盤遮擋仍須真機確認。

## impeccable critique

方法：單一脈絡的受派審查（本次派工明定不得另開子代理）；先逐張檢視淺深色截圖，再核對偵測器與幾何斷言。模式為 Operate，保留既有米白／深色、鼠尾草綠、水彩插圖及卡片排版。

- 筆記空狀態的主動作不再壓住換行說明，文字與按鈕邊界清楚；統計主動作與一般文字連結的外觀可區分。
- 桌機在選成員後把焦點交給具標籤的 PIN 欄位；觸控或無 hover 裝置改聚焦同文字的卡片標題，避免系統鍵盤遮擋。自製鍵盤與實體鍵盤皆可操作；取消、清除、刪除及錯誤提示維持既有流程。
- 家庭成員可直接從空狀態前往課程清單；手機使用者取得至少 44px 的按鈕高度；鍵盤使用者仍可輸入並按 Enter 登入。自製數字鍵盤的 12 個鍵是熟悉的數字排列，沒有新增選項或記憶負擔。
- 共用樣式保留搜尋列的 grid 覆寫及單字卡空狀態靠左排列；E2E 另檢查 390px／1280px 搜尋按鈕與輸入框相接、複習按鈕填滿內容寬度、頭像選單不超出視窗。
- 觸控焦點補強另以 `hasTouch + isMobile` context 檢查開卡、PIN 不完整及驗證錯誤都聚焦標題；桌機三個時機仍聚焦輸入框。實際 390px 淺深色的觸控／桌機卡片均經目視及 detect 檢查，四次掃描皆無發現，標籤沒有重複、鍵盤排列保持原狀。

範圍內未發現新的阻擋問題；本次不擴充整站設計評分。審查依據為實際截圖、原始碼 detect 與本機 Full 的瀏覽器掃描，未注入額外 overlay，未更動設計設定。真機系統鍵盤與螢幕報讀器的實際輸出尚未驗證。
