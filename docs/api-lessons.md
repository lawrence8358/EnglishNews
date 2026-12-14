# 課程清單 API（#5）

所有清單依日期新到舊、同日依 slug 排序。搜尋 `q` 比對標題與摘要的文字，不分英文大小寫；`%`、`_` 是普通文字。

| 端點 | 契約 |
| --- | --- |
| `GET /api/lessons?q=&difficulty=Easier` | 公開課程資訊，不含個人資料；difficulty 可省略或為 Easier／Harder，其他值回 400 |
| `GET /api/me/lessons?q=&difficulty=Harder&unfinished=true&favorites=true` | 目前 cookie 成員的課程清單；條件可組合，含 `isFavorite` 與 `progress`（0–100）；`no-store` |
| `PUT /api/me/lessons/{id}/favorite` | 收藏，成功回 204；重送仍成功 |
| `DELETE /api/me/lessons/{id}/favorite` | 取消收藏，成功回 204；重送仍成功 |

`/api/me` 均需 PIN 驗證 cookie，未驗證回 401。寫入不存在的課程回 404。呼叫者不能指定成員 id，收藏與進度一律取 cookie 成員。

進度依練習完成度計算（#10）：這一課可以對答案的練習中，成員至少交過一次作答（`POST /api/me/exercises/{id}/attempts`）的比例，四捨五入成 0–100，對應「未開始」、「進行中」與「已完成」。「此題沒有答案」的練習不計入；一課沒有任何可對答案的練習時進度為 0。未完成篩選包含 0%。第一期以分頁開啟紀錄計算的方式與其端點已移除。練習 API 見 README 的「練習題與錯題」。

可重跑的契約驗證：`dotnet test --solution EnglishNews.slnx -p:SkipFrontendBuild=true`，見 `LessonListTests`；前端流程：`cd web` 後 `npm run build`、`npx playwright test lessons.spec.ts`。測試透過同步 API 匯入 repo 樣本，沒有直接寫入課程資料庫。
