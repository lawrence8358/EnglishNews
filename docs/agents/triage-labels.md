# Triage labels

各 skill 使用五種標準的 triage 角色。本檔把角色對應到本 repo 實際使用的 label 字串。

| mattpocock/skills 的角色 | 本 repo 的 label | 意義 |
| ------------------------ | ---------------- | ---- |
| `needs-triage`           | `needs-triage`    | 需要維護者評估 |
| `needs-info`             | `needs-info`      | 等待回報者補充資訊 |
| `ready-for-agent`        | `ready-for-agent` | 規格完整，可交給 AFK agent 實作 |
| `ready-for-human`        | `ready-for-human` | 需要人工實作 |
| `wontfix`                | `wontfix`         | 不處理 |

當 skill 提到某個角色（例如「套用 AFK-ready 的 triage label」），就使用上表對應的 label。

## 其他 label

- `phase:1`、`phase:2`、`phase:3`：所屬分期（見 `PRODUCT.md` 的「分期」）。
- `difficulty:low`、`difficulty:medium`、`difficulty:high`：任務難易度，主人依此派合乎成本的代理。每張子 issue 內文的「難易度」段落寫一句判斷理由；新開子 issue 時也要加上。
