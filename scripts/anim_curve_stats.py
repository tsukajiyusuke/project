"""Read-only Unity .anim curve statistics (Humanoid muscles / RootT / RootQ / IK goals).

Parses m_FloatCurves of one or more .anim files WITHOUT loading the YAML into LLM context and prints
compact min / avg / max / span per attribute. With multiple files, prints a side-by-side avg table
(plus span) so posture differences between clips (e.g. Kneel vs Seiza, VMD vs approved) are obvious.

Examples:
  python scripts/anim_curve_stats.py Assets/.../PZ1_Kneel_003.anim --filter "Spine|Chest|Head|Neck|RootQ"
  python scripts/anim_curve_stats.py A.anim B.anim C.anim --filter "Leg|Foot" --compare
  python scripts/anim_curve_stats.py X.anim --json
Paths may be given relative to unity_project/ (Assets/...) or the project root.
"""
from __future__ import annotations

import argparse
import glob
import json
import os
import re
import sys

PROJECT_ROOT = r"D:\vr-workspace\project"


def resolve(p: str) -> list[str]:
    cands = [p, os.path.join(PROJECT_ROOT, p), os.path.join(PROJECT_ROOT, "unity_project", p)]
    for c in cands:
        hits = sorted(glob.glob(c)) if any(ch in c for ch in "*?[") else ([c] if os.path.isfile(c) else [])
        if hits:
            return hits
    return []


def parse_anim(path: str) -> dict[str, list[float]]:
    res: dict[str, list[float]] = {}
    section = None
    vals: list[float] = []
    attr = None
    bpath = ""

    def flush():
        if attr is not None and vals and not attr.isdigit():
            key = f"{bpath}/{attr}" if bpath else attr
            res.setdefault(key, list(vals))

    with open(path, "r", encoding="utf-8", errors="replace") as f:
        for raw in f:
            line = raw.rstrip("\r\n")
            m = re.match(r"^  (m_\w+):", line)
            if m:
                if section == "m_FloatCurves":
                    flush()
                section = m.group(1)
                vals, attr, bpath = [], None, ""
                continue
            if section != "m_FloatCurves":
                continue
            if line.startswith("  - "):
                flush()
                vals, attr, bpath = [], None, ""
                continue
            m = re.match(r"^\s+value:\s*([-+0-9.eE]+)\s*$", line)
            if m:
                vals.append(float(m.group(1)))
                continue
            m = re.match(r"^    attribute:\s*(.*)$", line)
            if m:
                attr = m.group(1).strip()
                continue
            m = re.match(r"^    path:\s*(.*)$", line)
            if m:
                bpath = m.group(1).strip()
        if section == "m_FloatCurves":
            flush()
    return res


def stats(v: list[float]) -> dict:
    return {"min": min(v), "avg": sum(v) / len(v), "max": max(v), "span": max(v) - min(v), "n": len(v)}


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("anims", nargs="+")
    ap.add_argument("--filter", default="", help="regex on attribute name (case-insensitive)")
    ap.add_argument("--compare", action="store_true", help="side-by-side avg/span table across files")
    ap.add_argument("--min-span", type=float, default=-1.0, help="only show attributes with span >= value")
    ap.add_argument("--json", action="store_true")
    args = ap.parse_args()
    try:
        sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    except Exception:
        pass

    files: list[str] = []
    for a in args.anims:
        hit = resolve(a)
        if not hit:
            print(f"ANIM_STATS_ERROR: not found: {a}")
            return 1
        files.extend(hit)

    rx = re.compile(args.filter, re.I) if args.filter else None
    data = {}
    for f in files:
        curves = parse_anim(f)
        st = {k: stats(v) for k, v in curves.items() if (rx is None or rx.search(k))}
        if args.min_span >= 0:
            st = {k: s for k, s in st.items() if s["span"] >= args.min_span}
        data[os.path.basename(f)] = st

    if args.json:
        print("RESULT_JSON:" + json.dumps(data, ensure_ascii=False))
        return 0

    names = list(data.keys())
    if args.compare and len(names) > 1:
        keys = sorted({k for st in data.values() for k in st})
        w = max([len(k) for k in keys] + [10])
        short = [n[:-5] if n.endswith(".anim") else n for n in names]
        print(f"{'attribute':<{w}} | " + " | ".join(f"{s[:22]:>22}" for s in short))
        for k in keys:
            cells = []
            for n in names:
                s = data[n].get(k)
                cells.append(f"{s['avg']:+.3f} (±{s['span'] / 2:.3f})".rjust(22) if s else "-".rjust(22))
            print(f"{k:<{w}} | " + " | ".join(cells))
        return 0

    for n in names:
        st = data[n]
        print(f"=== {n} ({len(st)} curves) ===")
        w = max([len(k) for k in st] + [10])
        for k in sorted(st):
            s = st[k]
            print(f"  {k:<{w}}: min={s['min']:+.3f} avg={s['avg']:+.3f} max={s['max']:+.3f} span={s['span']:.3f} n={s['n']}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
