// 只使用有效對齊結果，不依字數估算（ADR-0007）。

/** 進度比例 ratio 落在第幾句；沒有句子時回傳 -1。 */
export function sentenceAt(starts: readonly number[], ratio: number): number {
  const count = starts.length - 1
  if (count <= 0) return -1
  const clamped = Math.min(Math.max(ratio, 0), 1)
  for (let i = count - 1; i >= 0; i--) {
    if (clamped >= starts[i]) return i
  }
  return -1
}

/** 已播完的最後一句；以實際秒數比較，片頭不算句子，句間空白不重複停上一句。 */
export function completedSentenceAt(ends: readonly number[], seconds: number, duration: number): number {
  if (duration <= 0) return -1
  for (let i = ends.length - 1; i >= 0; i--) {
    if (seconds >= ends[i] * duration) return i
  }
  return -1
}

/** 只計算已對齊的發話區段，排除片頭與句間空白；顯示倒數時才進位。 */
export function shadowWaitSeconds(start: number, end: number, duration: number): number {
  return Math.max(2, (end - start) * duration + 1)
}

/** 時間軸以中速秒數為基準；轉成比例後，乘目前音檔長度即可換算語速。 */
export function timingRatios(timing: { sentenceStarts: number[]; durationSeconds: number } | undefined, count: number): number[] {
  if (!timing || timing.durationSeconds <= 0 || timing.sentenceStarts.length !== count || count === 0) return []
  const starts = timing.sentenceStarts
  if (starts.some((s, i) => !Number.isFinite(s) || s < 0 || s >= timing.durationSeconds || (i > 0 && s <= starts[i - 1]))) return []
  return [...starts.map(s => s / timing.durationSeconds), 1]
}
