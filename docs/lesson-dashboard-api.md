# 課程清單與閱讀位置 API（#72）

所有資料來自目前成員 cookie，禁止由請求指定 MemberId；兩個新增端點皆要求成員身分，管理員身分無法代替成員。讀取摘要回 `Cache-Control: no-store`。

| 請求 | 輸入／回應 |
|---|---|
| `PUT /api/me/lessons/{id}/reading-position` | JSON `{ "level": 3, "paragraph": 2 }`；段落從 1 開始，必須存在於該課該難度；成功回 204，課程不存在 404，無效難度或段落 400，未登入 401；重送為冪等更新 |
| `GET /api/me/lessons/dashboard` | `today`、`newLessonCount`、`continueLesson`（無紀錄時 null）、`dueFlashcards`、`mistakes`、`weeklyReadLessons`、`weeklyStudyDays`、`weeklyQuestions`、`weeklyAccuracy`（無題目時 null） |

`continueLesson` 包含 id、title、level、paragraph、progress、imageUrl；取最新寫入紀錄，progress 沿用「每種可批改練習至少交過一次」的比例。`imageUrl` 只提供本站媒體端點，沒有本機圖片時 null。既有 `GET /api/me/lessons` 增加可選 imageUrl 欄位，其餘欄位與篩選不變。

「新課程」指站台時區今天刊登的課程，不是虛構數字或第一次同步時間。到期卡採與複習頁相同的站台時區當日結束界線。這週從站台時區週一開始；閱讀課數是最後閱讀時間在本週的不同課程數（不是完成課數），練習天數、題數與正確率來自 LearningReviews。沒有收集聽力分鐘數，因此不顯示。

閱讀頁捲動到可見段落或速讀亮到某段時，250ms 防抖寫入並依序送出；離頁時送出待存位置。寫入失敗會顯示可恢復提示，之後段落操作重試。朗讀因原站沒有逐段時間戳，依播放進度與段落字數比例估計段落，屬近似位置。繼續入口保留難度及 `#paragraph-N`，載入後捲至該段。

可重跑驗證：`LessonListTests`（API 合約、隔離與資料驗證）、`RouteAuthorizationTests`（授權白名單），以及 `web/e2e/lesson-dashboard.spec.ts`（捲動保存、還原、複習入口、390px 淺深色與圖片佔位）。
