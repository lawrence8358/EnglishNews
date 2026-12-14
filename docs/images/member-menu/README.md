# 成員下拉選單修正證據

來源：`origin/main` 的 `bce8a4d`；畫面資料使用全新暫存資料庫與虛構成員「範例小樹」，不含家庭成員資料或外站素材。

## 修改前後

| 配色 | 修改前（390 × 844） | 修改後（390 × 844） |
|---|---|---|
| 淺色 | ![修改前手機淺色](before-mobile-light.png) | ![修改後手機淺色](after-mobile-light.png) |
| 深色 | ![修改前手機深色](before-mobile-dark.png) | ![修改後手機深色](after-mobile-dark.png) |

桌機 1440 × 900：同資料夾的 `before-desktop-light.png`、`before-desktop-dark.png`、`after-desktop-light.png`、`after-desktop-dark.png`。

## 重現與驗證

建置前端後執行 `cd web; npx playwright test --config playwright.menu-shots.config.ts`。使用 `MENU_STAGE=before` 可留存修改前畫面；預設輸出 `after`。設定 `MENU_DETECT=1` 會以 Chromium CDP 9483 掃描四種版面。截圖由 Playwright 直接擷取，每次使用全新資料庫。

回歸測試：`cd web; npx playwright test member-menu --project site --workers 1`。原版在第一種版面因 `justify-content` 實際為 `flow-start` 而失敗；修正後四種版面皆通過，驗證置中、同字重、同寬、無框、無底線、圖示、44px 高度、8px 間距、hover／active／focus，以及 Escape 還原焦點、外點關閉、換頭像與切換成員。

2026-12-14 本機 `pwsh -NoProfile -File ./scripts/ci.ps1 -Job Full` 全部通過：.NET 397／397、前端型別檢查與建置、migration 模型一致性、全站 impeccable detect、Playwright 100／100（含本次四個選單回歸案例）。另以獨立截圖設定通過四種版面截圖與 CDP 檢查。使用替代連接埠 5281／5282／5283／5284／5298／5374／5290，`E2E_WORKERS=4`，避免同機工作互占連接埠。

## Impeccable critique

方法：委派工作採單一脈絡審查（依任務要求不啟動子 agent）；模式為 Operate，沿用 #70 與 DESIGN-NOTE，不改網站視覺方向。

- 視覺：已直接檢視手機淺／深色與桌機截圖。兩列改用一致的置中圖示與文字；無外框、保留 8px 間距，以 16px 圓角、白／暖褐色卡片及 `--shadow` 淡陰影融入既有水彩閱讀風格。
- 操作：每項至少 44px，hover 與鍵盤焦點用淺綠底，按下用主按鈕配色；焦點輪廓不靠陰影表達。保留 button 與導航連結的原生語意，使用具名稱的 group，不誤標為需要方向鍵操作的 ARIA menu。
- 認知負擔：僅兩個選項；標籤與原功能一致，無須記憶其他畫面資訊。手機家庭成員可用觸控尺寸操作；鍵盤使用者可依 Tab 順序操作並用 Escape 返回入口。
- 站內檢查：ThemeSelect 與各頁 select 使用原生選項；WordPopover 已有間距且並非混合操作列；AvatarPicker 選項同為 button 且有 grid gap；details 為內容揭露。未發現同樣的連結底線與黏合外框缺陷，沒有擴大修改其他介面。
- 結論：本次選單沒有待修的 P0–P3 問題。來源掃描 `detect --json web/src/App.vue` 為 `[]`；四種實際畫面 CDP detect 都成功退出，選單無發現。深色頁面既有搜尋 placeholder 對比 3.3:1 為 advisory（`#lesson-query`），位於此次選單範圍外，沒有宣稱整頁零提示。
- 執行備註：直接以 Playwright Chromium CDP 掃描，不啟動 overlay 或 live-server；沒有相關背景程序需清除。截圖設定獨立啟動並關閉測試站台。問題少於三項，略過訪談。
