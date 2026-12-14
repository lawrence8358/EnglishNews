# #74 API 與設計驗證

## API 契約

所有個人端點繼承 `/api/me` 成員授權，回應 `Cache-Control: no-store`。資料均限目前成員。

- `GET /api/me/writing`：依儲存時間由新到舊，回傳有內容的課程筆記／討論回答，欄位為 `lessonId`、`lessonTitle`、`questionId`（課程筆記為 null）、`prompt`、`text`、`updatedAt`。編輯沿用既有 GET／PUT `/api/me/lessons/{id}/writing`，先讀同課其他內容再只替換目前條目。
- `POST /api/me/flashcards/{id}/review`：新增 `rating: again | hard | good | easy`；舊 `remembered` 仍可使用，映射為 again／good。非法評分回 400。again 今天再到期、hard 依目前間隔 × 1.2（至少一天）、good 保留既有排程、easy 為 good × 1.5（至少七天）。到期仍以主機時區的日曆日計算。
- `GET /api/me/flashcards/review`：新增 `intervals`，以卡片 ID 與評分為索引，提供伺服器計算的間隔天數，0 表示今天再練。
- `GET /api/me/stats`：保留所有既有欄位，新增 `weeklyActiveMinutes`（週一起有作答／複習紀錄的不同 UTC 分鐘數，並非實際停留時長）、`calendar`（含今天的 84 個日期及次數）、`practices`（這週各題型的作答加權正確率）、`weeklyLessons`（首次完成所有可批改練習的日期在本週的課程）。不重算為最新重做日期。

已使用 api-engineer 的契約與可重跑驗證原則；本機 Postman CLI 在啟動即因缺少 `@postman/dataset-engine-sdk` 失敗，改用既有 .NET API 整合測試與 Playwright 真實 API 作答驗證，未建立外部 workspace。

## Direction contract

- THESIS：複習一次只判斷一張卡，筆記一次只編輯一則；統計直接呈現實際累積。
- OWN-WORLD：沿用 #70 的鼠尾草綠／米白／桃色與完整深色 token、PageHeader、StatCard、BaseCard、SearchBar、FilterPill。
- STORY：翻面後四段評分、錯題重練；看 12 週累積；搜尋自己的筆記並自動儲存。
- FIRST VIEWPORT：桌機複習左卡右錯題、筆記左清單右編輯；390px 複習切換區域，筆記採清單到編輯兩層。
- FORM：seed: none (pinned)，「單字卡大卡片翻面」「12 週日曆熱度」「左邊清單、右邊編輯」。
- FINISH：unreviewed and undocumented is unfinished; this build ends with the finish review, the verdict, DESIGN.md, and every shipping raster carrying its provenance

## 設計檢查方法

⚠️ DEGRADED: single-context (delegated read-only run)。派工明訂不得使用子代理，依 impeccable 的委派降級流程自行評估。設計世界與版面已有核可稿，略過重複訪談與版型選擇。所有插圖重用 #70 既有同源資產，無新增圖像。

原始碼與 16 個實際畫面狀態的 impeccable detect 都為零項問題；完整 CI 結果記於本文結案檢查。

## 目視 critique（首拍後修正）

- F1（P2，辨讀）：統計日曆圖例只有 11.2px，已改用共用 caption token（13px）。
- F2（P2，一致性）：四個評分按鈕被通用 `.actions .btn` 覆蓋成橫排內容，已收斂為四等分網格，各自上下顯示名稱與間隔。
- F3（P2，手機操作）：冗長頁首與重複區塊標題把評分推到首屏下方，已縮短說明、手機減少重複標題與卡片留白，長例句仍允許自然捲動。
- F4（P2，認知負荷）：大量錯題一次展開造成無止境長頁，已先顯示五題，再依需求增加。
- F5（P2，資訊層級）：錯題設定先於主要重練入口，已改放篩選下方並收合，桌機雙欄標題對齊。

階層與辨識：桌機一眼可見單字卡與錯題的不同任務；手機以兩顆選取膠囊分開工作。筆記保留課名、題目、摘要與儲存時間，搜尋跨三種內容；桌機預選首則、手機先呈現清單。

認知負荷：主要評分恰為四個選項；筆記一次只編輯一則；錯題門檻以收合方式呈現。統計明細只讀，提供逐日日期／次數和空狀態，沒有製造虛構的歷史曲線。

Nielsen（0–4）：狀態可見 4、符合使用者語言 4、控制與離開 4、一致性 4、錯誤預防 3、辨識優於記憶 4、使用效率 4、簡潔 4、錯誤復原 4、說明 4。錯誤預防的剩餘限制為既有整課筆記 PUT 在多裝置同時編輯時最後寫入生效；若要達 4，應另設版本衝突保護，不在本票引入破壞性契約。

家庭手機使用者可由複習膠囊切換與返回筆記清單；鍵盤使用者可翻面、評分、搜尋與聚焦日曆格；夜間使用者沿用已核可深色 token。筆記連線失敗保留草稿並提供重試，離開前先儲存，尚在儲存時攔住切換。

Run Notes：目標為 review／stats／notes；未使用 ignore 清單跳過新問題；依委派限制以同一脈絡評估，非獨立子代理。原始碼四個頁面／元件 detect 為空結果；完整 CI 另掃已登入 1280px 的複習狀態；#74 專用截圖掃描涵蓋 1440×900 與 390×844、淺／深色以及手機筆記編輯與錯題清單。畫面以 repo 指定的 Playwright 截圖流程擷取並逐批目視檢查，沒有額外注入 overlay 或啟動 live-server；截圖只使用暫存資料庫與本機假原站樣本，沒有實際成員資料。產品插圖無新增，重用原有插圖；所有新截圖的來源為 `web/screenshots/issue74.spec.ts`。

Questions skipped: delegated run。

## 結案檢查

- 基準：rebase 至 `origin/main` 的 `87fb2a7`（已包含 #71／PR #77）後執行完整檢查。
- `pwsh -NoProfile -File ./scripts/ci.ps1 -Job Full`：結束碼 0；388 項 .NET 測試、87 項 Playwright E2E 全過，沒有失敗或重試。模型 migration 檢查、前端型別檢查／建置與全套畫面掃描通過。
- 本次使用專屬測試連接埠與 `E2E_WORKERS=2`，隔離其他 worker 的本機站台。
- #74 額外畫面檢查：設定 `ISSUE74_DETECT_CDP=9744` 後執行 `npx playwright test --config issue74-review.config.ts`，1 項通過；1440×900／390×844、淺／深色與手機第二狀態共 16 次 detect 均回傳空陣列，未新增偵測例外。
- 已目視檢查最後重拍的桌機與手機、淺／深色、筆記清單／編輯與錯題清單；評分完整可見，沒有水平溢出。空狀態、網路失敗、重試、自動儲存、保留其他回答、移除題目的舊回答與隱藏卡片快捷鍵都已有 API 或 E2E 驗證。
- persistence：沿用且更新 DESIGN.md 的這三頁說明，不更動共用 token 與元件介面。
- fidelity：符合核可稿的卡片翻面／四段評分、統計卡與日曆、筆記雙欄／手機兩層；資料全部來自 API。
- material_fixes：F1–F5 已修正，無未解的必要視覺修正。
- disposition：ship（本票三個功能頁與相容 API 範圍）。
