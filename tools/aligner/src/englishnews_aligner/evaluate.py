"""比較各模型組合的每句起點誤差。

用法：python -m englishnews_aligner.evaluate <manifest.json> [--out result.json]

manifest：[{"name", "audio", "title", "sentences", "truthStarts"(可選)}]
- 有 truthStarts（例如 TTS 自製音檔）就以它為準；
- 沒有（原站音檔）就以「聲學起點」為基準：先取所有「有 CTC 修準」組合的中位數，
  再找它前後 0.6 秒內「靜音至少 0.2 秒後開始出聲」的位置（10 毫秒音框能量）；
  找不到明顯停頓的句子退回多模型中位數，並在報告裡計數。

只輸出數字，不輸出課文。評估用的原站音檔只能在本機暫存，用完刪掉。
"""
from __future__ import annotations

import argparse
import gc
import json
import statistics
import time
from pathlib import Path

from .hardware import ALIGN_BASE, ALIGN_LARGE, Profile

DEFAULT_PROFILES = [
    Profile("large-v3", "cuda", "float16", None),
    Profile("large-v3", "cuda", "float16", ALIGN_LARGE, refine="window"),
    Profile("large-v3", "cuda", "float16", ALIGN_LARGE, snap=False),
    Profile("large-v3", "cuda", "float16", ALIGN_BASE, snap=False),
    Profile("large-v3", "cuda", "float16", ALIGN_BASE),
    Profile("large-v3", "cuda", "float16", ALIGN_LARGE),
    Profile("large-v3-turbo", "cuda", "float16", ALIGN_LARGE),
    Profile("medium.en", "cuda", "float16", ALIGN_LARGE),
    Profile("small.en", "cuda", "float16", ALIGN_BASE),
    Profile("small.en", "cpu", "int8", ALIGN_BASE),
    Profile("large-v3-turbo", "cpu", "int8", ALIGN_LARGE),
]


def errors(starts: list[float], reference: list[float]) -> dict:
    diffs = [abs(a - b) for a, b in zip(starts, reference)]
    return {"mean": round(statistics.fmean(diffs), 3), "max": round(max(diffs), 3),
            "bias": round(statistics.fmean(a - b for a, b in zip(starts, reference)), 3)}


def acoustic_onsets(audio_path: str, candidates: list[float], search: float = 0.6, min_silence: float = 0.2
                    ) -> list[float | None]:
    """每個候選起點附近「靜音後開始出聲」的時間；找不到回傳 None。"""
    import numpy as np  # noqa: PLC0415

    from .engine import SAMPLE_RATE, decode_audio  # noqa: PLC0415

    audio = decode_audio(audio_path)
    hop = SAMPLE_RATE // 100
    frames = len(audio) // hop
    power = (audio[: frames * hop].reshape(frames, hop) ** 2).mean(axis=1)
    db = 10 * np.log10(power + 1e-12)
    threshold = np.percentile(db, 10) + 12
    loud = db >= threshold
    need = int(min_silence * 100)
    onsets = [i for i in range(need, frames) if loud[i] and not loud[i - need:i].any()]
    out: list[float | None] = []
    for c in candidates:
        near = [i / 100 for i in onsets if abs(i / 100 - c) <= search]
        out.append(min(near, key=lambda t: abs(t - c)) if near else None)
    return out


def vad_onsets(audio_path: str, candidates: list[float], search: float = 0.6) -> list[float | None]:
    """第二種基準（模型）：Silero VAD（faster-whisper 內附）切出的語音段起點，取候選附近最近的一個。"""
    from faster_whisper.vad import VadOptions, get_speech_timestamps  # noqa: PLC0415

    from .engine import SAMPLE_RATE, decode_audio  # noqa: PLC0415

    audio = decode_audio(audio_path)
    options = VadOptions(threshold=0.5, min_silence_duration_ms=150, speech_pad_ms=0)
    segments = [seg["start"] / SAMPLE_RATE for seg in get_speech_timestamps(audio, options)]
    out: list[float | None] = []
    for c in candidates:
        near = [t for t in segments if abs(t - c) <= search]
        out.append(min(near, key=lambda t: abs(t - c)) if near else None)
    return out


