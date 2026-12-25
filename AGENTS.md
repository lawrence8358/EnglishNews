# EnglishNews：給 agent 的說明

個人英文新聞複習站：定期抓取 breakingnewsenglish.com 課程，去除廣告後整理成可複習的內容。僅供家庭個人學習；預設只在本機／內網使用，公開部署時所有內容都必須登入（見 [開發與部署說明](docs/development.md#公開部署注意事項)與 ADR-0005）。新增端點要標授權並補進 `RouteAuthorizationTests` 白名單。

- 所有文件、規格、issue、PR、commit 說明一律用繁體中文。
- 產品與設計脈絡見 `PRODUCT.md`；畫面雛型見 `docs/prototype/index.html`（版面與功能以雛型為準，視覺細節以 impeccable 為準）。
- 所有前端工作都要通過 impeccable 的 detect 與 critique。
- **合併前必須在本機跑 `pwsh -NoProfile -File ./scripts/ci.ps1 -Job Full`（含 impeccable detect 與 Playwright E2E）並全部通過**。Azure pipeline 只在 main 合併後跑（`pr: none`）：.NET 測試與前端建置，加發布 `englishnews-site`；PR 不等 Azure 檢查，功能在本機驗證完就合併。細節見 [開發與部署說明](docs/development.md)。
- 部署：前後端同一個站台（ASP.NET Core 提供 Vue 建置後的靜態檔與 API，同一個 origin），以 Docker 打包。
- 規格與工作項目放在 GitHub Issues：每項功能一張規格 issue（例如 #1 是課文筆記單的規格，不是整個專案的原始規格），子 issue 依 `phase:*` 與 `difficulty:*` label 分期與分難度。
- 版權：原站禁止轉載與直接連 MP3；MP3 與圖片必須存本機，不得外連原站資源。

## Agent skills

### Issue tracker

Issue 與規格放在本 repo 的 GitHub Issues，用 `gh` CLI 操作。見 `docs/agents/issue-tracker.md`。

### Triage labels

使用預設的五個 triage label（`needs-triage`、`needs-info`、`ready-for-agent`、`ready-for-human`、`wontfix`），另有 `phase:*` 與 `difficulty:*`。見 `docs/agents/triage-labels.md`。

### Domain docs

single-context：根目錄一份 `GLOSSARY.md` 加 `docs/adr/`。見 `docs/agents/domain.md`。
