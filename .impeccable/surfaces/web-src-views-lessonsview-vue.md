---
version: 1
slug: "web-src-views-lessonsview-vue"
primary_target: "web/src/views/LessonsView.vue"
related_targets: []
---

# 課程清單表面簡報
範圍：#72，web/src/views/LessonsView.vue。模式：Operate；家庭成員每天選課、接續閱讀及處理到期複習。
約束：沿用 #70 token、PageHeader、BaseCard、FilterPill、StatusBadge；真實 API 資料，390px 與桌機淺深色；課程圖片只用本機媒體端點。

## Direction contract
- THESIS：用真實的上次段落與今日待複習數，讓成員立即找到下一步。
- OWN-WORLD：既有米白底、鼠尾草綠、桃色接續區及水彩插圖，沿用 Noto Sans TC 與 16px 卡片。
- STORY：先接續閱讀，再依難度、未完成或收藏挑課，旁欄提供複習與本週摘要。
- FIRST VIEWPORT：桌機主欄與 268px 右欄、78px 直式課圖；手機單欄，複習置於課程後；保留可用搜尋與篩選。
- FORM：seed: none (pinned)；「課程清單＋繼續上次＋今天的複習」，主人已核可的 EnglishNews-設計稿-v2。
- FINISH："unreviewed and undocumented is unfinished; this build ends with the finish review, the verdict, DESIGN.md, and every shipping raster carrying its provenance"
