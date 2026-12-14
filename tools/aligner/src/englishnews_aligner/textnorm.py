"""把課文與語音辨識結果轉成可比對的小寫字詞（token）。

數字一律展開成英文念法（2026 → two thousand twenty six），兩邊用同一套規則，
語音辨識寫成阿拉伯數字或英文字都能對上大部分的字。只用標準函式庫。
"""
from __future__ import annotations

import re

_ONES = [
    "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine",
    "ten", "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen",
    "seventeen", "eighteen", "nineteen",
]
_TENS = ["", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"]
_SCALES = [(10**12, "trillion"), (10**9, "billion"), (10**6, "million"), (1000, "thousand")]
_ORDINAL_SUFFIX = re.compile(r"^(\d+)(st|nd|rd|th)$")
_ORDINAL_WORDS = {
    "one": "first", "two": "second", "three": "third", "five": "fifth", "eight": "eighth",
    "nine": "ninth", "twelve": "twelfth",
}

# 課文、辨識結果裡的一個「字」：英數字，可含撇號、連字號、小數點或千分位逗號
_RAW_WORD = re.compile(r"[$£€]?[A-Za-z0-9]+(?:['’.,\-][A-Za-z0-9]+)*%?")


def number_words(value: int) -> list[str]:
    """非負整數的英文念法（美式，不加 and）。"""
    if value < 0:
        return ["minus", *number_words(-value)]
    if value < 20:
        return [_ONES[value]]
    if value < 100:
        tens, ones = divmod(value, 10)
        return [_TENS[tens]] + ([_ONES[ones]] if ones else [])
    if value < 1000:
        hundreds, rest = divmod(value, 100)
        return [_ONES[hundreds], "hundred"] + (number_words(rest) if rest else [])
    for scale, name in _SCALES:
        if value >= scale:
            head, rest = divmod(value, scale)
            return number_words(head) + [name] + (number_words(rest) if rest else [])
    raise AssertionError("unreachable")


def _ordinal(words: list[str]) -> list[str]:
    last = words[-1]
    if last in _ORDINAL_WORDS:
        last = _ORDINAL_WORDS[last]
    elif last.endswith("y"):
        last = last[:-1] + "ieth"
    else:
        last = last + "th"
    return [*words[:-1], last]


def _expand(raw: str) -> list[str]:
    """把一個原始字展開成 token（已小寫、去標點）。"""
    word = raw.lower().replace("’", "'")
    prefix: list[str] = []
    suffix: list[str] = []
    if word[:1] in "$£€":
        suffix.append({"$": "dollars", "£": "pounds", "€": "euros"}[word[0]])
        word = word[1:]
    if word.endswith("%"):
        suffix.insert(0, "percent")
        word = word[:-1]
    tokens: list[str] = []
    # 連字號與網址的點當成分隔（English.com → english com）
    for part in re.split(r"[-.](?=[a-z])|(?<=[a-z])[-.]", word):
        if not part:
            continue
        tokens.extend(_expand_part(part))
    return prefix + tokens + suffix


def _expand_part(part: str) -> list[str]:
    ordinal = _ORDINAL_SUFFIX.match(part)
    if ordinal:
        return _ordinal(number_words(int(ordinal.group(1))))
    if re.fullmatch(r"\d{1,3}(?:,\d{3})+", part):
        return number_words(int(part.replace(",", "")))
    if re.fullmatch(r"\d+\.\d+", part):
        whole, frac = part.split(".")
        return number_words(int(whole)) + ["point"] + [_ONES[int(d)] for d in frac]
    if part.isdigit():
        return number_words(int(part))
    # 字母與數字混在一起（1990s、covid19）：拆開後各自展開
    pieces = re.findall(r"\d+|[a-z']+", part)
    out: list[str] = []
    for piece in pieces:
        if piece.isdigit():
            out.extend(number_words(int(piece)))
        else:
            cleaned = piece.replace("'", "")
            if cleaned:
                out.append(cleaned)
    return out


# 「$202 million」念成「two hundred two million dollars」：貨幣單位移到數量級後面
_CURRENCY_SCALE = re.compile(r"([$£€])(\d[\d,.]*)\s+(thousand|million|billion|trillion)\b", re.IGNORECASE)
_CURRENCY_WORD = {"$": "dollars", "£": "pounds", "€": "euros"}


def raw_words(text: str) -> list[str]:
    """把一段文字切成原始的字（保留大小寫與數字寫法）。"""
    text = _CURRENCY_SCALE.sub(lambda m: f"{m.group(2)} {m.group(3)} {_CURRENCY_WORD[m.group(1)]}", text)
    return _RAW_WORD.findall(text)


def tokens_of_word(raw: str) -> list[str]:
    return _expand(raw)


def tokenize(text: str) -> list[str]:
    """整段文字的 token。"""
    out: list[str] = []
    for raw in raw_words(text):
        out.extend(_expand(raw))
    return out
