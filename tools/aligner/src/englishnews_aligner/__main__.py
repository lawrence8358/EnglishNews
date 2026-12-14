"""命令列：python -m englishnews_aligner <指令>

  run        取待辦、對齊、上傳（排程執行的就是這個）
  detect     顯示硬體偵測結果與會用的模型組合
  configure  設定網站網址與權杖（權杖以 DPAPI 加密存在使用者設定檔）
  prefetch   先下載並載入模型（設定腳本會執行一次）
  align      對一個本機音檔算時間軸並印出（除錯用，不上傳）
"""
from __future__ import annotations

import argparse
import getpass
import json
import logging
import os
import sys
from logging.handlers import TimedRotatingFileHandler
from pathlib import Path

from . import config
from .hardware import Profile, choose_profile, detect

LOG_KEEP_DAYS = 30


def setup_logging(verbose: bool = False) -> Path:
    log_dir = config.home_dir() / "logs"
    log_dir.mkdir(parents=True, exist_ok=True)
    log_file = log_dir / "aligner.log"
    root = logging.getLogger()
    root.setLevel(logging.DEBUG if verbose else logging.INFO)
    formatter = logging.Formatter("%(asctime)s %(levelname)s %(message)s", "%Y-%m-%d %H:%M:%S")
    file_handler = TimedRotatingFileHandler(log_file, when="midnight", backupCount=LOG_KEEP_DAYS, encoding="utf-8")
    file_handler.setFormatter(formatter)
    root.addHandler(file_handler)
    console = logging.StreamHandler(sys.stdout)
    console.setFormatter(formatter)
    root.addHandler(console)
    for noisy in ("httpx", "httpx2", "huggingface_hub", "urllib3", "faster_whisper", "filelock"):
        logging.getLogger(noisy).setLevel(logging.WARNING)
    return log_file


class SingleInstance:
    """同時只允許一個實例：鎖住使用者目錄下的鎖定檔。"""

    def __init__(self, path: Path):
        self.path = path
        self.handle = None

    def __enter__(self) -> bool:
        self.handle = open(self.path, "a+b")  # noqa: SIM115
        try:
            if sys.platform == "win32":
                import msvcrt  # noqa: PLC0415

                self.handle.seek(0)
                msvcrt.locking(self.handle.fileno(), msvcrt.LK_NBLCK, 1)
            else:
                import fcntl  # noqa: PLC0415

                fcntl.flock(self.handle, fcntl.LOCK_EX | fcntl.LOCK_NB)
        except OSError:
            self.handle.close()
            self.handle = None
            return False
        return True

    def __exit__(self, *exc) -> None:
        if self.handle:
            self.handle.close()


def resolve_profile(model: str) -> Profile:
    hw = detect()
    profile = choose_profile(hw)
    if model and model != "auto":
        profile.whisper_model = model
    return profile


def cmd_detect(args: argparse.Namespace) -> int:
    hw = detect()
    profile = resolve_profile(args.model)
    print(json.dumps({"hardware": hw.to_dict(), "profile": profile.__dict__, "label": profile.label},
                     ensure_ascii=False, indent=2))
    return 0


def cmd_configure(args: argparse.Namespace) -> int:
    site = args.site or input("網站網址（例如 https://english.example.com）：").strip()
    token = os.environ.get("ENGLISHNEWS_ALIGNER_NEW_TOKEN") or getpass.getpass("對齊工具權杖（輸入時不會顯示）：").strip()
    if not site or not token:
        print("網址與權杖都必須填寫")
        return 2
    path = config.save(site, token, args.model)
    print(f"已儲存設定：{path}")
    return 0


def cmd_run(args: argparse.Namespace) -> int:
    log_file = setup_logging(args.verbose)
    log = logging.getLogger("englishnews_aligner")
    home = config.home_dir()
    with SingleInstance(home / "aligner.lock") as acquired:
        if not acquired:
            log.info("已經有另一個對齊工具在執行，這次不執行")
            return 0
        try:
            settings = config.load()
        except SystemExit as error:
            log.error("%s", error)
            return 2
        from .api import Client  # noqa: PLC0415
        from .runner import FailureLog, run_once  # noqa: PLC0415

        log.info("開始：網站 %s，記錄檔 %s", settings.site_url, log_file)

        def factory():
            from .engine import Engine  # noqa: PLC0415

            profile = resolve_profile(args.model or settings.model)
            log.info("硬體：%s；使用 %s", detect().to_dict(), profile.label)
            return Engine(profile)

        try:
            summary = run_once(
                Client(settings.site_url, settings.token),
                factory,
                home / "tmp",
                limit=args.limit or settings.limit,
                max_unmatched_ratio=settings.max_unmatched_ratio,
                failures=FailureLog(home / "failures.json"),
            )
        except Exception:
            log.exception("執行失敗")
            return 1
        log.info(
            "完成：上傳 %d、信心不足 %d、失敗 %d、延後重試 %d",
            summary.uploaded, summary.skipped_low_confidence, summary.failed, summary.deferred,
        )
        return 1 if summary.failed else 0


def cmd_prefetch(args: argparse.Namespace) -> int:
    """先下載並載入一次模型（設定腳本用），之後排程執行就不用再等下載。"""
    setup_logging(args.verbose)
    from .engine import Engine  # noqa: PLC0415

    profile = resolve_profile(args.model)
    logging.getLogger("englishnews_aligner").info("硬體：%s；下載並載入 %s", detect().to_dict(), profile.label)
    Engine(profile)
    print(f"模型已就緒：{profile.label}")
    return 0


def cmd_align(args: argparse.Namespace) -> int:
    setup_logging(args.verbose)
    from .engine import Engine  # noqa: PLC0415

    data = json.loads(Path(args.text).read_text(encoding="utf-8"))
    engine = Engine(resolve_profile(args.model))
    result = engine.compute(Path(args.audio), data["sentences"], data.get("title"))
    print(json.dumps({
        "model": engine.model_label,
        "sentenceStarts": result.starts,
        "sentenceEnds": result.ends,
        "unmatched": result.unmatched,
        "problems": result.problems,
    }, ensure_ascii=False, indent=2))
    return 0


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(prog="englishnews_aligner", description="EnglishNews 逐句時間軸對齊工具")
    sub = parser.add_subparsers(dest="command", required=True)
    p = sub.add_parser("run", help="取待辦、對齊、上傳")
    p.add_argument("--limit", type=int)
    p.add_argument("--model", help="覆寫語音辨識模型（預設依硬體自動挑選）")
    p.add_argument("--verbose", action="store_true")
    p.set_defaults(func=cmd_run)
    p = sub.add_parser("detect", help="顯示硬體與模型組合")
    p.add_argument("--model", default="auto")
    p.set_defaults(func=cmd_detect)
    p = sub.add_parser("configure", help="設定網站網址與權杖")
    p.add_argument("--site")
    p.add_argument("--model")
    p.set_defaults(func=cmd_configure)
    p = sub.add_parser("prefetch", help="先下載模型")
    p.add_argument("--model", default="auto")
    p.add_argument("--verbose", action="store_true")
    p.set_defaults(func=cmd_prefetch)
    p = sub.add_parser("align", help="對本機音檔算時間軸（不上傳）")
    p.add_argument("audio")
    p.add_argument("text", help="JSON：{title, sentences}")
    p.add_argument("--model", default="auto")
    p.add_argument("--verbose", action="store_true")
    p.set_defaults(func=cmd_align)
    args = parser.parse_args(argv)
    return args.func(args)


if __name__ == "__main__":
    sys.exit(main())
