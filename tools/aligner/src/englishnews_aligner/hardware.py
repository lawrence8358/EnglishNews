"""偵測家裡電腦的硬體，挑出跑得動的最準組合。"""
from __future__ import annotations

import ctypes
import os
import sys
from dataclasses import asdict, dataclass


@dataclass
class Hardware:
    cpu_count: int
    ram_gb: float
    cuda: bool
    gpu_name: str | None
    vram_gb: float | None

    def to_dict(self) -> dict:
        return asdict(self)


@dataclass
class Profile:
    """一組模型設定。"""

    whisper_model: str
    device: str
    compute_type: str
    align_model: str | None
    beam_size: int = 5
    # global：整段已知文字一次 forced alignment；window：逐句在 whisper 時間附近的時間窗內對齊
    refine: str = "global"
    # CTC 起點往回吸附到靜音後的出聲處
    snap: bool = True

    @property
    def label(self) -> str:
        if not self.align_model:
            return self.whisper_model
        mode = "" if self.refine == "global" else f"/{self.refine}"
        if self.refine == "global" and not self.snap:
            mode += "/nosnap"
        return f"{self.whisper_model}+{self.align_model.split('/')[-1]}{mode}"


# 預設的對齊模型（wav2vec2 CTC，英文字母）。評估結果見 README。
ALIGN_LARGE = "facebook/wav2vec2-large-960h-lv60-self"
ALIGN_BASE = "facebook/wav2vec2-base-960h"


def _total_ram_gb() -> float:
    if sys.platform == "win32":
        class MemoryStatus(ctypes.Structure):
            _fields_ = [
                ("dwLength", ctypes.c_ulong), ("dwMemoryLoad", ctypes.c_ulong),
                ("ullTotalPhys", ctypes.c_ulonglong), ("ullAvailPhys", ctypes.c_ulonglong),
                ("ullTotalPageFile", ctypes.c_ulonglong), ("ullAvailPageFile", ctypes.c_ulonglong),
                ("ullTotalVirtual", ctypes.c_ulonglong), ("ullAvailVirtual", ctypes.c_ulonglong),
                ("ullAvailExtendedVirtual", ctypes.c_ulonglong),
            ]
        status = MemoryStatus()
        status.dwLength = ctypes.sizeof(MemoryStatus)
        ctypes.windll.kernel32.GlobalMemoryStatusEx(ctypes.byref(status))
        return status.ullTotalPhys / 1024**3
    try:
        return os.sysconf("SC_PAGE_SIZE") * os.sysconf("SC_PHYS_PAGES") / 1024**3
    except (ValueError, OSError, AttributeError):
        return 0.0


def detect() -> Hardware:
    cuda = False
    gpu_name = None
    vram = None
    try:
        import torch  # noqa: PLC0415

        if torch.cuda.is_available():
            cuda = True
            props = torch.cuda.get_device_properties(0)
            gpu_name = props.name
            vram = props.total_memory / 1024**3
    except ImportError:
        pass
    return Hardware(
        cpu_count=os.cpu_count() or 1,
        ram_gb=round(_total_ram_gb(), 1),
        cuda=cuda,
        gpu_name=gpu_name,
        vram_gb=round(vram, 1) if vram is not None else None,
    )


def choose_profile(hw: Hardware) -> Profile:
    """依硬體挑最準且跑得動的組合（評估結果見 README 的「準確度評估」）。"""
    # 句子時間由整段 CTC forced alignment 決定，whisper 只用來檢查課文和錄音是否一致：
    # 評估中各 whisper 模型算出的起點相同，所以 CPU 用最快的 small.en。顯示卡夠大時用最準的 large-v3 做檢查。
    if hw.cuda and (hw.vram_gb or 0) >= 8:
        return Profile("large-v3", "cuda", "float16", ALIGN_LARGE)
    if hw.cuda and (hw.vram_gb or 0) >= 4:
        return Profile("large-v3-turbo", "cuda", "int8_float16", ALIGN_LARGE)
    return Profile("small.en", "cpu", "int8", ALIGN_BASE)
