# -*- coding: utf-8 -*-
"""F5a offline OCR evaluation: PaddleOCR PP-OCRv6 (ONNX Runtime CPU) prototype.

Usage: python evaluate.py <samples_dir> <results_json> [--offline]
Measures cold model load, warm P50/P95, peak/idle memory, component sizes,
character error rate (CER) overall and per sample group.
"""
from __future__ import annotations

import time
T_SCRIPT_START = time.perf_counter()

import ctypes
import hashlib
import importlib.metadata as importlib_metadata
import io
import json
import os
import platform
import statistics
import sys
from ctypes import wintypes
from pathlib import Path

# ---- force offline in this process before importing OCR libraries ----
os.environ["HTTP_PROXY"] = "http://127.0.0.1:9"
os.environ["HTTPS_PROXY"] = "http://127.0.0.1:9"
os.environ["ALL_PROXY"] = "http://127.0.0.1:9"
os.environ["NO_PROXY"] = ""
os.environ["HF_HUB_OFFLINE"] = "1"

OFFLINE_BLOCKED_EVENTS = []
BLOCKED_EVENT_NAMES = {
    "socket.connect", "socket.getaddrinfo", "socket.gethostbyname",
    "socket.gethostbyname_ex", "urllib.Request", "http.client.connect",
}


def _audit_hook(event, args):
    if event in BLOCKED_EVENT_NAMES:
        OFFLINE_BLOCKED_EVENTS.append(event)
        raise RuntimeError(f"offline evaluation blocked network access: {event}")


if "--offline" in sys.argv:
    sys.addaudithook(_audit_hook)

# ---- memory snapshot (Windows PROCESS_MEMORY_COUNTERS_EX) ----
class PROCESS_MEMORY_COUNTERS_EX(ctypes.Structure):
    _fields_ = [
        ("cb", wintypes.DWORD),
        ("PageFaultCount", wintypes.DWORD),
        ("PeakWorkingSetSize", ctypes.c_size_t),
        ("WorkingSetSize", ctypes.c_size_t),
        ("QuotaPeakPagedPoolUsage", ctypes.c_size_t),
        ("QuotaPagedPoolUsage", ctypes.c_size_t),
        ("QuotaPeakNonPagedPoolUsage", ctypes.c_size_t),
        ("QuotaNonPagedPoolUsage", ctypes.c_size_t),
        ("PagefileUsage", ctypes.c_size_t),
        ("PeakPagefileUsage", ctypes.c_size_t),
        ("PrivateUsage", ctypes.c_size_t),
    ]


_kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)
_psapi = ctypes.WinDLL("psapi", use_last_error=True)
_kernel32.GetCurrentProcess.restype = wintypes.HANDLE
_psapi.GetProcessMemoryInfo.argtypes = [
    wintypes.HANDLE, ctypes.POINTER(PROCESS_MEMORY_COUNTERS_EX), wintypes.DWORD]
_psapi.GetProcessMemoryInfo.restype = wintypes.BOOL


def mem_snapshot():
    pmc = PROCESS_MEMORY_COUNTERS_EX()
    pmc.cb = ctypes.sizeof(pmc)
    if not _psapi.GetProcessMemoryInfo(_kernel32.GetCurrentProcess(), ctypes.byref(pmc), pmc.cb):
        raise ctypes.WinError(ctypes.get_last_error())
    mb = 1024.0 * 1024.0
    return {
        "working_set_mb": round(pmc.WorkingSetSize / mb, 2),
        "peak_working_set_mb": round(pmc.PeakWorkingSetSize / mb, 2),
        "private_mb": round(pmc.PrivateUsage / mb, 2),
        "peak_pagefile_mb": round(pmc.PeakPagefileUsage / mb, 2),
    }


MEM_SCRIPT_START = mem_snapshot()

from PIL import Image, ImageDraw, ImageFont  # noqa: E402
import numpy as np  # noqa: E402

T_AFTER_IMPORTS = time.perf_counter()
MEM_AFTER_IMPORTS = mem_snapshot()

from rapidocr import RapidOCR  # noqa: E402

T_AFTER_RAPIDOCR_IMPORT = time.perf_counter()


def dir_size(path: Path) -> int:
    return sum(f.stat().st_size for f in path.rglob("*") if f.is_file())


def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(1024 * 1024), b""):
            h.update(chunk)
    return h.hexdigest()


