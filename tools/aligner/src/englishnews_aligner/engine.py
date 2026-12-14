"""跑模型：faster-whisper 轉錄取得字級時間，序列對齊到課文，再用 wav2vec2 CTC forced alignment 把每句起訖修準。"""
from __future__ import annotations

import logging
import os
from pathlib import Path

import numpy as np

from .config import home_dir
from .ctc import forced_align
from .hardware import Profile
from .result import TimingResult, check
from .sequence import LEAD_IN_SITE, AlignmentResult, Word, align_sentences
from .textnorm import raw_words, tokens_of_word

log = logging.getLogger(__name__)

SAMPLE_RATE = 16000
# 逐句時間窗對齊（global 對不上時的備案）：修準後和序列對齊的起點差太多時，不採用修準結果
MAX_REFINE_SHIFT = 3.0


def model_cache_dir() -> Path:
    path = home_dir() / "models"
    path.mkdir(parents=True, exist_ok=True)
    return path


def decode_audio(path: str | Path) -> np.ndarray:
    from faster_whisper import decode_audio as fw_decode  # noqa: PLC0415

    return fw_decode(str(path), sampling_rate=SAMPLE_RATE)


class Engine:
    """一組載入好的模型；一次載入，處理多個音檔。"""

    def __init__(self, profile: Profile):
        self.profile = profile
        self.model_label = profile.label
        cache = model_cache_dir()
        os.environ.setdefault("HF_HOME", str(cache / "huggingface"))
        os.environ.setdefault("HF_HUB_DISABLE_SYMLINKS_WARNING", "1")
        from faster_whisper import WhisperModel  # noqa: PLC0415

        log.info("載入語音辨識模型 %s（%s／%s）", profile.whisper_model, profile.device, profile.compute_type)
        self.whisper = WhisperModel(
            profile.whisper_model,
            device=profile.device,
            compute_type=profile.compute_type,
            download_root=str(cache / "whisper"),
        )
        self.aligner = None
        if profile.align_model:
            import torch  # noqa: PLC0415
            from transformers import Wav2Vec2ForCTC, Wav2Vec2Processor  # noqa: PLC0415

            log.info("載入對齊模型 %s", profile.align_model)
            self.torch = torch
            self.align_device = "cuda" if profile.device == "cuda" and torch.cuda.is_available() else "cpu"
            self.processor = Wav2Vec2Processor.from_pretrained(profile.align_model, cache_dir=str(cache / "huggingface"))
            self.aligner = (
                Wav2Vec2ForCTC.from_pretrained(profile.align_model, cache_dir=str(cache / "huggingface"))
                .to(self.align_device)
                .eval()
            )
            vocab = self.processor.tokenizer.get_vocab()
            self.vocab = {k.lower(): v for k, v in vocab.items()}
            self.blank = self.processor.tokenizer.pad_token_id
            self.delimiter = vocab.get("|")

    # ---- 轉錄 ----
    def transcribe(self, audio: np.ndarray) -> list[Word]:
        # 不給 initial_prompt：實測把標題放進提示，whisper 會略過不轉錄片頭的標題與站名
        segments, _ = self.whisper.transcribe(
            audio,
            language="en",
            beam_size=self.profile.beam_size,
            word_timestamps=True,
            condition_on_previous_text=False,
            vad_filter=False,
        )
        words: list[Word] = []
        for segment in segments:
            for w in segment.words or []:
                text = w.word.strip()
                if text:
                    words.append(Word(text, float(w.start), float(w.end)))
        return words

    # ---- CTC 對齊 ----
    def emissions(self, audio: np.ndarray) -> np.ndarray:
        """整段音檔每 20 毫秒一個音框的 log 機率；分段計算，前後各留 2 秒重疊。"""
        torch = self.torch
        chunk, pad = 30 * SAMPLE_RATE, 2 * SAMPLE_RATE
        stride = 320
        outputs: list[np.ndarray] = []
        total_frames = len(audio) // stride
        for begin in range(0, len(audio), chunk):
            lo = max(0, begin - pad)
            hi = min(len(audio), begin + chunk + pad)
            piece = audio[lo:hi]
            inputs = self.processor(piece, sampling_rate=SAMPLE_RATE, return_tensors="pt").input_values.to(self.align_device)
            with torch.inference_mode():
                logits = self.aligner(inputs).logits[0]
            lp = torch.log_softmax(logits.float(), dim=-1).cpu().numpy()
            skip = (begin - lo) // stride
            keep = min(chunk, len(audio) - begin) // stride
            outputs.append(lp[skip:skip + keep])
        out = np.concatenate(outputs)[:total_frames]
        return out

    def _chars(self, text_words: list[str]) -> tuple[list[int], list[int]]:
        """字串轉成對齊模型的符號；回傳符號與每個符號屬於第幾個字。"""
        ids: list[int] = []
        owner: list[int] = []
        for index, raw in enumerate(text_words):
            letters = "".join(tokens_of_word(raw)) if raw else ""
            letters = "".join(ch for ch in letters if ch in self.vocab)
            if not letters:
                continue
            if ids and self.delimiter is not None:
                ids.append(self.delimiter)
                owner.append(-1)
            for ch in letters:
                ids.append(self.vocab[ch])
                owner.append(index)
        return ids, owner

    def align_global(self, emissions: np.ndarray, sentences: list[str], title: str | None
                     ) -> tuple[list[float], list[float], list[float]] | None:
        """整段已知文字（片頭＋全部句子）一次對整個音檔做 forced alignment。

        回傳每句起點、終點與信心（該句字母所在音框的平均 log 機率）；對不上時回傳 None。
        """
        frame = 320 / SAMPLE_RATE
        units = [u for u in (title, LEAD_IN_SITE) if u]
        lead = len(units)
        units += sentences
        words: list[str] = []
        word_unit: list[int] = []
        for index, unit in enumerate(units):
            for raw in raw_words(unit):
                words.append(raw)
                word_unit.append(index)
        ids, owner = self._chars(words)
        if len(ids) * 2 + 1 > len(emissions):
            return None
        spans = forced_align(emissions, ids, blank=self.blank)
        if spans is None:
            return None
        starts: list[float] = []
        ends: list[float] = []
        scores: list[float] = []
        for index in range(lead, len(units)):
            chars = [k for k, o in enumerate(owner) if o >= 0 and word_unit[o] == index]
            if not chars:
                return None
            starts.append(spans[chars[0]][0] * frame)
            ends.append((spans[chars[-1]][1] + 1) * frame)
            scores.append(float(np.mean([emissions[spans[k][0], ids[k]] for k in chars])))
        return starts, ends, scores

    def refine(self, audio: np.ndarray, emissions: np.ndarray, coarse: AlignmentResult, sentences: list[str],
               title: str | None) -> tuple[list[float], list[float], int]:
        """逐句在起點附近的時間窗內做 forced alignment，修準起訖。前後各帶兩個字當緩衝。"""
        frame = 320 / SAMPLE_RATE
        duration = len(audio) / SAMPLE_RATE
        units_before = [u for u in (title, LEAD_IN_SITE) if u]
        starts = list(coarse.starts)
        ends = list(coarse.ends)
        refined = 0
        for i, sentence in enumerate(sentences):
            timing = coarse.sentences[i]
            prev_text = sentences[i - 1] if i > 0 else (units_before[-1] if units_before else "")
            prev_end = coarse.sentences[i - 1].end if i > 0 else (coarse.lead_in_end or max(0.0, timing.start - 1.0))
            next_start = coarse.sentences[i + 1].start if i + 1 < len(sentences) else duration
            before = raw_words(prev_text)[-2:]
            after = raw_words(sentences[i + 1])[:2] if i + 1 < len(sentences) else []
            win_start = max(0.0, min(prev_end, timing.start) - 1.0)
            win_end = min(duration, max(next_start, timing.end) + (1.0 if after else 0.5))
            words = before + raw_words(sentence) + after
            target_from = len(before)
            target_to = len(before) + len(raw_words(sentence))
            ids, owner = self._chars(words)
            lo, hi = int(win_start / frame), min(len(emissions), int(win_end / frame) + 1)
            if hi - lo < len(ids) + 2:
                continue
            spans = forced_align(emissions[lo:hi], ids, blank=self.blank)
            if spans is None:
                continue
            target = [k for k, o in enumerate(owner) if target_from <= o < target_to]
            if not target:
                continue
            new_start = (lo + spans[target[0]][0]) * frame
            new_end = (lo + spans[target[-1]][1] + 1) * frame
            if abs(new_start - timing.start) > MAX_REFINE_SHIFT and timing.matched:
                log.debug("第 %d 句修準位移 %.2f 秒過大，保留序列對齊結果", i + 1, new_start - timing.start)
                continue
            starts[i], ends[i] = new_start, new_end
            refined += 1
        return starts, ends, refined

    # ---- 起點吸附到出聲處 ----
    @staticmethod
    def snap_to_onsets(audio: np.ndarray, starts: list[float], ends: list[float],
                       max_back: float = 0.7, min_silence: float = 0.1) -> list[float]:
        """CTC 的第一個字母常比實際出聲晚 0.1–0.2 秒：從 CTC 起點往回找，直到遇到至少 min_silence 的靜音，
        起點改成靜音後第一個出聲的音框。往回 max_back 秒（0.7）都沒有停頓（和上一句連著念）就不動。"""
        hop = SAMPLE_RATE // 100
        frames = len(audio) // hop
        if frames == 0:
            return list(starts)
        power = (audio[: frames * hop].reshape(frames, hop) ** 2).mean(axis=1)
        db = 10 * np.log10(power + 1e-12)
        loud = db >= np.percentile(db, 10) + 12
        need = max(1, int(min_silence * 100))
        out: list[float] = []
        for i, start in enumerate(starts):
            f = min(int(start * 100), frames - 1)
            floor = int((ends[i - 1] if i > 0 else 0.0) * 100)  # 不早於上一句的終點
            earliest = f if loud[f] else None
            silent = 0
            k = f
            found_pause = False
            while k > max(floor, f - int(max_back * 100)):
                k -= 1
                if loud[k]:
                    earliest, silent = k, 0
                else:
                    silent += 1
                    if silent >= need:
                        found_pause = True
                        break
            new = start
            if found_pause and earliest is not None:
                new = earliest / 100
            if out and new <= out[-1]:
                new = start
            out.append(round(new, 3))
        return out

    # ---- 整個流程 ----
    def compute(self, audio_path: str | Path, sentences: list[str], title: str | None,
                max_unmatched_ratio: float = 0.2) -> TimingResult:
        audio = decode_audio(audio_path)
        duration = len(audio) / SAMPLE_RATE
        words = self.transcribe(audio)
        coarse = align_sentences(sentences, words, title=title, duration=duration)
        starts, ends, refined = coarse.starts, coarse.ends, 0
        scores: list[float] = []
        if self.aligner is not None and sentences:
            emissions = self.emissions(audio)
            aligned = self.align_global(emissions, sentences, title) if self.profile.refine == "global" else None
            if aligned is not None:
                starts, ends, scores = aligned
                refined = len(starts)
                if self.profile.snap:
                    starts = self.snap_to_onsets(audio, starts, ends)
            else:
                starts, ends, refined = self.refine(audio, emissions, coarse, sentences, title)
        result = TimingResult(
            starts=[round(s, 3) for s in starts],
            ends=[round(e, 3) for e in ends],
            unmatched=coarse.unmatched_count,
            duration=duration,
            coarse_starts=[round(s, 3) for s in coarse.starts],
            lead_in_end=coarse.lead_in_end,
            token_match_ratio=coarse.token_match_ratio,
            refined=refined,
            ctc_scores=[round(x, 2) for x in scores],
        )
        result.problems = check(result, len(sentences), max_unmatched_ratio)
        return result
