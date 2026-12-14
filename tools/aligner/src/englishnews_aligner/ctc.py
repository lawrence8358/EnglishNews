"""CTC forced alignment（Viterbi），只用 numpy；輸入是每個音框的 log 機率。"""
from __future__ import annotations

import numpy as np


def forced_align(log_probs: np.ndarray, targets: list[int], blank: int = 0) -> list[tuple[int, int]] | None:
    """回傳每個目標符號佔用的音框範圍 [(第一個音框, 最後一個音框)]；對不上時回傳 None。

    log_probs：形狀 (T, V)。標準 CTC 拓撲：符號之間可插 blank，相同符號相鄰時中間必須有 blank。
    """
    frames = log_probs.shape[0]
    labels = len(targets)
    if labels == 0:
        return []
    states = 2 * labels + 1
    ext = np.full(states, blank, dtype=np.int64)
    ext[1::2] = targets
    # 可以從 s-2 跳過來：非 blank 且與 s-2 的符號不同
    skip = np.zeros(states, dtype=bool)
    skip[3::2] = np.array(targets[1:]) != np.array(targets[:-1])

    neg = -1e30
    score = np.full(states, neg)
    score[0] = log_probs[0, ext[0]]
    score[1] = log_probs[0, ext[1]]
    back = np.zeros((frames, states), dtype=np.int8)  # 0 停留、1 從 s-1、2 從 s-2
    for t in range(1, frames):
        stay = score
        step = np.concatenate(([neg], score[:-1]))
        jump = np.concatenate(([neg, neg], score[:-2]))
        jump = np.where(skip, jump, neg)
        stacked = np.stack([stay, step, jump])
        choice = stacked.argmax(axis=0)
        score = stacked[choice, np.arange(states)] + log_probs[t, ext]
        back[t] = choice
    # 結尾可在最後一個符號或其後的 blank
    end = states - 1 if score[states - 1] >= score[states - 2] else states - 2
    if score[end] <= neg / 2:
        return None
    path = np.empty(frames, dtype=np.int64)
    s = end
    for t in range(frames - 1, -1, -1):
        path[t] = s
        s -= int(back[t, s])
    if path[0] > 1:
        return None
    spans: list[tuple[int, int]] = [(-1, -1)] * labels
    for t, state in enumerate(path):
        if state % 2 == 1:
            k = state // 2
            first, _ = spans[k]
            spans[k] = (t if first < 0 else first, t)
    if any(first < 0 for first, _ in spans):
        return None
    return spans
