"""Compact, read-only MMD .vmd motion inspector (zero dependencies, CP932-safe).

Per file prints ONE summary line + the animated-bone list, and optionally euler samples:
  - header / target model / frame range / duration@fps / bone+morph key counts
  - animated bones (keys > 1) with key spacing, and static-bone count
  - estimated loop period (frames) from the most-keyed bone (quaternion repeat detection)
  - --bones: first K keys as XYZ euler degrees (MMD local space) for chosen bones

Examples:
  python scripts/inspect_vmd.py                               # all assets_raw/motions_vmd/*.vmd
  python scripts/inspect_vmd.py assets_raw/motions_vmd/alt*.vmd --bones 上半身,上半身2,左腕,左ひじ
  python scripts/inspect_vmd.py x.vmd --json
"""
from __future__ import annotations

import argparse
import glob
import json
import math
import os
import statistics
import struct
import sys


def _name(b: bytes) -> str:
    b = b.split(b"\x00", 1)[0]
    return b.decode("cp932", errors="replace")


def parse_vmd(path: str) -> dict:
    with open(path, "rb") as f:
        data = f.read()
    header = data[0:30].split(b"\x00", 1)[0].decode("ascii", errors="replace")
    model = _name(data[30:50])
    pos = 50
    bc = struct.unpack_from("<I", data, pos)[0]; pos += 4
    bones: dict[str, list] = {}
    for _ in range(bc):
        n = _name(data[pos:pos + 15]); pos += 15
        fr = struct.unpack_from("<I", data, pos)[0]; pos += 4
        p = struct.unpack_from("<3f", data, pos); pos += 12
        q = struct.unpack_from("<4f", data, pos); pos += 16
        pos += 64  # interpolation
        bones.setdefault(n, []).append((fr, p, q))
    morphs: dict[str, list] = {}
    mc = 0
    if pos + 4 <= len(data):
        mc = struct.unpack_from("<I", data, pos)[0]; pos += 4
        for _ in range(mc):
            if pos + 23 > len(data):
                break
            n = _name(data[pos:pos + 15]); pos += 15
            fr = struct.unpack_from("<I", data, pos)[0]; pos += 4
            w = struct.unpack_from("<f", data, pos)[0]; pos += 4
            morphs.setdefault(n, []).append((fr, w))
    for k in bones:
        bones[k].sort(key=lambda x: x[0])
    return {"path": path, "header": header, "model": model, "bone_keys": bc, "morph_keys": mc,
            "bones": bones, "morphs": morphs}


def q_angle_deg(a, b) -> float:
    d = abs(sum(x * y for x, y in zip(a, b)))
    return math.degrees(2 * math.acos(min(1.0, d)))


def euler_deg(q) -> tuple[float, float, float]:
    x, y, z, w = q
    rx = math.degrees(math.atan2(2 * (w * x + y * z), 1 - 2 * (x * x + y * y)))
    ry = math.degrees(math.asin(max(-1.0, min(1.0, 2 * (w * y - z * x)))))
    rz = math.degrees(math.atan2(2 * (w * z + x * y), 1 - 2 * (y * y + z * z)))
    return rx, ry, rz


