"""執行流程的單元測試：假 API＋假的計算引擎，不跑模型。"""
from __future__ import annotations

import logging
import tempfile
import unittest
from datetime import datetime, timedelta, timezone
from pathlib import Path

from englishnews_aligner.api import Client
from englishnews_aligner.result import TimingResult, check
from englishnews_aligner.runner import ALGORITHM_VERSION, FailureLog, run_once, sanitize_ends

from fake_api import TOKEN, FakeAlignerApi, item


def setUpModule():
    # 失敗情境會記錄例外，測試時不要印出來
    logging.disable(logging.CRITICAL)


def tearDownModule():
    logging.disable(logging.NOTSET)


class FakeEngine:
    model_label = "fake-model"

    def __init__(self, results: dict[int, TimingResult] | None = None, fail_for: set[int] = frozenset()):
        self.results = results or {}
        self.fail_for = fail_for
        self.seen_paths: list[Path] = []
        self.calls = 0

    def compute(self, audio_path, sentences, title, max_unmatched_ratio):
        self.calls += 1
        self.seen_paths.append(Path(audio_path))
        assert Path(audio_path).exists(), "計算時暫存音檔要存在"
        count = len(sentences)
        if count in self.fail_for:
            raise RuntimeError("模型壞掉了")
        result = self.results.get(count) or TimingResult(
            starts=[1.0 + i for i in range(count)], ends=[1.8 + i for i in range(count)], unmatched=0,
            duration=30.0, coarse_starts=[], lead_in_end=0.5, token_match_ratio=1.0,
        )
        result.problems = check(result, count, max_unmatched_ratio)
        return result


class RunnerTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.work = Path(self.tmp.name) / "work"

    def tearDown(self):
        self.tmp.cleanup()

    def test_uploads_each_item_and_deletes_temp_audio(self):
        audio = {11: b"mp3-one", 12: b"mp3-two"}
        items = [item(1, 11, audio[11], ["One.", "Two."]), item(2, 12, audio[12], ["One.", "Two.", "Three."], level=3, voice="american")]
        engine = FakeEngine()
        made = []
        with FakeAlignerApi(items, audio) as api:
            summary = run_once(Client(api.url, TOKEN), lambda: made.append(1) or engine, self.work)
        self.assertEqual(summary.uploaded, 2)
        self.assertEqual(len(made), 1, "模型只載入一次")
        self.assertEqual([u["lessonId"] for u in api.uploads], [1, 2])
        upload = api.uploads[1]
        self.assertEqual(upload["voice"], "american")
        self.assertEqual(upload["audioId"], 12)
        self.assertEqual(upload["textHash"], items[1]["textHash"])
        self.assertEqual(upload["level"], 3)
        self.assertEqual(upload["sentenceStarts"], [1.0, 2.0, 3.0])
        self.assertEqual(upload["sentenceEnds"], [1.8, 2.8, 3.8])
        self.assertEqual(upload["model"], "fake-model")
        self.assertEqual(upload["algorithmVersion"], ALGORITHM_VERSION)
        self.assertEqual(upload["unmatchedSentences"], 0)
        self.assertEqual(upload["audioHash"], items[1]["audioHash"])
        for path in engine.seen_paths:
            self.assertFalse(path.exists(), "暫存音檔要刪掉")
        self.assertEqual(list(self.work.iterdir()), [], "暫存資料夾要清空")

    def test_no_pending_does_not_load_models(self):
        with FakeAlignerApi([], {}) as api:
            summary = run_once(Client(api.url, TOKEN), lambda: self.fail("不該載入模型"), self.work)
        self.assertEqual(summary.uploaded, 0)

    def test_failure_is_recorded_skipped_and_retried_later(self):
        audio = {1: b"x", 2: b"y"}
        items = [item(1, 1, audio[1], ["Only one."]), item(2, 2, audio[2], ["One.", "Two."])]
        failures = FailureLog(Path(self.tmp.name) / "failures.json")
        engine = FakeEngine(fail_for={1})
        start = datetime(2026, 12, 14, 7, 0, tzinfo=timezone.utc)
        with FakeAlignerApi(items, audio) as api:
            summary = run_once(Client(api.url, TOKEN), lambda: engine, self.work, failures=failures, now=lambda: start)
            self.assertEqual((summary.uploaded, summary.failed), (1, 1))
            self.assertEqual([u["lessonId"] for u in api.uploads], [2])
            # 不久之後再跑：失敗的那檔延後，不重複卡住
            summary = run_once(Client(api.url, TOKEN), lambda: engine, self.work, failures=failures,
                               now=lambda: start + timedelta(hours=1))
            self.assertEqual(summary.deferred, 1)
            self.assertEqual(engine.calls, 2)
            # 隔天再試
            engine.fail_for = set()
            summary = run_once(Client(api.url, TOKEN), lambda: engine, self.work, failures=failures,
                               now=lambda: start + timedelta(days=1))
            self.assertEqual(summary.uploaded, 1)
        self.assertEqual(failures.data, {})
        self.assertEqual(list(self.work.iterdir()), [])

    def test_low_confidence_is_not_uploaded(self):
        audio = {5: b"mp3"}
        sentences = [f"Sentence {i}." for i in range(10)]
        bad = TimingResult(starts=[float(i) for i in range(10)], ends=[i + 0.5 for i in range(10)], unmatched=4,
                           duration=30.0, coarse_starts=[], lead_in_end=None, token_match_ratio=0.7)
        with FakeAlignerApi([item(1, 5, audio[5], sentences)], audio) as api:
            summary = run_once(Client(api.url, TOKEN), lambda: FakeEngine({10: bad}), self.work)
        self.assertEqual(summary.skipped_low_confidence, 1)
        self.assertEqual(api.uploads, [])
        self.assertIn("未對上 4/10 句", summary.details[0])

    def test_hash_mismatch_skips_without_failure_record(self):
        audio = {5: b"mp3"}
        failures = FailureLog(Path(self.tmp.name) / "failures.json")
        engine = FakeEngine()
        with FakeAlignerApi([item(1, 5, audio[5], ["One."], audio_hash="0" * 64)], audio) as api:
            summary = run_once(Client(api.url, TOKEN), lambda: engine, self.work, failures=failures)
        self.assertEqual((summary.source_changed, summary.failed), (1, 0))
        self.assertIn("雜湊不符", summary.details[0])
        self.assertEqual(engine.calls, 0, "雜湊不符就不計算")
        self.assertEqual(api.uploads, [])
        self.assertEqual(failures.data, {}, "來源變更不記為失敗，下次直接重新取待辦")

    def test_conflict_on_upload_is_source_change(self):
        audio = {5: b"mp3"}
        with FakeAlignerApi([item(1, 5, audio[5], ["One."])], audio, reject_upload=409) as api:
            summary = run_once(Client(api.url, TOKEN), lambda: FakeEngine(), self.work)
        self.assertEqual((summary.source_changed, summary.failed), (1, 0))

    def test_rejected_upload_counts_as_failure(self):
        audio = {5: b"mp3"}
        with FakeAlignerApi([item(1, 5, audio[5], ["One."])], audio, reject_upload=400) as api:
            summary = run_once(Client(api.url, TOKEN), lambda: FakeEngine(), self.work)
        self.assertEqual(summary.failed, 1)
        self.assertIn("上傳被拒", summary.details[0])

    def test_start_beyond_site_duration_is_not_uploaded(self):
        audio = {5: b"mp3"}
        with FakeAlignerApi([item(1, 5, audio[5], ["One.", "Two."], duration=1.5)], audio) as api:
            summary = run_once(Client(api.url, TOKEN), lambda: FakeEngine(), self.work)
        self.assertEqual(summary.skipped_low_confidence, 1)
        self.assertEqual(api.uploads, [])

    def test_wrong_token_fails_fast(self):
        with FakeAlignerApi([], {}) as api, self.assertRaises(Exception) as ctx:
            run_once(Client(api.url, "wrong"), lambda: FakeEngine(), self.work)
        self.assertIn("401", str(ctx.exception))


class SanitizeEndsTests(unittest.TestCase):
    def test_clamps_to_next_start_and_duration(self):
        self.assertEqual(sanitize_ends([1.0, 2.0], [2.1, 9.0], 5.0), [2.0, 5.0])

    def test_invalid_ends_are_dropped(self):
        self.assertIsNone(sanitize_ends([1.0, 2.0], [0.5, 3.0], 5.0))
        self.assertIsNone(sanitize_ends([1.0, 2.0], [1.5], 5.0))


class CheckTests(unittest.TestCase):
    def _result(self, starts, unmatched=0, ratio=1.0, duration=30.0):
        return TimingResult(starts=starts, ends=starts, unmatched=unmatched, duration=duration, coarse_starts=[],
                            lead_in_end=None, token_match_ratio=ratio)

    def test_rules(self):
        self.assertEqual(check(self._result([1.0, 2.0, 3.0]), 3, 0.2), [])
        self.assertEqual(check(self._result([1.0, 2.0, 3.0], unmatched=1), 3, 0.2), [], "至少容許 1 句")
        self.assertTrue(check(self._result([1.0, 2.0, 3.0], unmatched=2), 3, 0.2))
        self.assertTrue(check(self._result([1.0, 1.0, 3.0]), 3, 0.2), "非遞增")
        self.assertTrue(check(self._result([1.0, 2.0, 31.0]), 3, 0.2), "超出長度")
        self.assertTrue(check(self._result([1.0, 2.0, 3.0], ratio=0.4), 3, 0.2), "課文和音檔不一致")


if __name__ == "__main__":
    unittest.main()
