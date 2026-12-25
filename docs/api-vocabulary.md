# 本課單字 API（#8）

`GET /api/lessons/{id}/vocabulary` 回傳主課程頁的單字，所有難度共用，不含個人資料，不需登入。不存在的課程回 `404`，其餘狀態回 `200`：

```json
{"status":"Ready","error":null,"entries":[{"word":"journal","definition":"英文解釋","example":"主課文中的原句"}]}
```

- `status`：`Pending` 尚未下載；`Ready` 已取得；`Missing` 主課程頁沒有單字表；`Failed` 下載或答案解析未完整。
- `entries` 按原站順序。`definition` 只使用 PDF 的 ANSWERS → VOCABULARY 編號核對左右欄配對，缺答案為 `null`，絕不把同列打亂的選項當解釋。
- `example` 取主課程頁課文中第一個包含完整單字／片語的原句，不分英文大小寫；找不到為 `null`，不生成例句、不接外部字典。
- `Failed` 仍可回已取得的單字與例句；`error` 提供失敗原因，亦記錄在同步紀錄。下次同步補抓，已完成課文無須重抓。
- PDF 保存於 `{DataRoot}/media/source/{原站相對路徑}`；不提供原站 PDF 的下載端點。已保存檔不重抓。
- 管理員 `POST /api/lessons/{id}/reparse` 同時重建課文及單字，只讀已保存 HTML／PDF。既有課程在下次同步或重新解析時補入單字。
- 成員開啟單字分頁且取得 `Ready`／`Missing` 時呼叫既有 vocabulary 進度端點；HTTP 載入失敗與解析失敗不計進度。

可重跑檢查：`VocabularyParserTests`、`VocabularyTests` 與 `web/e2e/vocabulary.spec.ts`，完整入口為 `pwsh -NoProfile -File ./scripts/ci.ps1`。前兩者使用 repo 虛構樣本，E2E 的主要流程從假原站同步；空資料與 HTTP 失敗畫面以 API 回應攔截模擬。
