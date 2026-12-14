# 家用對齊工具 API 契約

管理員在「管理員帳號 → 逐句時間軸」建立權杖，只有當次回應顯示明文。工具以 `Authorization: Bearer <token>` 呼叫以下三個端點；權杖不能讀一般課程 API、操作管理功能或登入。停用與重新產生立即使舊權杖失效。每次成功驗證都更新最後回報時間，包含下載音檔。

## 取得待辦

`GET /api/aligner/pending?limit=20`，limit 為 1–100，預設 20。回傳 JSON **陣列**，每筆欄位如下：

| 欄位 | 型別／意義 |
| --- | --- |
| lessonId、level、audioId | 整數；audioId 是網站本機中速音檔 ID |
| voice | `default`（未標口音）、`british`、`american` |
| durationSeconds | MP3 長度，秒，浮點數 |
| audioHash | 本機完整 MP3 位元組的 SHA-256，小寫 hex |
| textHash | 句子以換行串接後 UTF-8 的 SHA-256，小寫 hex；工具原樣帶回 |
| title | 課程標題；不是課文句子的一部分 |
| sentences | 字串陣列，依 `ReadingText.SplitSentences` 與段落順序 |

只列有課文且本機 MP3 可讀的中速錄音。沒有結果、課文變更、來源 audioId／audioHash 變更，或儲存版本低於網站最低版本（目前 **1**）都會回到待辦。其他語速不另外對齊；英國與北美必須各算一份。待辦沒有租約，多台工具可能拿到同一筆，成功結果可重複上傳覆寫。

## 下載音檔

`GET /api/aligner/audio/{audioId}` 回本機 MP3，支援 Range；不存在回 404。請計算下載內容的 SHA-256，若與待辦不同，重新取得待辦。

## 上傳時間軸

`PUT /api/aligner/timings`，`Content-Type: application/json`：

```json
{
  "lessonId": 123,
  "level": 3,
  "voice": "british",
  "audioId": 456,
  "audioHash": "原樣帶回待辦的 audioHash",
  "textHash": "原樣帶回待辦的 textHash",
  "sentenceStarts": [7.2, 12.5],
  "sentenceEnds": [11.9, 18.4],
  "model": "large-v3",
  "algorithmVersion": 1,
  "unmatchedSentences": 0
}
```

`sentenceStarts` 是中速音檔的秒數，必須和 sentences 等長，有限、非負、嚴格遞增、小於 MP3 長度。`sentenceEnds` 可省略或 null；提供時必須等長，每句結束大於開始、不超過下一句開始或音檔長度。`model` 不得空白且最多 100 字，`algorithmVersion` 是整數且至少為 1；`unmatchedSentences` 是介於 0 與句數的整數。未對上句子由工具內插後仍須提供完整起點陣列，並記錄未對上句數。

成功回 **204**；格式或時間驗證錯誤回 **400**，來源音檔或課文變更回 **409**（重新取得待辦、下載並對齊）；無效／停用權杖回 **401**。錯誤內容為 `{ "code": "...", "message": "..." }`。工具不須呼叫其他網站 API。

## 網頁與管理

`GET /api/lessons/{id}/audio?level=N` 的各 track 有有效時間軸時新增 `timing: { sentenceStarts, sentenceEnds, durationSeconds }`，沒有時省略 timing。秒數已依該 track 與中速音檔長度比例換算；北美只用自己的時間軸。前端再依瀏覽器實際音檔長度套用比例，處理解碼器的微小長度差異。過期結果不提供給前端。

以下端點只接受管理員 cookie，工具權杖不能使用：

- `GET /api/admin/aligner/status`：`aligned`、`pending`、`lastSeenAt`（UTC 或 null）、`algorithmVersion`、`tokens`（id、createdAt、disabledAt、lastSeenAt）。數量以「課程／難度／中速口音」為單位。
- `POST /api/admin/aligner/tokens`：回 `{ id, token }`，明文只顯示一次且 `Cache-Control: no-store`。
- `DELETE /api/admin/aligner/tokens/{id}`：停用，回 204。
- `POST /api/admin/aligner/tokens/{id}/regenerate`：同一筆交易停用舊權杖並建立新權杖，回 `{ id, token }`。

管理頁超過 3 天未回報或從未回報時提示檢查家用工具。對齊服務只需家裡連到網站，網站不回連家裡。
