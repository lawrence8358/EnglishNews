"""對齊結果與信心檢查（不跑模型）。"""
from __future__ import annotations

from dataclasses import dataclass, field


@dataclass
class TimingResult:
    starts: list[float]
    ends: list[float]
    unmatched: int
    duration: float
    coarse_starts: list[float]
    lead_in_end: float | None
    token_match_ratio: float
    refined: int = 0
    # 每句 CTC 對齊信心（字母所在音框的平均 log 機率，越接近 0 越好）
    ctc_scores: list[float] = field(default_factory=list)
    problems: list[str] = field(default_factory=list)

    @property
    def confident(self) -> bool:
        return not self.problems


def check(result: TimingResult, sentence_count: int, max_unmatched_ratio: float) -> list[str]:
    """信心檢查：未對上句太多、時間不合理就不上傳。"""
    problems: list[str] = []
    if sentence_count == 0:
        problems.append("沒有句子")
        return problems
    allowed = max(1, int(sentence_count * max_unmatched_ratio))
    if result.unmatched > allowed:
        problems.append(f"未對上 {result.unmatched}/{sentence_count} 句（上限 {allowed}）")
    if result.token_match_ratio < 0.6:
        problems.append(f"課文只有 {result.token_match_ratio:.0%} 的字對上，課文和音檔可能不一致")
    starts = result.starts
    if any(b <= a for a, b in zip(starts, starts[1:])):
        problems.append("句子起點沒有遞增")
    if starts and (starts[0] < 0 or starts[-1] >= result.duration):
        problems.append("句子起點超出音檔長度")
    return problems
