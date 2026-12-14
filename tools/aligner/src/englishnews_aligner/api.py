"""網站的對齊工具 API（契約見 docs/aligner-api.md）：待辦、下載音檔、上傳時間軸。只用標準函式庫。"""
from __future__ import annotations

import hashlib
import json
import urllib.error
import urllib.request
from dataclasses import dataclass
from pathlib import Path


class ApiError(Exception):
    def __init__(self, status: int, message: str):
        super().__init__(f"HTTP {status}：{message}")
        self.status = status


class SourceChanged(Exception):
    """音檔或課文在待辦之後變了（下載內容雜湊不符，或上傳回 409）：不算失敗，下次重新取得待辦再算。"""


@dataclass
class PendingItem:
    lesson_id: int
    level: int
    # default（未標口音）、british、american
    voice: str
    audio_id: int
    title: str | None
    sentences: list[str]
    audio_hash: str
    text_hash: str
    duration: float

    @property
    def key(self) -> str:
        return f"{self.lesson_id}/{self.level}/{self.voice}/{self.audio_id}/{self.audio_hash}/{self.text_hash}"

    @classmethod
    def parse(cls, data: dict) -> PendingItem:
        return cls(
            lesson_id=int(data["lessonId"]),
            level=int(data["level"]),
            voice=str(data["voice"]),
            audio_id=int(data["audioId"]),
            title=data.get("title"),
            sentences=[str(s) for s in data["sentences"]],
            audio_hash=str(data["audioHash"]).lower(),
            text_hash=str(data["textHash"]),
            duration=float(data["durationSeconds"]),
        )


class Client:
    def __init__(self, site_url: str, token: str, timeout: float = 60):
        self.site = site_url.rstrip("/")
        self.token = token
        self.timeout = timeout

    def _request(self, method: str, path: str, body: dict | None = None) -> bytes:
        data = json.dumps(body).encode("utf-8") if body is not None else None
        request = urllib.request.Request(self.site + path, data=data, method=method)
        request.add_header("Authorization", f"Bearer {self.token}")
        request.add_header("User-Agent", "EnglishNewsAligner")
        if data is not None:
            request.add_header("Content-Type", "application/json")
        try:
            with urllib.request.urlopen(request, timeout=self.timeout) as response:
                return response.read()
        except urllib.error.HTTPError as error:
            detail = error.read().decode("utf-8", "replace")[:500]
            raise ApiError(error.code, detail or error.reason) from None

    def pending(self, limit: int) -> list[PendingItem]:
        """待辦（網站限制 limit 1–100）。"""
        limit = max(1, min(100, int(limit)))
        raw = json.loads(self._request("GET", f"/api/aligner/pending?limit={limit}") or b"[]")
        return [PendingItem.parse(item) for item in raw]

    def download_audio(self, audio_id: int, target: Path) -> str:
        """下載音檔到 target，回傳 SHA-256（十六進位小寫）。"""
        content = self._request("GET", f"/api/aligner/audio/{int(audio_id)}")
        target.write_bytes(content)
        return hashlib.sha256(content).hexdigest()

    def upload(self, body: dict) -> None:
        try:
            self._request("PUT", "/api/aligner/timings", body)
        except ApiError as error:
            if error.status == 409:
                raise SourceChanged(f"網站說音檔或課文已變更：{error}") from None
            raise
