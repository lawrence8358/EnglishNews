# 文法題型驗證（虛構課程）

冠詞、介系詞與重組句子全部使用 `scripts/generate-fictional-fixtures.py` 產生的自製故事，不附原站文字或截圖。

- Cloudberry：17 題冠詞、17 題介系詞、10 題重組句子。
- Clockwork Fox：15 題冠詞、15 題介系詞、10 題重組句子。
- 保留下拉選項、大小寫、重複字詞、固定句尾標點、Unicode 答案陣列與錯題隔離驗證。
- 可重跑入口：`GrammarParserTests`、`GrammarExerciseTests`、`web/e2e/grammar-kinds.spec.ts`；完整檢查用 `pwsh -NoProfile -File ./scripts/ci.ps1`。

舊驗證截圖已移除；最新畫面可由 Playwright 使用虛構樣本重現。
