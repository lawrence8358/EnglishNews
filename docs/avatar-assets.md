# 頭像素材與更新介面

M1–M3 是既有素材；M4–M10 於 2026-12-14 使用內建 ImageGen 產生，以 M1–M3 作為風格參考，沒有使用真人照片或原站資源。逐張檢查主體、色調、線條及構圖後，以 Pillow Lanczos 縮成與既有圖一致的 512 × 512，轉為 WebP（quality 88、method 6）。

所有產品素材位於 `web/public/images/m1-avatar-girl.webp` 至 `m24-avatar-hamster.webp`，24 張頭像順序與 `web/src/avatars.ts` 一致；以 `python scripts/avatar-overview.py` 重建 [24 張總覽](images/issue84/avatar-overview.webp) 與 M9／M10 逐張比對圖；issue82 的舊總覽保留作歷史紀錄。

## 產圖提示

每張均以以下提示產生，分別替換主體與背景色；M1–M3 為 STYLE REFERENCES。

> Use case: illustration-story. Generate one square family profile avatar of {主體}. Reference images are STYLE REFERENCES only. Match their gentle Japanese children's picture book watercolor, warm cream paper background, fine soft brown pencil outlines, tiny dot eyes, rosy cheeks, muted low contrast colors and visible watercolor paper texture. Centered chest-up portrait in a pale {背景色} watercolor circle with generous cream margin and two to three drifting leaves. Same head scale and simple appealing proportions as references; character fully contained in circle. No lettering, no montage, no watermark. Output one 512x512-style square image.

| 素材 | 主體 | 背景色 |
| --- | --- | --- |
| M4 | middle-aged dad wearing round glasses and a knitted sweater | sage green |
| M5 | kind elderly grandfather with short gray hair | gray blue |
| M6 | kind elderly grandmother with gray hair in a bun | pale peach |
| M7 | teenage schoolgirl with long dark hair | sage green |
| M8 | teenage schoolboy with short dark hair | gray blue |
| M9 | friendly orange and cream cat | pale peach |
| M10 | friendly small floppy-eared puppy | sage green |

## #84 新增動物素材

M11–M24 於 2026-12-14 以內建 ImageGen 逐張產生（沒有使用 CLI／API fallback），M9、M10 為風格參考。以下每張均已並排檢視：保留米白紙底、淡色水彩圓底、柔和棕色輪廓、胸像比例與三片飄葉，並確認動物辨識特徵。均為原創插畫，無既有卡通角色、真人照片或外站資源；轉換設定同 M4–M10：512 × 512、Lanczos、WebP quality 88／method 6。原始 PNG 保留於產圖工具的 generated_images，表內記錄其檔名。

共通提示（逐張代入主體及背景色；兔子指定 sage scarf，其餘為 muted scarf or neckerchief）：

> Use case: illustration-story. Generate ONE square family profile avatar of a {subject}, wearing a small muted scarf or neckerchief. Input images are STYLE REFERENCES only. Match their gentle Japanese children's picture book watercolor, warm cream paper, fine soft brown pencil outlines, tiny dot eyes, rosy cheeks, muted low contrast colors and visible watercolor paper texture. Centered chest-up portrait in a pale {color} watercolor circle with cream margin and three drifting leaves. Match reference cat and puppy head scale, composition, soft flat watercolor lighting. Character fully within the circle. No text, montage, watermark, existing cartoon character or photorealism.

| 素材 | 主體 | 背景色 | 原始 PNG | 檢視證據 |
| --- | --- | --- | --- | --- |
| M11（兔子） | friendly white rabbit with long upright ears | gray blue | `exec-1ae8fca0-44a5-47d3-b135-ee1560145996.png` | [並排比對](images/issue84/compare-m11.webp) |
| M12（熊） | friendly round brown bear | pale peach | `exec-9e437ebf-6ff4-4ed8-9bd7-8859fbb4ca2f.png` | [並排比對](images/issue84/compare-m12.webp) |
| M13（狐狸） | friendly orange fox with cream cheeks | sage green | `exec-d7ac2e78-c399-4046-ad65-ceb4245ef4de.png` | [並排比對](images/issue84/compare-m13.webp) |
| M14（貓頭鷹） | friendly small brown owl | gray blue | `exec-09877be4-2099-442d-9bb5-467f0204300c.png` | [並排比對](images/issue84/compare-m14.webp) |
| M15（熊貓） | friendly giant panda | pale peach | `exec-61dcc002-cda5-4291-a72d-384772cd329e.png` | [並排比對](images/issue84/compare-m15.webp) |
| M16（企鵝） | friendly small penguin with soft charcoal feathers | sage green | `exec-f31f3226-693d-4c0a-875e-ec4b5f4a20c0.png` | [並排比對](images/issue84/compare-m16.webp) |
| M17（刺蝟） | friendly small hedgehog with soft brown spines | gray blue | `exec-8d884bc9-d8f8-4bd8-96f0-3227b710f675.png` | [並排比對](images/issue84/compare-m17.webp) |
| M18（柴犬） | friendly Shiba Inu dog with upright ears | pale peach | `exec-8e1026dd-c0f7-4637-8c85-0db0f35d930d.png` | [並排比對](images/issue84/compare-m18.webp) |
| M19（松鼠） | friendly red squirrel with a fluffy tail visible beside shoulder | sage green | `exec-3dbb18e0-0673-4e78-930d-135d4786e6cc.png` | [並排比對](images/issue84/compare-m19.webp) |
| M20（無尾熊） | friendly gray koala with round fluffy ears | gray blue | `exec-345f6ad4-4285-40a6-b301-02bcc032567f.png` | [並排比對](images/issue84/compare-m20.webp) |
| M21（水獺） | friendly brown river otter | pale peach | `exec-f69d49f7-afb8-440b-935e-201cb1eb0b58.png` | [並排比對](images/issue84/compare-m21.webp) |
| M22（小鹿） | friendly young spotted deer with large ears and no antlers | sage green | `exec-d6bf9585-6183-402f-a444-3557c3b4cd00.png` | [並排比對](images/issue84/compare-m22.webp) |
| M23（海豹） | friendly baby seal with cream fur and small flippers | gray blue | `exec-fad7246b-cad7-414a-8991-566c7ebf87a7.png` | [並排比對](images/issue84/compare-m23.webp) |
| M24（倉鼠） | friendly golden hamster with round cream cheeks | pale peach | `exec-70b66b69-e3a5-4e8d-a068-748650585889.png` | [並排比對](images/issue84/compare-m24.webp) |

## API 契約與預設分配

兩個 PUT 端點均接受 `{ "avatarIndex": 0 }`，有效範圍為 0–23，成功回傳 `MemberDto`（id、name、avatarIndex）。更新立即寫入資料庫，不改 PIN、安全戳記或學習資料。

| 端點 | 授權 | 回應 |
| --- | --- | --- |
| `/api/me/avatar` | 已驗證成員，只以 cookie 判斷本人；請求不能指定他人 | 200、400（索引錯誤）、401（未登入） |
| `/api/admin/members/{id}/avatar` | 管理員；一般成員為 403 | 200、400、401、403、404（找不到成員） |

管理員成員清單新增 `avatarIndex` 欄位。新成員依建立時成員數輪流分配 8 張人物頭像，避免家人更改選擇後影響下一位的預設頭像；既有成員的索引不變，不需資料遷移。

API 驗證位於 `MemberAvatarTests` 與 `RouteAuthorizationTests`；真實站台端到端驗證位於 `web/e2e/avatar.spec.ts`（本人持久化、管理員更新、失敗重試、鍵盤關閉及焦點返回）。
