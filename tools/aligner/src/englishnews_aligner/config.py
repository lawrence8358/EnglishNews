"""使用者設定與資料夾：網址、權杖放在使用者設定檔，不進 repo。

- 設定檔：%APPDATA%\\EnglishNewsAligner\\config.json（其他系統：~/.config/englishnews-aligner/config.json）
- 工作資料（記錄檔、暫存音檔、模型快取、失敗紀錄）：%LOCALAPPDATA%\\EnglishNewsAligner
- 權杖在 Windows 上以 DPAPI 加密（只有同一個使用者帳號解得開），存成 tokenProtected；
  也可以用環境變數 ENGLISHNEWS_ALIGNER_TOKEN 覆寫（測試用）。
"""
from __future__ import annotations

import base64
import ctypes
import json
import os
import sys
from dataclasses import dataclass
from pathlib import Path


def config_path() -> Path:
    override = os.environ.get("ENGLISHNEWS_ALIGNER_CONFIG")
    if override:
        return Path(override)
    if sys.platform == "win32":
        return Path(os.environ["APPDATA"]) / "EnglishNewsAligner" / "config.json"
    return Path.home() / ".config" / "englishnews-aligner" / "config.json"


def home_dir() -> Path:
    override = os.environ.get("ENGLISHNEWS_ALIGNER_HOME")
    if override:
        path = Path(override)
    elif sys.platform == "win32":
        path = Path(os.environ["LOCALAPPDATA"]) / "EnglishNewsAligner"
    else:
        path = Path.home() / ".local" / "share" / "englishnews-aligner"
    path.mkdir(parents=True, exist_ok=True)
    return path


@dataclass
class Settings:
    site_url: str
    token: str
    # auto：依硬體挑選；也可以指定 large-v3、large-v3-turbo、medium.en…
    model: str = "auto"
    # 一次最多處理幾個音檔
    limit: int = 50
    # 未對上句數超過句數的這個比例就不上傳
    max_unmatched_ratio: float = 0.2


class _Blob(ctypes.Structure):
    _fields_ = [("cbData", ctypes.c_ulong), ("pbData", ctypes.POINTER(ctypes.c_char))]


def _dpapi(data: bytes, protect: bool) -> bytes:
    crypt32 = ctypes.windll.crypt32
    kernel32 = ctypes.windll.kernel32
    buffer = ctypes.create_string_buffer(data, len(data))
    blob_in = _Blob(len(data), buffer)
    blob_out = _Blob()
    fn = crypt32.CryptProtectData if protect else crypt32.CryptUnprotectData
    if not fn(ctypes.byref(blob_in), None, None, None, None, 0, ctypes.byref(blob_out)):
        raise OSError("DPAPI 加解密失敗：權杖可能是用別的使用者帳號設定的，請重新執行設定腳本")
    try:
        return ctypes.string_at(blob_out.pbData, blob_out.cbData)
    finally:
        kernel32.LocalFree(blob_out.pbData)


def protect_token(token: str) -> str:
    return base64.b64encode(_dpapi(token.encode("utf-8"), protect=True)).decode("ascii")


def unprotect_token(value: str) -> str:
    return _dpapi(base64.b64decode(value), protect=False).decode("utf-8")


def load() -> Settings:
    path = config_path()
    data: dict = {}
    if path.exists():
        data = json.loads(path.read_text(encoding="utf-8-sig"))
    site = os.environ.get("ENGLISHNEWS_ALIGNER_SITE") or data.get("siteUrl")
    token = os.environ.get("ENGLISHNEWS_ALIGNER_TOKEN")
    if not token and data.get("tokenProtected"):
        token = unprotect_token(data["tokenProtected"])
    if not token:
        token = data.get("token")
    if not site or not token:
        raise SystemExit(f"還沒設定網站網址或權杖：請先執行設定腳本（設定檔：{path}）")
    return Settings(
        site_url=site.rstrip("/"),
        token=token,
        model=data.get("model", "auto"),
        limit=int(data.get("limit", 50)),
        max_unmatched_ratio=float(data.get("maxUnmatchedRatio", 0.2)),
    )


def save(site_url: str, token: str, model: str | None = None) -> Path:
    path = config_path()
    path.parent.mkdir(parents=True, exist_ok=True)
    data: dict = {}
    if path.exists():
        data = json.loads(path.read_text(encoding="utf-8-sig"))
    data["siteUrl"] = site_url.rstrip("/")
    data.pop("token", None)
    if sys.platform == "win32":
        data["tokenProtected"] = protect_token(token)
    else:
        data["token"] = token
    if model:
        data["model"] = model
    path.write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    if sys.platform != "win32":
        os.chmod(path, 0o600)
    return path
