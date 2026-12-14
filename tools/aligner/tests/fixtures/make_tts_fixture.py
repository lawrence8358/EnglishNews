"""用 Windows 內建語音（SAPI）合成「標題＋站名＋幾句」的假課程音檔，並記下每句的實際起點。

課文是自行撰寫的虛構內容，不含原站任何內容。每個單位（標題、站名、每一句）分別合成，
去掉前後靜音後依指定停頓串接，所以每句起點是精確已知的。輸出：

- <name>.mp3：串接後的音檔（ffmpeg 轉成 MP3，和網站提供的格式一樣）
- <name>.json：標題、句子、每句起訖秒數

用法（只在 Windows 上產生；產物已提交，測試不需要重跑）：
    python make_tts_fixture.py [輸出資料夾]
    python make_tts_fixture.py 輸出資料夾 --text lesson.json --name 檔名   # 自訂 {title, sentences}（端到端測試用）
"""
from __future__ import annotations

import array
import json
import subprocess
import tempfile
import wave
from pathlib import Path

RATE = 16000

TITLE = "Lantern makers light up a floating market"
SITE = "This is Breaking News English dot com."
SENTENCES = [
    "A floating market in the town of Willowmere opened its doors on Saturday.",
    "More than 2,400 people arrived by boat to see the lanterns.",
    "The market was started by Orla Pembury, a retired ferry captain.",
    "She said: \"Every lantern tells a story about the river.\"",
    "Children painted 35 paper fish and hung them over the water.",
    "A brass band played until 9 o'clock in the evening.",
    "Some visitors said the market should open every month.",
    "The town council will decide next week.",
]
# 片頭與各句之後的停頓（秒），刻意不平均
PAUSES = [0.9, 1.1, 0.45, 0.8, 0.35, 1.3, 0.6, 0.5, 0.95, 0.4]


def synthesize(text: str, path: Path, rate: int = 0) -> None:
    script = (
        "Add-Type -AssemblyName System.Speech;"
        "$s = New-Object System.Speech.Synthesis.SpeechSynthesizer;"
        "$s.SelectVoice('Microsoft Zira Desktop');"
        f"$s.Rate = {rate};"
        "$f = New-Object System.Speech.AudioFormat.SpeechAudioFormatInfo(16000, "
        "[System.Speech.AudioFormat.AudioBitsPerSample]::Sixteen, [System.Speech.AudioFormat.AudioChannel]::Mono);"
        f"$s.SetOutputToWaveFile('{path}', $f);"
        f"$s.Speak([Console]::In.ReadToEnd());"
        "$s.Dispose()"
    )
    subprocess.run(["powershell", "-NoProfile", "-Command", script], input=text, text=True, check=True)


def read_samples(path: Path) -> array.array:
    with wave.open(str(path), "rb") as wav:
        assert wav.getframerate() == RATE and wav.getsampwidth() == 2 and wav.getnchannels() == 1
        data = array.array("h")
        data.frombytes(wav.readframes(wav.getnframes()))
        return data


def trim(samples: array.array, threshold: int = 300) -> array.array:
    """去掉前後低於門檻的靜音；以 5 毫秒為單位找第一個與最後一個有聲音的位置。"""
    hop = RATE // 200
    loud = [i for i in range(0, len(samples), hop) if max(map(abs, samples[i:i + hop]), default=0) > threshold]
    if not loud:
        return samples
    return samples[loud[0]:min(loud[-1] + hop, len(samples))]


def build(out_dir: Path, name: str = "tts-lesson", title: str = TITLE, sentences: list[str] | None = None) -> None:
    out_dir.mkdir(parents=True, exist_ok=True)
    sentences = sentences or SENTENCES
    units = [title, SITE, *sentences]
    audio = array.array("h", [0] * int(0.4 * RATE))  # 開頭 0.4 秒靜音
    starts: list[float] = []
    ends: list[float] = []
    with tempfile.TemporaryDirectory() as tmp:
        for index, text in enumerate(units):
            piece_path = Path(tmp) / f"{index}.wav"
            synthesize(text, piece_path)
            piece = trim(read_samples(piece_path))
            starts.append(len(audio) / RATE)
            audio.extend(piece)
            ends.append(len(audio) / RATE)
            audio.extend([0] * int(PAUSES[index % len(PAUSES)] * RATE))
        wav_path = Path(tmp) / "all.wav"
        with wave.open(str(wav_path), "wb") as wav:
            wav.setnchannels(1)
            wav.setsampwidth(2)
            wav.setframerate(RATE)
            wav.writeframes(audio.tobytes())
        subprocess.run(
            ["ffmpeg", "-y", "-loglevel", "error", "-i", str(wav_path), "-ac", "1", "-ar", "22050",
             "-b:a", "48k", str(out_dir / f"{name}.mp3")],
            check=True,
        )
    truth = {
        "title": title,
        "sentences": sentences,
        "duration": round(len(audio) / RATE, 3),
        "leadInEnd": round(ends[1], 3),
        "sentenceStarts": [round(s, 3) for s in starts[2:]],
        "sentenceEnds": [round(e, 3) for e in ends[2:]],
    }
    (out_dir / f"{name}.json").write_text(json.dumps(truth, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")


if __name__ == "__main__":
    import argparse

    parser = argparse.ArgumentParser()
    parser.add_argument("out", nargs="?", default=str(Path(__file__).parent))
    parser.add_argument("--text", help="JSON：{title, sentences}")
    parser.add_argument("--name", default="tts-lesson")
    args = parser.parse_args()
    if args.text:
        data = json.loads(Path(args.text).read_text(encoding="utf-8"))
        build(Path(args.out), args.name, data["title"], data["sentences"])
    else:
        build(Path(args.out), args.name)
