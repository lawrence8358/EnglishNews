# v2 設計系統

本次依主人核可的 `EnglishNews-設計稿-v2/DESIGN-NOTE.md` 實作；以家庭英文複習的 Operate／Read 模式為主。

## Direction contract

- THESIS：沿用既有閱讀網站的鼠尾草綠、米白與水彩閱讀插圖，讓每日複習有固定可辨識的入口。
- OWN-WORLD：米白背景、白卡片、綠色操作與桃色點綴；Noto Sans TC、16px 卡片與 10px 控制項圓角。
- STORY：選成員後從課程、複習、統計、筆記四個入口前進；管理與個人設定保留在側欄。
- FIRST VIEWPORT：桌機 240px 側欄、80px 頂端列與頁首插圖；390px 手機 64px 頂端列及四分頁底列。課程手機列顯示返回與 API 課名。
- FORM：頁內內容順序與操作沿用既有版本；本次只建立 shell、共用元件與樣式。
- SCENE：家庭白天與夜間都可能閱讀；預設跟隨系統，並提供可保存的淺／深色偏好。

## Token 與資產

`web/src/tokens.css` 是色彩、字級、字重、行高、圓角、陰影與間距的唯一來源。`--bg/ink/mute/line/soft/red/ok/highlight` 是過渡期相容名稱；新增元件請優先使用 `--surface/text/primary-ink/danger` 等語意名稱。`--red` 在舊頁仍代表強調色；錯誤元件應用 `--danger`。

字型由 `@fontsource-variable/noto-sans-tc` 提供，透過 Vite 打包為同源 woff2，unicode-range 分檔按需下載；字重涵蓋 400／500／600／700，備用 Microsoft JhengHei。套件附 SIL Open Font License。

`web/public/images` 保存 A01–A08 與 M1–M24 WebP；D01–D04 示意課程圖片不引入。M4–M24 的產圖來源與提示見 [頭像素材](docs/avatar-assets.md)。頭像選擇器分人物（8 張）／動物（16 張），桌機五欄、手機三欄；標題及關閉按鈕固定在可捲動選項之外。

## 共用元件

| 元件 | 用法 |
|---|---|
| BaseButton | `variant="primary"`（預設）或 `secondary`；可傳 `disabled`、`type="submit"` 與 click 事件 |
| FilterPill | `:selected="條件" @click="切換"`；內容放預設 slot，元件提供 aria-pressed |
| StatusBadge | `kind="easier"`（另支援 `harder`、`success`、`failure`）；文字放 slot，包含狀態圓點 |
| BaseCard | 內容放 slot；20px 內距、16px 圓角與通用陰影 |
| StatCard | `label="完成課程" :value="數字"`；`#icon` slot 放 AppIcon |
| SearchBar | `v-model="字串" @search="提交"`；`label` 指定可及名稱，`placeholder` 可覆寫 |
| PageHeader | `title`、`description`、`illustration="/images/a03-header-lessons.webp"`；slot 支援含插值說明 |
| AppIcon | `name="book"`（另支援 `review`、`stats`、`notes`、`menu`、`search`、`back`、`download`、`settings`、`avatar`、`members`），可指定 size |
| ThemeSelect | 跟隨系統／淺色／深色三選一；使用 englishnews-theme localStorage，受限時仍能本次切換 |

既有 `.btn`、`.btn-ghost`、`.input`、`.tag-easier`、`.tag-harder` 沿用上述 token；#71–#74 可以逐頁採用元件，不必同時改資料或內部排版。

頂端成員下拉選單採 `--surface` 卡片、`--radius-card` 圓角與 `--shadow` 淡陰影；選單列不套 `.btn` 外框，button 與 RouterLink 共用置中圖示／文字、600 字重、至少 44px 高度、8px 列間距與無底線樣式。hover／focus 用 `--primary-light`，按下用主按鈕配色，focus-visible 保留清楚輪廓；Escape 關閉並返回頭像，點選外部或焦點離開也會收起。

筆記與討論回答仍保存在各課程中；`/notes` 集中列出目前成員有內容的筆記與回答，提供課名／題目／摘要搜尋。桌機採左清單右編輯，手機採清單到編輯兩層；修改後自動儲存並顯示時間，可回到原課程。`/review` 桌機並排單字卡與錯題、手機切換；四段評分與預告間隔由伺服器計算。`/stats` 使用 StatCard、BaseCard 與既有 token 呈現統計、12 週日曆及本週明細。
