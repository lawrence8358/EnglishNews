⚠️ DEGRADED: single-context（派工要求自行完成，不開子代理，設計評析於同一脈絡執行。）

# #71 進站與管理頁設計檢查

## Direction contract

- THESIS：家人用頭像找自己的入口，維護者直接讀懂同步結果。
- OWN-WORLD：沿用 #70 的 token、白卡、鼠尾草綠、桃色與本機水彩插圖。
- STORY：選成員、輸入 PIN、進入；管理員查看同步、重試與設定頻率，既有權限維持。
- FIRST VIEWPORT：進站置中 A02 與三欄成員卡，PIN 卡位於卡片下方；管理頁先顯示數字卡，再顯示立即同步與紀錄表，頻率與補抓各為獨立卡片。
- FORM：seed: none (pinned)，依核可設計稿「大插圖 A02，成員卡片附頭像，PIN 鍵盤放在白卡片裡」。Operate 模式，家庭於白天與夜間使用，淺深色並行。
- FINISH："unreviewed and undocumented is unfinished; this build ends with the finish review, the verdict, DESIGN.md, and every shipping raster carrying its provenance"

Questions skipped: delegated run；範圍、構圖與設計稿已核可。

## 成員頭像契約

既有四種成員回應（建立、清單、登入、目前成員／改名）新增 `avatarIndex: 0 | 1 | 2`；原本欄位、授權、錯誤與請求格式不變。索引依建立順序輪流指派並保存在 Members，既有資料 migration 依 ID 輪流補值，改名或重設 PIN 不改頭像。前端沿用同源 M1–M3 WebP；API 回應省略新欄位的舊 fixture 仍有相容顯示。這是家庭站內加法契約，以既有 .NET API 測試與瀏覽器 E2E 保存可重跑驗證，無須為此建立外部 Postman workspace。

資產來源：沿用 #70 收入的核可設計稿 A02、M1–M3，無新增產圖、外部內容或外連媒體。

## 評析與驗證

檢查範圍：進站、排程同步、成員管理與管理員帳號，1440×900／390×844，淺色與深色。依核可稿檢查初次截圖，再集中修正後重拍；登入失敗、PIN 數字長度、重設、刪除確認、排程空狀態／載入失敗由既有 E2E 驗證。

- F1（P2，資訊階層，已修正）：最初管理頁整頁單欄，頻率與補抓距離紀錄過遠；桌機改成左紀錄、右設定，手機保留順序單欄。
- F2（P2，一致性，已修正）：舊 PIN max-width 讓白卡輸入框偏左；改成卡片寬度、數字置中，鍵盤 48px 觸控目標。
- F3（P2，控制與離開，已修正）：取消 PIN 後焦點原本遺失；現在回到所選成員，驗證中禁止切換成員。
- F4（P2，錯誤復原，已修正）：同步失敗原本藏在展開層；現在失敗列桃色、原因與重試方式直接顯示，以文字與狀態標籤共同表達。

Nielsen（0–4）：狀態可見 4、符合使用者語言 4、控制與離開 4、一致性 4、錯誤預防 4、辨識優於記憶 4、使用效率 4、簡潔 4、錯誤復原 4、說明 4；限本票的入口與管理流程。沒有未解 P0／P1／P2。認知負擔：成員先選一位再輸入 PIN；鍵盤超過四個選項屬標準數字排列，非多項業務決策；管理頻率僅兩種選擇。

角色檢查：手機家人可點頭像並以畫面鍵盤登入；鍵盤使用者仍可直接輸入 PIN、取消回到成員；維護者可辨識同步失敗、修改頻率、重設 PIN 與確認刪除。空成員與錯誤引導延續既有授權流程，訪客不能新增成員。

視覺辨識：沿用共用 BaseCard、StatCard、StatusBadge、PageHeader、AppIcon 與 token；共用元件未修改。A02 原始檔為米白紙底，深色保留原圖並使用既有圓角，未另外改製插圖。所有截圖由暫存 SQLite 與本機樣本原站的真實 API 產生，失敗紀錄由缺少月份索引的補抓實際觸發。

## 結案檢查

- persistence：本報告記錄頁面決策；共用設計依 DESIGN.md，無新增設計系統。
- fidelity：沿用指定 A02 與頭像、白卡 PIN、雙數字卡、桃色失敗列與桌機左右欄。
- ceiling：完成入口與管理頁的指定範圍。
- material_fixes：無。
- keep：登入授權、PIN 遮蔽、管理員確認流程、同源媒體。

disposition: ship（以最後一輪 Full 通過為交付條件）。

## 最終驗證結果

2026-12-14 本機完成兩輪 `pwsh -NoProfile -File ./scripts/ci.ps1 -Job Full`，均為結束碼 0：.NET 386 項、Playwright E2E 84 項全部通過，無失敗或重試；型別檢查、前端建置、migration 與所有 impeccable detect 通過。合併前一輪已先 fetch 並 rebase 最新 origin/main（`d1ca78e`），測試程式碼版本為 `aa8b7b7`，之後僅補本段驗證記錄。

截圖腳本 `npx playwright test --config playwright.screenshots.config.ts entry-admin.spec.ts`：1 項通過，產出 16 張截圖；已確認 1440px／390px 淺深色畫面、PIN 卡與失敗提示，並檢查沒有水平溢出。完整紀錄保存在本機 `TestResults/issue71/full-passed.log`、`rebase-full.log` 與 `final-screenshots.log`。
