# 錯題本與重練 API（#19）

所有 `/api/me` 端點均以成員 cookie 識別身分，未登入回 401。個人資料回應不快取。

| 方法與路徑 | 輸入與回應 |
| --- | --- |
| `GET /api/me/mistakes` | 可選 `lessonId`、`kind`，同時提供時取交集。原有陣列新增 `consecutiveCorrect`，保留錯答與標準答案。 |
| `GET /api/me/mistakes/settings` | `{ requiredCorrect: 2 }`，每位成員預設 2。 |
| `PUT /api/me/mistakes/settings` | `{ requiredCorrect: 1..10 }`，儲存個人門檻；不在範圍回 400，下次批改生效。 |
| `GET /api/me/mistakes/{questionId}/practice` | 單題 `ExerciseResponse`，不含答案，含選項、提示與本站音檔。 |
| `POST /api/me/mistakes/{questionId}/practice` | `{ response: "答案" }`，回 `{ result, consecutiveCorrect, requiredCorrect, removed, reviewToken }`。答案沿用題型批改規則；過長回 400。 |
| `POST /api/me/mistakes/reviews` | 完成本輪：`{ reviewTokens: [...] }`，成功回 204。憑證由單題批改 API 簽發，效期一天，限定同一成員且每題只能列一次；無效憑證回 400。 |

題目不在目前成員錯題本（包括已移出或其他成員的題目）回 404；沒有標準答案回 409。連續答對達門檻後刪除該成員的錯題，答錯歸零並更新錯答紀錄；一般練習再次答錯亦歸零。重練只改這一題，不改寫完整練習最近一次結果或其他題目；每輪每題僅出一次，須另開一輪繼續累計。

可重跑驗證：`pwsh -NoProfile -File ./scripts/ci.ps1`，包含 `ExerciseTests` 的三項錯題重練與統計 API 整合測試，以及 `web/e2e/mistakes.spec.ts`。所有內容來自 repo 的虛構樣本，不連原站。

完成本輪時以憑證中的實際批改結果呼叫 `ILearningActivityRecorder.RecordAsync(memberId, "mistakes", correct, total)`，納入共用學習統計。略過的題目不計分母；空白整輪不新增學習日；返回列表中止的輪次不寫入統計，但各題已完成的批改與移出仍保留。憑證不接受前端修改分數，亦不能跨成員提交；已移出的題目仍能完成該輪統計。單字卡來源 `flashcard` 由單字卡功能負責。