def normalize_text(text: str) -> str:
    """Unify line endings to LF and strip trailing whitespace per line; keep case/punctuation."""
    text = text.replace("\r\n", "\n").replace("\r", "\n")
    return "\n".join(line.rstrip() for line in text.split("\n"))


def levenshtein(a: str, b: str) -> int:
    if a == b:
        return 0
    if not a:
        return len(b)
    if not b:
        return len(a)
    # trim common prefix/suffix for speed
    start = 0
    limit = min(len(a), len(b))
    while start < limit and a[start] == b[start]:
        start += 1
    end_a, end_b = len(a), len(b)
    while end_a > start and end_b > start and a[end_a - 1] == b[end_b - 1]:
        end_a -= 1
        end_b -= 1
    a2, b2 = a[start:end_a], b[start:end_b]
    if len(b2) > len(a2):
        a2, b2 = b2, a2
    if not b2:
        return len(a2)
    prev = list(range(len(b2) + 1))
    for i, ca in enumerate(a2, 1):
        cur = [i]
        left = i
        for j, cb in enumerate(b2, 1):
            cost = 0 if ca == cb else 1
            val = min(prev[j] + 1, left + 1, prev[j - 1] + cost)
            cur.append(val)
            left = val
        prev = cur
    return prev[-1]


def extract_lines(result):
    txts = getattr(result, "txts", None)
    if not txts:
        return "", [], 0.0
    boxes = getattr(result, "boxes", None)
    scores = getattr(result, "scores", None)
    txts = [str(t) for t in txts]
    if scores is None:
        scores = [0.0] * len(txts)
    scores = [float(s) for s in scores]
    if boxes is None or len(boxes) != len(txts):
        lines = txts
        used_scores = scores
    else:
        items = []
        for box, txt, sc in zip(boxes, txts, scores):
            arr = np.asarray(box, dtype=float)
            cy = float(arr[:, 1].mean())
            cx = float(arr[:, 0].mean())
            items.append((cy, cx, txt, sc))
        items.sort(key=lambda z: (z[0], z[1]))
        lines = [z[2] for z in items]
        used_scores = [z[3] for z in items]
    mean_conf = sum(used_scores) / len(used_scores) if used_scores else 0.0
    return "\n".join(lines), lines, mean_conf


def pct(values, q):
    return float(np.percentile(np.asarray(values, dtype=float), q, method="linear"))


def make_warmup_images():
    imgs = []
    specs = [
        (1920, 1080, "#FFFFFF", "#111827", "预热样本一：检查模型初始化和内存分配。", "Warmup sample 1: OCR engine initialization."),
        (1920, 1080, "#F3F4F6", "#1F2937", "预热样本二：中文与 English 混排。", "Warmup sample 2: second line for warming up."),
        (1920, 1080, "#0F172A", "#E5E7EB", "预热样本三：深色界面文字。", "Warmup sample 3: dark background text."),
        (1920, 1080, "#FFFFFF", "#111827", "预热样本四：常规截图尺寸 1920×1080。", "Warmup sample 4: full-size canvas warmup."),
        (1920, 1080, "#EEF2F6", "#111827", "预热样本五：最后一次预热。", "Warmup sample 5: final warmup line."),
    ]
    font = ImageFont.truetype("C:/Windows/Fonts/msyh.ttc", 22)
    for w, h, bg, fg, line1, line2 in specs:
        img = Image.new("RGB", (w, h), bg)
        d = ImageDraw.Draw(img)
        d.text((80, 100), line1, font=font, fill=fg)
        d.text((80, 160), line2, font=font, fill=fg)
        buf = io.BytesIO()
        img.save(buf, format="PNG")
        imgs.append(buf.getvalue())
    return imgs


