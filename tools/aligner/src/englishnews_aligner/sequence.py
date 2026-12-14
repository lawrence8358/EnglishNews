"""用已知課文對語音辨識的字級時間做序列對齊，得到每一句的起點與終點。

只用標準函式庫，不跑模型：輸入是語音辨識的字（含起訖秒數），輸出是每一句的時間。

- 課文前面加上片頭（標題＋「This is Breaking News English dot com.」）一起對齊，片頭不輸出。
- 對齊採用半全域的 Needleman–Wunsch：容許辨識錯字（相似字給部分分數）、漏字、多字；
  語音辨識在頭尾多出的字不扣分。
- 一句裡沒有任何字對上（完全相同或相似）就算「未對上」，起點由前後句依字數內插。
"""
from __future__ import annotations

from dataclasses import dataclass, field
from difflib import SequenceMatcher
from functools import lru_cache

from .textnorm import raw_words, tokens_of_word

LEAD_IN_SITE = "This is Breaking News English dot com."

MATCH = 3.0
FUZZY = 1.5
SUBSTITUTE = -1.0
GAP = -1.0


@dataclass(frozen=True)
class Word:
    """語音辨識的一個字。"""

    text: str
    start: float
    end: float


@dataclass
class SentenceTiming:
    start: float
    end: float
    matched: bool
    # 對齊到的語音辨識字範圍（含頭不含尾）；未對上時為 None
    hyp_range: tuple[int, int] | None = None
    # 第一個字是否直接對上（決定起點可信度）
    first_word_aligned: bool = False


@dataclass
class AlignmentResult:
    sentences: list[SentenceTiming]
    lead_in_end: float | None
    matched_tokens: int
    total_tokens: int
    words: list[Word] = field(default_factory=list)

    @property
    def unmatched_count(self) -> int:
        return sum(1 for s in self.sentences if not s.matched)

    @property
    def starts(self) -> list[float]:
        return [s.start for s in self.sentences]

    @property
    def ends(self) -> list[float]:
        return [s.end for s in self.sentences]

    @property
    def token_match_ratio(self) -> float:
        return self.matched_tokens / self.total_tokens if self.total_tokens else 0.0


@lru_cache(maxsize=65536)
def similarity(a: str, b: str) -> float:
    if a == b:
        return 1.0
    if len(a) < 3 or len(b) < 3:
        return 0.0
    return SequenceMatcher(None, a, b, autojunk=False).ratio()


def _pair_score(a: str, b: str) -> tuple[float, int]:
    """回傳（分數，種類）：種類 2＝相同、1＝相似、0＝替換。"""
    if a == b:
        return MATCH, 2
    if similarity(a, b) >= 0.7:
        return FUZZY, 1
    return SUBSTITUTE, 0


def _tokenize_units(units: list[str]) -> tuple[list[str], list[int], list[int]]:
    """把多個單位（句子）切成 token；回傳 token、每個 token 屬於第幾個單位、屬於單位內第幾個原始字。"""
    tokens: list[str] = []
    owner: list[int] = []
    word_index: list[int] = []
    for unit_index, unit in enumerate(units):
        for w_index, raw in enumerate(raw_words(unit)):
            for token in tokens_of_word(raw):
                tokens.append(token)
                owner.append(unit_index)
                word_index.append(w_index)
    return tokens, owner, word_index


def _hyp_tokens(words: list[Word]) -> tuple[list[str], list[int]]:
    tokens: list[str] = []
    owner: list[int] = []
    for index, word in enumerate(words):
        for raw in raw_words(word.text):
            for token in tokens_of_word(raw):
                tokens.append(token)
                owner.append(index)
    return tokens, owner


