"""一次執行：取待辦 → 一次一檔下載、計算、上傳 → 刪除暫存音檔。失敗的記錄並跳過，下次再試。"""
from __future__ import annotations

import json
import logging
import shutil
import tempfile
import time
import uuid
from dataclasses import dataclass, field
from datetime import datetime, timedelta, timezone
from pathlib import Path
from typing import Callable, Protocol

from .api import ApiError, Client, PendingItem, SourceChanged

log = logging.getLogger(__name__)

ALGORITHM_VERSION = 1
# 同一個音檔失敗後，多久內不再重試（避免一直卡在同一檔）
RETRY_AFTER = timedelta(hours=12)


class TimingEngine(Protocol):
    model_label: str

    def compute(self, audio_path: Path, sentences: list[str], title: str | None, max_unmatched_ratio: float): ...


@dataclass
class RunSummary:
    uploaded: int = 0
    skipped_low_confidence: int = 0
    failed: int = 0
    deferred: int = 0
    source_changed: int = 0
    details: list[str] = field(default_factory=list)


class FailureLog:
    """記錄失敗的音檔（JSON），下次執行時冷卻一段時間再試。"""

    def __init__(self, path: Path):
        self.path = path
        self.data: dict[str, dict] = {}
        if path.exists():
            try:
                self.data = json.loads(path.read_text(encoding="utf-8"))
            except (OSError, ValueError):
                self.data = {}

    def should_defer(self, key: str, now: datetime) -> bool:
        entry = self.data.get(key)
        if not entry:
            return False
        last = datetime.fromisoformat(entry["lastFailedAt"])
        return now - last < RETRY_AFTER

    def record(self, key: str, reason: str, now: datetime) -> None:
        entry = self.data.get(key, {"count": 0})
        entry.update(count=entry["count"] + 1, lastFailedAt=now.isoformat(), reason=reason[:500])
        self.data[key] = entry
        self.save()

    def clear(self, key: str) -> None:
        if self.data.pop(key, None) is not None:
            self.save()

    def save(self) -> None:
        self.path.parent.mkdir(parents=True, exist_ok=True)
        self.path.write_text(json.dumps(self.data, ensure_ascii=False, indent=2), encoding="utf-8")


def run_once(
    client: Client,
    engine_factory: Callable[[], TimingEngine],
    work_dir: Path,
    limit: int = 50,
    max_unmatched_ratio: float = 0.2,
    failures: FailureLog | None = None,
    now: Callable[[], datetime] = lambda: datetime.now(timezone.utc),
) -> RunSummary:
    summary = RunSummary()
    items = client.pending(limit)
    log.info("待對齊 %d 個音檔", len(items))
    if not items:
        return summary
    engine: TimingEngine | None = None
    work_dir.mkdir(parents=True, exist_ok=True)
    for item in items:
        if failures and failures.should_defer(item.key, now()):
            summary.deferred += 1
            log.info("略過（最近失敗過，稍後再試）：%s", describe(item))
            continue
        if engine is None:
            engine = engine_factory()
        try:
            outcome = process(client, engine, item, work_dir, max_unmatched_ratio)
        except SourceChanged as error:
            # 不記為失敗：下次取待辦就是新的音檔／課文
            summary.source_changed += 1
            log.warning("略過 %s：%s", describe(item), error)
            summary.details.append(f"來源已變更 {describe(item)}：{error}")
            continue
        except Exception as error:  # noqa: BLE001 一檔失敗不影響其他檔
            summary.failed += 1
            reason = str(error)
            log.exception("失敗：%s", describe(item))
            summary.details.append(f"失敗 {describe(item)}：{reason}")
            if failures:
                failures.record(item.key, reason, now())
            continue
        if outcome is None:
            summary.uploaded += 1
            if failures:
                failures.clear(item.key)
        else:
            summary.skipped_low_confidence += 1
            summary.details.append(f"信心不足未上傳 {describe(item)}：{outcome}")
            if failures:
                failures.record(item.key, outcome, now())
    return summary


def sanitize_ends(starts: list[float], ends: list[float], duration: float) -> list[float] | None:
    """終點要大於起點、不超過下一句起點與音檔長度；修不成合法值就不送終點（契約允許 null）。"""
    if len(ends) != len(starts):
        return None
    fixed: list[float] = []
    for i, (start, end) in enumerate(zip(starts, ends)):
        limit = starts[i + 1] if i + 1 < len(starts) else duration
        end = min(end, limit)
        if end <= start:
            return None
        fixed.append(round(end, 3))
    return fixed


def describe(item: PendingItem) -> str:
    return f"課程 {item.lesson_id} Level {item.level} {item.voice}（音檔 {item.audio_id}）"


def process(client: Client, engine: TimingEngine, item: PendingItem, work_dir: Path,
            max_unmatched_ratio: float) -> str | None:
    """處理一個音檔。成功上傳回傳 None，信心不足回傳原因。暫存音檔一律刪除。"""
    temp_dir = Path(tempfile.mkdtemp(prefix="audio-", dir=work_dir))
    try:
        audio_path = temp_dir / f"{uuid.uuid4().hex}.mp3"
        digest = client.download_audio(item.audio_id, audio_path)
        if digest != item.audio_hash:
            raise SourceChanged(f"音檔雜湊不符（待辦 {item.audio_hash}，下載 {digest}）")
        started = time.monotonic()
        result = engine.compute(audio_path, item.sentences, item.title, max_unmatched_ratio)
        elapsed = time.monotonic() - started
        log.info(
            "%s：%d 句，未對上 %d 句，修準 %d 句，用時 %.1f 秒",
            describe(item), len(item.sentences), result.unmatched, result.refined, elapsed,
        )
        problems = list(result.problems)
        if result.starts and result.starts[-1] >= item.duration:
            problems.append(f"最後一句起點 {result.starts[-1]} 秒超出網站記錄的音檔長度 {item.duration} 秒")
        if problems:
            reason = "；".join(problems)
            log.warning("信心不足，不上傳 %s：%s", describe(item), reason)
            return reason
        body = {
            "lessonId": item.lesson_id,
            "level": item.level,
            "voice": item.voice,
            "audioId": item.audio_id,
            "audioHash": item.audio_hash,
            "textHash": item.text_hash,
            "sentenceStarts": result.starts,
            "sentenceEnds": sanitize_ends(result.starts, result.ends, item.duration),
            "model": engine.model_label,
            "algorithmVersion": ALGORITHM_VERSION,
            "unmatchedSentences": result.unmatched,
        }
        try:
            client.upload(body)
        except ApiError as error:
            raise RuntimeError(f"上傳被拒：{error}") from None
        log.info("已上傳 %s", describe(item))
        return None
    finally:
        shutil.rmtree(temp_dir, ignore_errors=True)
