"""整合測試（需要模型）：TTS 自製的「標題＋站名＋幾句」音檔＋假 API，跑完整流程，檢查上傳的起點誤差。

會下載並執行語音模型，所以只在設了 ENGLISHNEWS_ALIGNER_MODELS=1 時才跑（ci.ps1 -Job Aligner）。
可以用 ENGLISHNEWS_ALIGNER_TEST_MODEL 指定 whisper 模型（預設依硬體自動挑選）。
"""
from __future__ import annotations

import json
import logging
import os
import statistics
import tempfile
import unittest
from pathlib import Path

from englishnews_aligner.api import Client
from englishnews_aligner.runner import run_once

from fake_api import TOKEN, FakeAlignerApi, item

FIXTURES = Path(__file__).parent / "fixtures"
MEAN_TARGET = 0.15
MAX_TARGET = 0.4


@unittest.skipUnless(os.environ.get("ENGLISHNEWS_ALIGNER_MODELS") == "1", "需要模型：設 ENGLISHNEWS_ALIGNER_MODELS=1")
class TtsEndToEndTests(unittest.TestCase):
    def test_full_run_against_fake_api(self):
        from englishnews_aligner.engine import Engine
        from englishnews_aligner.hardware import choose_profile, detect

        logging.basicConfig(level=logging.INFO)
        truth = json.loads((FIXTURES / "tts-lesson.json").read_text(encoding="utf-8"))
        audio = (FIXTURES / "tts-lesson.mp3").read_bytes()
        items = [item(7, 70, audio, truth["sentences"], title=truth["title"], duration=truth["duration"])]
        profile = choose_profile(detect())
        if os.environ.get("ENGLISHNEWS_ALIGNER_TEST_MODEL"):
            profile.whisper_model = os.environ["ENGLISHNEWS_ALIGNER_TEST_MODEL"]
        with tempfile.TemporaryDirectory() as tmp, FakeAlignerApi(items, {70: audio}) as api:
            summary = run_once(Client(api.url, TOKEN), lambda: Engine(profile), Path(tmp) / "work")
            self.assertEqual(list((Path(tmp) / "work").iterdir()), [], "暫存音檔要刪掉")
        self.assertEqual(summary.uploaded, 1, summary.details)
        upload = api.uploads[0]
        self.assertEqual(upload["unmatchedSentences"], 0)
        self.assertEqual(len(upload["sentenceStarts"]), len(truth["sentences"]))
        errors = [abs(a - b) for a, b in zip(upload["sentenceStarts"], truth["sentenceStarts"])]
        print(f"{profile.label}：平均誤差 {statistics.fmean(errors):.3f} 秒，最大 {max(errors):.3f} 秒")
        self.assertLessEqual(statistics.fmean(errors), MEAN_TARGET)
        self.assertLessEqual(max(errors), MAX_TARGET)
        # 終點也要大致合理：在起點之後、下一句起點之前（容許 0.3 秒）
        ends = upload["sentenceEnds"]
        starts = upload["sentenceStarts"]
        for i, (s, e) in enumerate(zip(starts, ends)):
            self.assertGreater(e, s)
            if i + 1 < len(starts):
                self.assertLessEqual(e, starts[i + 1] + 0.3)


if __name__ == "__main__":
    unittest.main()
