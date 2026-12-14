"""假的對齊工具 API（照 docs/aligner-api.md 的契約）：在本機起一個 HTTP 伺服器，記下上傳內容。測試用。"""
from __future__ import annotations

import hashlib
import json
import threading
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import parse_qs, urlparse

TOKEN = "test-token"


class FakeAlignerApi:
    def __init__(self, items: list[dict], audio: dict[int, bytes], reject_upload: int | None = None):
        self.items = items
        self.audio = audio
        self.uploads: list[dict] = []
        self.requests: list[str] = []
        self.reject_upload = reject_upload
        api = self

        class Handler(BaseHTTPRequestHandler):
            def log_message(self, *args):  # 安靜
                pass

            def _authorized(self) -> bool:
                if self.headers.get("Authorization") != f"Bearer {TOKEN}":
                    self.send_response(401)
                    self.end_headers()
                    return False
                return True

            def _json(self, status: int, body) -> None:
                data = json.dumps(body).encode("utf-8")
                self.send_response(status)
                self.send_header("Content-Type", "application/json")
                self.send_header("Content-Length", str(len(data)))
                self.end_headers()
                self.wfile.write(data)

            def do_GET(self):  # noqa: N802
                api.requests.append(f"GET {self.path}")
                if not self._authorized():
                    return
                url = urlparse(self.path)
                if url.path == "/api/aligner/pending":
                    limit = int(parse_qs(url.query).get("limit", ["50"])[0])
                    done = {(u["lessonId"], u["level"], u["voice"]) for u in api.uploads}
                    pending = [i for i in api.items if (i["lessonId"], i["level"], i["voice"]) not in done]
                    self._json(200, pending[:limit])
                elif url.path.startswith("/api/aligner/audio/"):
                    audio_id = int(url.path.rsplit("/", 1)[-1])
                    content = api.audio.get(audio_id)
                    if content is None:
                        self._json(404, {"error": "not found"})
                        return
                    self.send_response(200)
                    self.send_header("Content-Type", "audio/mpeg")
                    self.send_header("Content-Length", str(len(content)))
                    self.end_headers()
                    self.wfile.write(content)
                else:
                    self._json(404, {"error": "not found"})

            def do_PUT(self):  # noqa: N802
                api.requests.append(f"PUT {self.path}")
                if not self._authorized():
                    return
                body = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
                if self.path != "/api/aligner/timings":
                    self._json(404, {"error": "not found"})
                elif api.reject_upload:
                    self._json(api.reject_upload, {"code": "rejected", "message": "測試用拒絕"})
                else:
                    api.uploads.append(body)
                    self.send_response(204)
                    self.end_headers()

        self.server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
        self.url = f"http://127.0.0.1:{self.server.server_address[1]}"
        self.thread = threading.Thread(target=self.server.serve_forever, daemon=True)

    def __enter__(self) -> FakeAlignerApi:
        self.thread.start()
        return self

    def __exit__(self, *exc) -> None:
        self.server.shutdown()
        self.server.server_close()


def item(lesson_id: int, audio_id: int, content: bytes, sentences: list[str], title: str = "A title",
         level: int = 0, voice: str = "default", duration: float = 30.0, audio_hash: str | None = None) -> dict:
    return {
        "textHash": hashlib.sha256("\n".join(sentences).encode("utf-8")).hexdigest(),
        "lessonId": lesson_id,
        "level": level,
        "voice": voice,
        "audioId": audio_id,
        "audioHash": audio_hash or hashlib.sha256(content).hexdigest(),
        "durationSeconds": duration,
        "title": title,
        "sentences": sentences,
    }
