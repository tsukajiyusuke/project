"""Reusable preview-MP4 verification gate (never loads frames into LLM context).

Checks (Mandatory Pre-Delivery Diagnostic Gate, item 3):
  - ffprobe: codec / resolution / fps / frames / duration / file size (< --max-mb)
  - ffmpeg signalstats: sampled luma (YAVG) & saturation (SATAVG) -> non-black / non-washed-out
  - optional per-tile + per-segment motion (tblend difference YAVG) -> detects frozen tiles/clips

Prints human-readable summary lines + a single `RESULT_JSON:` line. Exit code 0 = PASS, 1 = FAIL.

Examples:
  python scripts/verify_mp4.py work_unity/previews/x.mp4
  python scripts/verify_mp4.py x.mp4 --grid 2x1 --top-pad 40 --segments 2
  python scripts/verify_mp4.py x.mp4 --tiles 0:40:500:540,500:40:500:540
"""
from __future__ import annotations

import argparse
import json
import os
import re
import subprocess
import sys

FFMPEG = r"D:\vr-workspace\tools\ffmpeg\bin\ffmpeg.exe"
FFPROBE = r"D:\vr-workspace\tools\ffmpeg\bin\ffprobe.exe"


def run(cmd: list[str]) -> str:
    r = subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8", errors="replace")
    return r.stdout


def probe(path: str) -> dict:
    out = run([FFPROBE, "-v", "error", "-select_streams", "v:0",
               "-show_entries", "stream=codec_name,width,height,r_frame_rate,nb_frames,duration",
               "-show_entries", "format=size,duration", "-of", "json", path])
    d = json.loads(out or "{}")
    st = (d.get("streams") or [{}])[0]
    fm = d.get("format") or {}
    num, _, den = (st.get("r_frame_rate") or "0/1").partition("/")
    fps = float(num) / float(den or 1) if float(den or 1) else 0.0
    dur = float(st.get("duration") or fm.get("duration") or 0.0)
    nb = int(st.get("nb_frames") or 0)
    if nb <= 0 and dur > 0 and fps > 0:
        nb = int(round(dur * fps))
    return {
        "codec": st.get("codec_name"),
        "width": int(st.get("width") or 0),
        "height": int(st.get("height") or 0),
        "fps": round(fps, 3),
        "frames": nb,
        "duration_sec": round(dur, 3),
        "file_size_bytes": int(fm.get("size") or 0),
    }


def per_frame_stats(path: str, vf: str) -> list[tuple[int, dict]]:
    """Returns [(frame_index, {key: value})] from ffmpeg metadata=print output."""
    out = run([FFMPEG, "-v", "error", "-i", path, "-vf", f"{vf},metadata=print:file=-", "-f", "null", "-"])
    rows: list[tuple[int, dict]] = []
    cur: dict | None = None
    idx = -1
    for line in out.splitlines():
        m = re.match(r"frame:(\d+)", line)
        if m:
            if cur is not None:
                rows.append((idx, cur))
            idx = int(m.group(1))
            cur = {}
            continue
        m = re.match(r"lavfi\.signalstats\.(\w+)=([-0-9.eE]+)", line)
        if m and cur is not None:
            cur[m.group(1)] = float(m.group(2))
    if cur is not None:
        rows.append((idx, cur))
    return rows