def _errors_partial(starts: list[float], reference: list[float | None]) -> dict:
    pairs = [(a, b) for a, b in zip(starts, reference) if b is not None]
    if not pairs:
        return {"mean": None, "max": None, "bias": None, "n": 0}
    out = errors([a for a, _ in pairs], [b for _, b in pairs])
    out["n"] = len(pairs)
    return out


def run(manifest: list[dict], profiles: list[Profile]) -> dict:
    from .engine import Engine  # noqa: PLC0415

    outputs: dict[str, dict[str, dict]] = {}
    for profile in profiles:
        label = f"{profile.label}@{profile.device}"
        try:
            engine = Engine(profile)
        except Exception as error:  # noqa: BLE001
            print(f"略過 {label}：{error}")
            continue
        for sample in manifest:
            started = time.monotonic()
            result = engine.compute(sample["audio"], sample["sentences"], sample.get("title"))
            elapsed = time.monotonic() - started
            outputs.setdefault(sample["name"], {})[label] = {
                "starts": result.starts, "coarse": result.coarse_starts, "unmatched": result.unmatched,
                "seconds": round(elapsed, 2), "duration": round(result.duration, 1), "refined": profile.align_model is not None,
            }
            print(f"{label} {sample['name']}：{elapsed:.1f} 秒，未對上 {result.unmatched}")
        del engine
        gc.collect()
        try:
            import torch  # noqa: PLC0415

            torch.cuda.empty_cache()
        except ImportError:
            pass

    report: dict[str, dict] = {}
    for sample in manifest:
        runs = outputs.get(sample["name"], {})
        if sample.get("truthStarts"):
            reference = sample["truthStarts"]
            basis = "truth"
        else:
            refined = [r["starts"] for r in runs.values() if r["refined"]]
            median = [statistics.median(col) for col in zip(*refined)]
            onsets = acoustic_onsets(sample["audio"], median)
            reference = [o if o is not None else m for o, m in zip(onsets, median)]
            basis = f"acoustic {sum(o is not None for o in onsets)}/{len(onsets)}, else median-of-{len(refined)}"
        vad = vad_onsets(sample["audio"], reference)
        rows = {}
        for label, r in runs.items():
            rows[label] = {**errors(r["starts"], reference), "unmatched": r["unmatched"],
                           "rtf": round(r["seconds"] / r["duration"], 3),
                           "vad": _errors_partial(r["starts"], vad)}
            if r["refined"]:
                rows[label + " (未修準)"] = {**errors(r["coarse"], reference), "unmatched": r["unmatched"], "rtf": None,
                                             "vad": _errors_partial(r["coarse"], vad)}
        report[sample["name"]] = {"vadBasis": f"vad {sum(v is not None for v in vad)}/{len(vad)}",
                                  "vadVsReference": _errors_partial(reference, vad), "basis": basis, "sentences": len(reference), "duration": next(iter(runs.values()))["duration"] if runs else None, "rows": rows}
    return report


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("manifest")
    parser.add_argument("--out")
    parser.add_argument("--profiles", help="逗號分隔的 whisper 模型@對齊(none/base/large)@裝置，例如 large-v3@large@cuda")
    args = parser.parse_args()
    manifest = json.loads(Path(args.manifest).read_text(encoding="utf-8"))
    profiles = DEFAULT_PROFILES
    if args.profiles:
        aligns = {"none": None, "base": ALIGN_BASE, "large": ALIGN_LARGE}
        profiles = []
        for spec in args.profiles.split(","):
            model, align, device = spec.split("@")
            profiles.append(Profile(model, device, "float16" if device == "cuda" else "int8", aligns[align]))
    report = run(manifest, profiles)
    text = json.dumps(report, ensure_ascii=False, indent=1)
    if args.out:
        Path(args.out).write_text(text, encoding="utf-8")
    for name, sample in report.items():
        print(f"\n## {name}（基準 {sample['basis']}，{sample['sentences']} 句，{sample['duration']} 秒；{sample['vadBasis']}，VAD 對基準 {sample['vadVsReference']}）")
        for label, row in sample["rows"].items():
            v = row["vad"]
            vad_text = f"VAD 平均 {v['mean']:.3f} 最大 {v['max']:.3f}" if v["n"] else "VAD -"
            print(f"  {label:58s} 平均 {row['mean']:.3f}  最大 {row['max']:.3f}  偏差 {row['bias']:+.3f}  {vad_text}  未對上 {row['unmatched']}  RTF {row['rtf']}")


if __name__ == "__main__":
    main()
