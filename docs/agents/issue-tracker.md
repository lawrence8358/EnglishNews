# Issue tracker：GitHub

本 repo（`<your-account>/EnglishNews`）的 issue 與規格都放在 GitHub Issues，所有操作一律用 `gh` CLI。issue、規格、留言一律用繁體中文。

## 慣例

- **建立 issue**：`gh issue create --title "..." --body "..."`，多行內容用 heredoc 或 `--body-file`。
- **讀取 issue**：`gh issue view <number> --json number,title,body,labels,comments`。
- **列出 issue**：`gh issue list --state open --json number,title,body,labels,comments --jq '[.[] | {number, title, body, labels: [.labels[].name], comments: [.comments[].body]}]'`，視需要加 `--label`、`--state`。
- **設為父 issue 的子 issue**：`gh issue create --parent <parent> ...`，或事後 `gh issue edit <parent> --add-sub-issue <child>`（`gh` 2.94+）。沒有子 issue 功能時，在子 issue 內文最上方寫 `Part of #<parent>`。
- **阻擋關係（Blocking）**：使用 GitHub 原生 issue dependencies。`gh issue create --blocked-by <n>,<n> ...` 或 `gh issue edit <child> --add-blocked-by <blocker>`（`gh` 2.94+）。不支援時在內文最上方寫 `Blocked by: #<n>, #<n>`。所有阻擋者都關閉後，該票才算可開工。
- **計算未關閉的阻擋者**：`gh api repos/<your-account>/EnglishNews/issues/<n> --jq .issue_dependencies_summary.blocked_by`（0 代表可開工）。
- **留言**：`gh issue comment <number> --body "..."`
- **加／移除 label**：`gh issue edit <number> --add-label "..."` / `--remove-label "..."`
- **關閉**：先 `gh issue comment <number> --body "..."` 說明原因，再 `gh issue close <number>`。

只在本 repo 開 issue，不要開到其他 repo。

## PR 作為需求來源

**PRs as a request surface: no.**（若要把外部 PR 當成需求單處理，改成 `yes`；`/triage` 會讀這個旗標。）

GitHub 的 issue 與 PR 共用編號，單獨的 `#42` 可能是任一種：先試 `gh pr view 42`，失敗再 `gh issue view 42`。

## 當 skill 說「發佈到 issue tracker」

建立一張 GitHub issue。

## 當 skill 說「取得相關的票」

依上方「讀取 issue」的方式讀取。

## Wayfinding 操作（`/wayfinder` 使用）

- **Map**：一張貼有 `wayfinder:map` label 的 issue，內含 Notes / Decisions-so-far / Fog。
- **子票**：以 GitHub 子 issue 掛在 map 下；label 為 `wayfinder:<type>`（`research`/`prototype`/`grilling`/`task`）；認領後指派給負責的開發者。
- **Frontier**：map 底下仍開啟、沒有未關閉阻擋者、也還沒被指派的子票，依 map 順序取第一張。
- **認領**：`gh issue edit <n> --add-assignee @me`。
- **完成**：留言答案 → 關閉 → 在 map 的 Decisions-so-far 補上摘要與連結。