def parse_tiles(args, width: int, height: int) -> list[tuple[int, int, int, int]]:
    if args.tiles:
        tiles = []
        for t in args.tiles.split(","):
            x, y, w, h = (int(v) for v in t.split(":"))
            tiles.append((x, y, w, h))
        return tiles
    if args.grid:
        cols, rows = (int(v) for v in args.grid.lower().split("x"))
        tw = width // cols
        th = (height - args.top_pad) // rows
        return [(c * tw, args.top_pad + r * th, tw, th) for r in range(rows) for c in range(cols)]
    return []


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("mp4")
    ap.add_argument("--max-mb", type=float, default=8.0)
    ap.add_argument("--codec", default="h264")
    ap.add_argument("--min-yavg", type=float, default=16.0, help="min sampled luma (non-black)")
    ap.add_argument("--max-yavg", type=float, default=235.0, help="max sampled luma (non-white)")
    ap.add_argument("--sample-every", type=int, default=30, help="luma/sat sample interval (frames)")
    ap.add_argument("--grid", default="", help="tile grid COLSxROWS for motion check, e.g. 2x1")
    ap.add_argument("--top-pad", type=int, default=0, help="header pad (px) above the tile grid")
    ap.add_argument("--tiles", default="", help="explicit tile rects x:y:w:h,... (overrides --grid)")
    ap.add_argument("--segments", type=int, default=1, help="split timeline into N equal clips for motion check")
    ap.add_argument("--min-motion", type=float, default=0.05, help="min mean frame-diff YAVG per tile/segment")
    args = ap.parse_args()

    try:
        sys.stdout.reconfigure(errors="replace")
    except Exception:
        pass

    path = args.mp4
    if not os.path.isfile(path):
        print(f"VERIFY_MP4_ERROR: file not found: {path}")
        return 1

    info = probe(path)
    fails: list[str] = []
    if info["codec"] != args.codec:
        fails.append(f"codec={info['codec']}!={args.codec}")
    if info["file_size_bytes"] > args.max_mb * 1024 * 1024:
        fails.append(f"size={info['file_size_bytes']}>{args.max_mb}MB")
    if info["frames"] <= 0:
        fails.append("frames=0")

    # Luma / saturation sampling
    lum = per_frame_stats(path, f"select='not(mod(n\\,{max(1, args.sample_every)}))',signalstats")
    yavgs = [r["YAVG"] for _, r in lum if "YAVG" in r]
    sats = [r["SATAVG"] for _, r in lum if "SATAVG" in r]
    luma = {
        "samples": len(yavgs),
        "yavg_min": round(min(yavgs), 2) if yavgs else 0.0,
        "yavg_max": round(max(yavgs), 2) if yavgs else 0.0,
        "satavg_mean": round(sum(sats) / len(sats), 2) if sats else 0.0,
    }
    if not yavgs:
        fails.append("no_luma_samples")
    else:
        if luma["yavg_min"] < args.min_yavg:
            fails.append(f"black_frames(yavg_min={luma['yavg_min']})")
        if luma["yavg_max"] > args.max_yavg:
            fails.append(f"white_frames(yavg_max={luma['yavg_max']})")

    # Per-tile / per-segment motion
    motion = []
    tiles = parse_tiles(args, info["width"], info["height"])
    if tiles:
        nseg = max(1, args.segments)
        total = max(1, info["frames"])
        for ti, (x, y, w, h) in enumerate(tiles):
            rows = per_frame_stats(path, f"crop={w}:{h}:{x}:{y},tblend=all_mode=difference,signalstats")
            segs = []
            for s in range(nseg):
                lo, hi = s * total / nseg, (s + 1) * total / nseg
                # skip the first diff frame of each segment (clip cut produces a spike)
                vals = [r["YAVG"] for i, r in rows if "YAVG" in r and lo + 1 <= i < hi - 1]
                mean = sum(vals) / len(vals) if vals else 0.0
                segs.append(round(mean, 3))
                if mean < args.min_motion:
                    fails.append(f"frozen(tile={ti},seg={s},motion={mean:.3f})")
            motion.append({"tile": ti, "rect": [x, y, w, h], "segment_motion_yavg": segs})

    ok = not fails
    print(f"MP4: {info['codec']} {info['width']}x{info['height']} {info['fps']}fps frames={info['frames']} "
          f"dur={info['duration_sec']}s size={info['file_size_bytes'] / 1048576:.2f}MB")
    print(f"LUMA: yavg=[{luma['yavg_min']}..{luma['yavg_max']}] satavg={luma['satavg_mean']} samples={luma['samples']}")
    for m in motion:
        print(f"MOTION tile{m['tile']} rect={m['rect']} seg_yavg={m['segment_motion_yavg']}")
    print(f"VERIFY: {'PASS' if ok else 'FAIL'}" + ("" if ok else f" -> {'; '.join(fails)}"))
    result = {"mp4": path.replace("\\", "/"), "pass": ok, "fails": fails, **info, "luma": luma, "motion": motion}
    print("RESULT_JSON:" + json.dumps(result, ensure_ascii=False))
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
