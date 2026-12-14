"""序列對齊與文字正規化的單元測試：只用自製的假字級時間 JSON，不跑模型。"""
from __future__ import annotations

import json
import unittest
from pathlib import Path

from englishnews_aligner.sequence import Word, align_sentences
from englishnews_aligner.textnorm import number_words, tokenize

FIXTURES = Path(__file__).parent / "fixtures"


class TextNormTests(unittest.TestCase):
    def test_numbers_are_spelled_out(self):
        self.assertEqual(number_words(2400), ["two", "thousand", "four", "hundred"])
        self.assertEqual(number_words(35), ["thirty", "five"])
        self.assertEqual(tokenize("More than 2,400 people"), ["more", "than", "two", "thousand", "four", "hundred", "people"])
        self.assertEqual(tokenize("thirty-five"), ["thirty", "five"])
        self.assertEqual(tokenize("35"), ["thirty", "five"])

    def test_symbols_ordinals_and_decimals(self):
        self.assertEqual(tokenize("30%"), ["thirty", "percent"])
        self.assertEqual(tokenize("$5"), ["five", "dollars"])
        self.assertEqual(tokenize("$202 million"), ["two", "hundred", "two", "million", "dollars"])
        self.assertEqual(tokenize("the 21st"), ["the", "twenty", "first"])
        self.assertEqual(tokenize("3.5"), ["three", "point", "five"])
        self.assertEqual(tokenize("the 1990s"), ["the", "one", "thousand", "nine", "hundred", "ninety", "s"])

    def test_site_name_and_apostrophes(self):
        self.assertEqual(tokenize("Breaking News English.com."), ["breaking", "news", "english", "com"])
        self.assertEqual(tokenize("Japan’s nine o'clock"), ["japans", "nine", "oclock"])


class FakeWordsTests(unittest.TestCase):
    """fixtures/fake-words.json：辨識錯字、漏字、多字、數字念法、整句沒辨識到。"""

    def test_cases(self):
        data = json.loads((FIXTURES / "fake-words.json").read_text(encoding="utf-8"))
        for case in data["cases"]:
            with self.subTest(case["name"]):
                words = [Word(w["text"], w["start"], w["end"]) for w in case["words"]]
                result = align_sentences(case["sentences"], words, title=case["title"])
                self.assertEqual(result.unmatched_count, case["expectedUnmatched"])
                for index, (actual, expected) in enumerate(zip(result.starts, case["expectedStarts"])):
                    if expected is None:
                        # 未對上的句子內插在前後句之間
                        self.assertGreater(actual, result.sentences[index - 1].start)
                        self.assertLess(actual, result.sentences[index + 1].start)
                        self.assertFalse(result.sentences[index].matched)
                    else:
                        self.assertAlmostEqual(actual, expected, places=2, msg=f"第 {index + 1} 句")
                starts = result.starts
                self.assertTrue(all(b > a for a, b in zip(starts, starts[1:])), "起點要遞增")


class AlignmentBehaviourTests(unittest.TestCase):
    @staticmethod
    def _words(text: str, start: float = 0.0, step: float = 0.4) -> list[Word]:
        return [Word(w, start + i * step, start + i * step + 0.3) for i, w in enumerate(text.split())]

    def test_lead_in_is_skipped_and_reported(self):
        words = self._words("Cats learn to cook. This is Breaking News English.com. Cats can cook. Dogs cannot.")
        result = align_sentences(["Cats can cook.", "Dogs cannot."], words, title="Cats learn to cook")
        # 片頭是 4＋5 個辨識出的字，第一句從第 10 個字開始
        self.assertAlmostEqual(result.starts[0], 9 * 0.4)
        self.assertAlmostEqual(result.starts[1], 12 * 0.4)
        self.assertAlmostEqual(result.lead_in_end, 8 * 0.4 + 0.3)

    def test_repeated_sentence_text_does_not_confuse_order(self):
        sentences = ["It was a good day.", "It was a good day.", "Then it rained."]
        words = self._words("It was a good day. It was a good day. Then it rained.")
        result = align_sentences(sentences, words)
        self.assertEqual([round(s, 2) for s in result.starts], [0.0, 2.0, 4.0])

    def test_unrelated_audio_gives_low_match_ratio(self):
        words = self._words("completely different words spoken here about nothing in particular at all")
        result = align_sentences(["Cats can cook.", "Dogs cannot swim far."], words)
        self.assertLess(result.token_match_ratio, 0.6)
        self.assertEqual(result.unmatched_count, 2)

    def test_no_words_at_all(self):
        result = align_sentences(["Cats can cook.", "Dogs cannot."], [], duration=10.0)
        self.assertEqual(result.unmatched_count, 2)
        self.assertEqual(len(result.starts), 2)


if __name__ == "__main__":
    unittest.main()