def loop_period(keys: list) -> int | None:
    """Smallest key-lag L where rotations repeat (< 1 deg) for >= 80% of pairs -> period in frames."""
    n = len(keys)
    for lag in range(1, n // 2 + 1):
        pairs = [(keys[i], keys[i + lag]) for i in range(n - lag)]
        if not pairs:
            break
        good = sum(1 for a, b in pairs if q_angle_deg(a[2], b[2]) < 1.0)
        if good / len(pairs) >= 0.8:
            spans = [b[0] - a[0] for a, b in pairs]
            return int(statistics.median(spans))
    return None


def summarize(v: dict, fps: float, sample_bones: list[str], sample_k: int) -> dict:
    bones = v["bones"]
    frames = [k[0] for ks in bones.values() for k in ks] + [k[0] for ks in v["morphs"].values() for k in ks]
    fmin, fmax = (min(frames), max(frames)) if frames else (0, 0)
    animated = {n: ks for n, ks in bones.items() if len(ks) > 1}
    static_n = len(bones) - len(animated)
    anim_list = []
    for n, ks in sorted(animated.items(), key=lambda kv: (-len(kv[1]), kv[0])):
        d = [ks[i + 1][0] - ks[i][0] for i in range(len(ks) - 1)]
        moved = max(q_angle_deg(ks[0][2], k[2]) for k in ks)
        pos_span = max(max(abs(k[1][i] - ks[0][1][i]) for k in ks) for i in range(3))
        anim_list.append({"bone": n, "keys": len(ks), "dt": [min(d), max(d)],
                          "rot_range_deg": round(moved, 1), "pos_range": round(pos_span, 3)})
    period = None
    if animated:
        # Use the bone with the largest rotation range (ignores near-static keyed bones that repeat every key)
        top_name = max(animated, key=lambda n: (max(q_angle_deg(animated[n][0][2], k[2]) for k in animated[n]), len(animated[n])))
        period = loop_period(animated[top_name])
    samples = {}
    for b in sample_bones:
        if b in bones:
            samples[b] = [{"f": k[0], "euler": [round(a, 1) for a in euler_deg(k[2])]} for k in bones[b][:sample_k]]
    return {
        "file": os.path.basename(v["path"]), "header": v["header"], "model": v["model"],
        "frames": [fmin, fmax], "duration_sec": round(fmax / fps, 2),
        "bones": len(bones), "bone_keys": v["bone_keys"], "morph_keys": v["morph_keys"],
        "morphs": {n: len(ks) for n, ks in v["morphs"].items()},
        "loop_period_frames": period, "static_bones": static_n,
        "animated": anim_list, "samples": samples,
    }


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("paths", nargs="*", default=["assets_raw/motions_vmd/*.vmd"])
    ap.add_argument("--fps", type=float, default=30.0)
    ap.add_argument("--bones", default="", help="comma-separated bone names to sample as euler")
    ap.add_argument("--k", type=int, default=4, help="number of keys to sample per --bones bone")
    ap.add_argument("--json", action="store_true", help="print one RESULT_JSON line instead of text")
    args = ap.parse_args()
    try:
        sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    except Exception:
        pass

    files: list[str] = []
    for p in args.paths:
        files.extend(sorted(glob.glob(p)) if any(c in p for c in "*?[") else [p])
    if not files:
        print("INSPECT_VMD_ERROR: no .vmd files matched")
        return 1

    sample_bones = [b.strip() for b in args.bones.split(",") if b.strip()]
    results = [summarize(parse_vmd(f), args.fps, sample_bones, args.k) for f in files]

    if args.json:
        print("RESULT_JSON:" + json.dumps(results, ensure_ascii=False))
        return 0

    for r in results:
        print(f"=== {r['file']} | model={r['model']} | frames {r['frames'][0]}..{r['frames'][1]} "
              f"({r['duration_sec']}s@{args.fps:g}) | bones={r['bones']} keys={r['bone_keys']} "
              f"morphKeys={r['morph_keys']} | loop≈{r['loop_period_frames']}f | static={r['static_bones']}")
        if r["morphs"]:
            print("  morphs: " + ", ".join(f"{n}({c})" for n, c in r["morphs"].items()))
        print("  animated: " + ", ".join(
            f"{a['bone']}({a['keys']}k,dt{a['dt'][0]}-{a['dt'][1]},rot{a['rot_range_deg']})" for a in r["animated"]))
        for b, ss in r["samples"].items():
            print(f"  {b}: " + " | ".join(f"f{s['f']}:({s['euler'][0]:+.0f},{s['euler'][1]:+.0f},{s['euler'][2]:+.0f})" for s in ss))
    return 0


if __name__ == "__main__":
    sys.exit(main())