def align_tokens(ref: list[str], hyp: list[str]) -> list[tuple[int | None, int | None, int]]:
    """半全域對齊。回傳 (ref 索引, hyp 索引, 種類) 的序列；種類 2 相同、1 相似、0 替換、-1 空位。"""
    n, m = len(ref), len(hyp)
    neg = float("-inf")
    # score[i][j]：ref 前 i 個、hyp 前 j 個的最佳分數。hyp 開頭多出的字不扣分。
    score = [[neg] * (m + 1) for _ in range(n + 1)]
    back = [[0] * (m + 1) for _ in range(n + 1)]  # 1 對角、2 上（ref 空位）、3 左（hyp 多字）
    for j in range(m + 1):
        score[0][j] = 0.0
        back[0][j] = 3
    for i in range(1, n + 1):
        score[i][0] = score[i - 1][0] + GAP
        back[i][0] = 2
    for i in range(1, n + 1):
        a = ref[i - 1]
        row, prev = score[i], score[i - 1]
        brow = back[i]
        for j in range(1, m + 1):
            s, _ = _pair_score(a, hyp[j - 1])
            best, move = prev[j - 1] + s, 1
            up = prev[j] + GAP
            if up > best:
                best, move = up, 2
            left = row[j - 1] + GAP
            if left > best:
                best, move = left, 3
            row[j] = best
            brow[j] = move
    # hyp 結尾多出的字不扣分：從最後一列分數最高處回溯
    end_j = max(range(m + 1), key=lambda j: score[n][j])
    path: list[tuple[int | None, int | None, int]] = []
    for j in range(m, end_j, -1):
        path.append((None, j - 1, -1))
    i, j = n, end_j
    while i > 0 or j > 0:
        move = back[i][j] if i > 0 else 3
        if move == 1:
            _, kind = _pair_score(ref[i - 1], hyp[j - 1])
            path.append((i - 1, j - 1, kind))
            i, j = i - 1, j - 1
        elif move == 2:
            path.append((i - 1, None, -1))
            i -= 1
        else:
            path.append((None, j - 1, -1))
            j -= 1
    path.reverse()
    return path


def align_sentences(
    sentences: list[str],
    words: list[Word],
    title: str | None = None,
    duration: float | None = None,
) -> AlignmentResult:
    """把課文句子對到語音辨識的字，回傳每句起訖時間。"""
    lead_units = [u for u in (title, LEAD_IN_SITE) if u]
    units = lead_units + list(sentences)
    lead_count = len(lead_units)
    ref, ref_owner, _ = _tokenize_units(units)
    hyp, hyp_owner = _hyp_tokens(words)
    path = align_tokens(ref, hyp)

    ref_to_hyp: dict[int, tuple[int, int]] = {}
    for r, h, kind in path:
        if r is not None and h is not None:
            ref_to_hyp[r] = (h, kind)

    unit_count = len(units)
    unit_tokens: list[list[int]] = [[] for _ in range(unit_count)]
    for r, owner in enumerate(ref_owner):
        unit_tokens[owner].append(r)

    matched_tokens = sum(1 for r, (_, kind) in ref_to_hyp.items() if kind >= 1 and ref_owner[r] >= lead_count)
    total_tokens = sum(1 for owner in ref_owner if owner >= lead_count)

    timings: list[SentenceTiming | None] = []
    lead_in_end: float | None = None
    for unit_index in range(unit_count):
        refs = unit_tokens[unit_index]
        aligned = [(r, *ref_to_hyp[r]) for r in refs if r in ref_to_hyp]
        good = [a for a in aligned if a[2] >= 1]
        if unit_index < lead_count:
            if good:
                lead_in_end = words[hyp_owner[aligned[-1][1]]].end
            continue
        if not good or not refs:
            timings.append(None)
            continue
        first_h = hyp_owner[aligned[0][1]]
        last_h = hyp_owner[aligned[-1][1]]
        timings.append(
            SentenceTiming(
                start=words[first_h].start,
                end=words[last_h].end,
                matched=True,
                hyp_range=(first_h, last_h + 1),
                first_word_aligned=aligned[0][0] == refs[0],
            )
        )

    filled = _interpolate(timings, sentences, lead_in_end, duration, words)
    return AlignmentResult(
        sentences=filled,
        lead_in_end=lead_in_end,
        matched_tokens=matched_tokens,
        total_tokens=total_tokens,
        words=words,
    )


def _interpolate(
    timings: list[SentenceTiming | None],
    sentences: list[str],
    lead_in_end: float | None,
    duration: float | None,
    words: list[Word],
) -> list[SentenceTiming]:
    """未對上的句子依前後已知時間與字數比例內插。"""
    count = len(timings)
    result: list[SentenceTiming] = []
    end_of_audio = duration if duration is not None else (words[-1].end if words else 0.0)
    i = 0
    while i < count:
        if timings[i] is not None:
            result.append(timings[i])  # type: ignore[arg-type]
            i += 1
            continue
        j = i
        while j < count and timings[j] is None:
            j += 1
        left = result[-1].end if result else (lead_in_end or 0.0)
        right = timings[j].start if j < count else end_of_audio  # type: ignore[union-attr]
        weights = [len(sentences[k]) + 12 for k in range(i, j)]
        total = sum(weights) or 1
        at = left
        span = max(right - left, 0.0)
        for k, weight in zip(range(i, j), weights):
            length = span * weight / total
            result.append(SentenceTiming(start=at, end=at + length, matched=False))
            at += length
        i = j
    return result