def main():
    if len(sys.argv) < 3:
        raise SystemExit("usage: evaluate.py <samples_dir> <results_json> [--offline]")
    samples_dir = Path(sys.argv[1])
    out_json = Path(sys.argv[2])
    offline = "--offline" in sys.argv

    def arg_value(flag, default=None):
        if flag in sys.argv:
            i = sys.argv.index(flag)
            if i + 1 < len(sys.argv):
                return sys.argv[i + 1]
        return default

    det_limit_type = arg_value("--limit-type")
    det_limit_side = arg_value("--limit-side-len")
    engine_params = {}
    if det_limit_type:
        engine_params["Det.limit_type"] = det_limit_type
    if det_limit_side:
        engine_params["Det.limit_side_len"] = int(det_limit_side)

    # Negative control for offline enforcement (must fail if --offline).
    offline_control = None
    if offline:
        try:
            import socket
            socket.getaddrinfo("example.com", 80)
            offline_control = {"blocked": False, "error": "DNS unexpectedly succeeded"}
        except Exception as e:
            offline_control = {"blocked": True, "error": f"{type(e).__name__}: {e}"}
        try:
            import requests
            requests.get("https://example.com", timeout=2)
            offline_control["http_blocked"] = False
        except Exception as e:
            offline_control["http_blocked"] = True
            offline_control["http_error"] = f"{type(e).__name__}: {str(e)[:160]}"

    manifest = json.loads((samples_dir / "reference.json").read_text(encoding="utf-8"))
    samples = manifest["samples"]
    if len(samples) < 60:
        raise SystemExit(f"expected at least 60 samples, got {len(samples)}")

    # ---- engine construction & explicit model loading ----
    t_before_construct = time.perf_counter()
    engine = RapidOCR(params=engine_params or None)
    t_engine_construct = time.perf_counter() - t_before_construct
    MEM_AFTER_ENGINE_CONSTRUCT = mem_snapshot()

    t0 = time.perf_counter()
    engine._load_det_model()
    t_load_det = time.perf_counter() - t0
    t0 = time.perf_counter()
    engine._load_cls_model()
    t_load_cls = time.perf_counter() - t0
    t0 = time.perf_counter()
    engine._load_rec_model()
    t_load_rec = time.perf_counter() - t0
    model_load_total = t_load_det + t_load_cls + t_load_rec
    T_AFTER_MODEL_LOAD = time.perf_counter()
    MEM_AFTER_MODEL_LOAD = mem_snapshot()

    # ---- warmup (not included in benchmark) ----
    warmup_times = []
    for img_bytes in make_warmup_images():
        t0 = time.perf_counter()
        engine(img_bytes)
        warmup_times.append(time.perf_counter() - t0)
    MEM_AFTER_WARMUP = mem_snapshot()

    # ---- evaluate fixed samples (one timed pass) ----
    payloads = [(s, (samples_dir / s["file"]).read_bytes()) for s in samples]
    results = []
    ws_observed_max = MEM_AFTER_WARMUP["working_set_mb"]
    for idx, (meta, png_bytes) in enumerate(payloads):
        t0 = time.perf_counter()
        error = None
        ocr_raw = ""
        lines = []
        mean_conf = 0.0
        try:
            res = engine(png_bytes)
            ocr_raw, lines, mean_conf = extract_lines(res)
        except Exception as e:  # noqa: BLE001
            error = f"{type(e).__name__}: {e}"
        elapsed = time.perf_counter() - t0

        ref_norm = normalize_text(meta["reference"])
        hyp_norm = normalize_text(ocr_raw if error is None else "")
        dist = levenshtein(ref_norm, hyp_norm)
        ref_chars = len(ref_norm)
        cer = dist / ref_chars if ref_chars else 0.0
        failed = error is not None or (bool(ref_norm.strip()) and not hyp_norm.strip())
        results.append({
            "id": meta["id"],
            "group": meta["group"],
            "file": meta["file"],
            "width": meta["width"],
            "height": meta["height"],
            "reference_chars": ref_chars,
            "hyp_chars": len(hyp_norm),
            "edits": dist,
            "cer": cer,
            "time_ms": elapsed * 1000.0,
            "confidence": mean_conf,
            "failed": failed,
            "error": error if error is not None else ("" if hyp_norm.strip() else "empty_output"),
            "ocr_text": hyp_norm,
            "ocr_lines": lines,
        })
        if idx % 10 == 9:
            snap = mem_snapshot()
            ws_observed_max = max(ws_observed_max, snap["working_set_mb"])

    T_AFTER_EVAL = time.perf_counter()
    MEM_FINAL = mem_snapshot()

    # ---- aggregate metrics ----
    groups = manifest["groups"]
    group_stats = {}
    for g in groups:
        rs = [r for r in results if r["group"] == g]
        ref_total = sum(r["reference_chars"] for r in rs)
        edits_total = sum(r["edits"] for r in rs)
        times = [r["time_ms"] for r in rs]
        worst = sorted(rs, key=lambda r: r["cer"], reverse=True)[:3]
        group_stats[g] = {
            "samples": len(rs),
            "reference_chars": ref_total,
            "edits": edits_total,
            "cer": edits_total / ref_total if ref_total else 0.0,
            "mean_sample_cer": statistics.fmean(r["cer"] for r in rs),
            "max_sample_cer": max(r["cer"] for r in rs),
            "p50_ms": pct(times, 50),
            "p95_ms": pct(times, 95),
            "min_ms": min(times),
            "max_ms": max(times),
            "mean_ms": statistics.fmean(times),
            "failed_samples": [r["id"] for r in rs if r["failed"]],
            "worst_samples": [{"id": r["id"], "cer": r["cer"], "edits": r["edits"], "ref_chars": r["reference_chars"]} for r in worst],
            "mean_confidence": statistics.fmean(r["confidence"] for r in rs),
        }

    all_ref = sum(r["reference_chars"] for r in results)
    all_edits = sum(r["edits"] for r in results)
    all_times = [r["time_ms"] for r in results]
    failures = [{"id": r["id"], "error": r["error"]} for r in results if r["failed"]]
    overall = {
        "samples": len(results),
        "reference_chars": all_ref,
        "edits": all_edits,
        "cer": all_edits / all_ref if all_ref else 0.0,
        "p50_ms": pct(all_times, 50),
        "p95_ms": pct(all_times, 95),
        "min_ms": min(all_times),
        "max_ms": max(all_times),
        "mean_ms": statistics.fmean(all_times),
        "failed_samples": failures,
        "mean_confidence": statistics.fmean(r["confidence"] for r in results),
        "pass_cer_threshold_8pct": (all_edits / all_ref) <= 0.08 if all_ref else False,
        "pass_p95_threshold_2000ms": pct(all_times, 95) <= 2000.0,
    }

    # ---- package / model / component metadata ----
    sp_root = Path(sys.prefix) / "Lib" / "site-packages"
    model_dir = sp_root / "rapidocr" / "models"
    model_files = []
    for name in ["PP-OCRv6_det_small.onnx", "ch_ppocr_mobile_v2.0_cls_mobile.onnx", "PP-OCRv6_rec_small.onnx"]:
        p = model_dir / name
        model_files.append({
            "name": name,
            "bytes": p.stat().st_size,
            "sha256": sha256_file(p),
        })
    models_total_bytes = sum(m["bytes"] for m in model_files)
    components = {
        "models_total_bytes": models_total_bytes,
        "models_total_mib": round(models_total_bytes / 1048576, 2),
        "rapidocr_package_bytes": dir_size(sp_root / "rapidocr"),
        "onnxruntime_package_bytes": dir_size(sp_root / "onnxruntime"),
        "opencv_headless_package_bytes": dir_size(sp_root / "cv2"),
        "numpy_package_bytes": dir_size(sp_root / "numpy"),
        "pillow_package_bytes": dir_size(sp_root / "PIL"),
        "site_packages_total_bytes": dir_size(sp_root),
        "venv_total_bytes": dir_size(Path(sys.prefix)),
    }
    pkg_versions = {}
    for pkg in ["rapidocr", "onnxruntime", "opencv-python-headless", "numpy", "pillow", "pyclipper", "shapely", "omegaconf", "requests"]:
        try:
            pkg_versions[pkg] = importlib_metadata.version(pkg)
        except Exception:
            pkg_versions[pkg] = "unknown"

    output = {
        "schema": "ocrplus-f5a-eval-v1",
        "created": "2026-12-19",
        "environment": {
            "os": platform.platform(),
            "windows_version": platform.version(),
            "machine": platform.machine(),
            "processor": "Intel(R) Core(TM) i7-8550U CPU @ 1.80GHz (4 cores / 8 logical processors)",
            "ram_gib": 15.9,
            "python": platform.python_version(),
            "python_executable": sys.executable,
        },
        "packages": pkg_versions,
        "models": model_files,
        "engine_config": {
            "engine": "onnxruntime",
            "execution_provider": "CPUExecutionProvider",
            "det_model": "PP-OCRv6_det_small.onnx",
            "cls_model": "ch_ppocr_mobile_v2.0_cls_mobile.onnx",
            "rec_model": "PP-OCRv6_rec_small.onnx",
            "det_limit_type": det_limit_type or "min",
            "det_limit_side_len": int(det_limit_side) if det_limit_side else 736,
            "other_params": "RapidOCR 3.10.1 defaults (onnxruntime, max_side_len=2000, rec_batch_num=6, cls enabled, text_score=0.5)",
            "overrides": engine_params,
        },
        "components": components,
        "offline": {
            "enforced": offline,
            "audit_hook_blocked_events": sorted(set(OFFLINE_BLOCKED_EVENTS)),
            "negative_control": offline_control,
            "env_proxies": {k: os.environ.get(k) for k in ["HTTP_PROXY", "HTTPS_PROXY", "NO_PROXY", "HF_HUB_OFFLINE"]},
            "note": "测试进程禁止 socket/DNS/HTTP 访问；未使用物理断网（当前会话无管理员权限修改网络适配器）。",
        },
        "timing": {
            "script_start_to_after_imports_s": T_AFTER_IMPORTS - T_SCRIPT_START,
            "rapidocr_import_s": T_AFTER_RAPIDOCR_IMPORT - T_AFTER_IMPORTS,
            "engine_construct_s": t_engine_construct,
            "model_load": {
                "det_s": t_load_det,
                "cls_s": t_load_cls,
                "rec_s": t_load_rec,
                "total_s": model_load_total,
            },
            "cold_start_to_models_loaded_s": T_AFTER_MODEL_LOAD - T_SCRIPT_START,
            "cold_first_inference_ms": warmup_times[0] * 1000.0,
            "warmup_times_ms": [t * 1000.0 for t in warmup_times],
            "warmup_calls": len(warmup_times),
            "evaluation_pass_seconds": T_AFTER_EVAL - T_AFTER_MODEL_LOAD,
            "percentile_method": "numpy.percentile linear interpolation",
        },
        "memory_mb": {
            "script_start": MEM_SCRIPT_START,
            "after_imports": MEM_AFTER_IMPORTS,
            "after_engine_construct": MEM_AFTER_ENGINE_CONSTRUCT,
            "after_model_load": MEM_AFTER_MODEL_LOAD,
            "after_warmup": MEM_AFTER_WARMUP,
            "final": MEM_FINAL,
            "idle_working_set_delta_model_load": round(MEM_AFTER_MODEL_LOAD["working_set_mb"] - MEM_AFTER_IMPORTS["working_set_mb"], 2),
            "idle_private_delta_model_load": round(MEM_AFTER_MODEL_LOAD["private_mb"] - MEM_AFTER_IMPORTS["private_mb"], 2),
            "idle_working_set_delta_from_start": round(MEM_AFTER_MODEL_LOAD["working_set_mb"] - MEM_SCRIPT_START["working_set_mb"], 2),
            "peak_working_set_mb": MEM_FINAL["peak_working_set_mb"],
            "peak_pagefile_mb": MEM_FINAL["peak_pagefile_mb"],
            "zero_ocr_baseline_note": "script_start 仅包含 Python 解释器与标准库；after_imports 含 Pillow/NumPy/RapidOCR 导入；after_model_load 为加载 3 个 ONNX 会话后的空闲值。",
        },
        "overall": overall,
        "groups": group_stats,
        "samples": results,
    }
    out_json.parent.mkdir(parents=True, exist_ok=True)
    out_json.write_text(json.dumps(output, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")

    # concise console summary
    print("== F5a evaluation summary ==")
    print(f"overall: samples={overall['samples']} ref_chars={overall['reference_chars']} edits={overall['edits']} CER={overall['cer']:.4%}")
    print(f"latency(ms): P50={overall['p50_ms']:.1f} P95={overall['p95_ms']:.1f} max={overall['max_ms']:.1f}")
    print(f"model_load(total)={model_load_total:.3f}s cold_start_to_models_loaded={T_AFTER_MODEL_LOAD - T_SCRIPT_START:.3f}s first_inference={warmup_times[0]*1000:.1f}ms")
    print(f"memory(MB): script_start={MEM_SCRIPT_START['working_set_mb']} after_imports={MEM_AFTER_IMPORTS['working_set_mb']} after_model_load={MEM_AFTER_MODEL_LOAD['working_set_mb']} final_peak_ws={MEM_FINAL['peak_working_set_mb']} peak_pagefile={MEM_FINAL['peak_pagefile_mb']}")
    print(f"failed={len(failures)} offline_blocked_events={sorted(set(OFFLINE_BLOCKED_EVENTS))} control={offline_control}")
    for g in groups:
        gs = group_stats[g]
        print(f"  {g:10s} n={gs['samples']} CER={gs['cer']:.4%} edits={gs['edits']}/{gs['reference_chars']} P50={gs['p50_ms']:.0f}ms P95={gs['p95_ms']:.0f}ms failed={len(gs['failed_samples'])}")
    print(f"results written: {out_json}")


if __name__ == "__main__":
    main()