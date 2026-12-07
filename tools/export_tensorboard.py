#!/usr/bin/env python3
"""Export TensorBoard scalars of ML-Agents runs to CSV and draw simple SVG line charts.

Backup for the defence in case TensorBoard itself cannot be shown, and a way to put
training curves into the docs. Uses the tensorboard package's event reader (already
installed with ML-Agents) and writes plain SVG (no plotting library needed).

Usage:
  python tools/export_tensorboard.py --out docs/evidence/stage7 \
      --run results/S7_pilot_L0 --run results/S7_pilot_L1 \
      --tag "Environment/Cumulative Reward" --tag Warehouse/Success
Writes: <out>/scalars-<run>.csv (all tags, long format) and <out>/chart-<tag>.svg
(one chart per requested tag, one line per run; x = training step).
"""
import argparse
import csv
import glob
import html
import os
import re

from tensorboard.backend.event_processing.event_accumulator import EventAccumulator

COLOURS = ["#2a6fdb", "#e07b00", "#1a9e55", "#c43b3b", "#7d4cc7", "#6b6b6b"]


def load(run_dir):
    files = glob.glob(os.path.join(run_dir, "**", "events.out.tfevents.*"), recursive=True)
    data = {}
    for f in sorted(files):
        acc = EventAccumulator(f, size_guidance={"scalars": 0})
        acc.Reload()
        for tag in acc.Tags()["scalars"]:
            data.setdefault(tag, []).extend((e.step, e.value) for e in acc.Scalars(tag))
    return {t: sorted(v) for t, v in data.items()}


def svg_chart(title, series, width=760, height=360):
    """series: list of (label, [(step, value), ...])."""
    pts = [p for _, s in series for p in s]
    if not pts:
        return None
    x0, x1 = min(p[0] for p in pts), max(p[0] for p in pts)
    y0, y1 = min(p[1] for p in pts), max(p[1] for p in pts)
    if y1 - y0 < 1e-9:
        y0, y1 = y0 - 0.5, y1 + 0.5
    pad = 0.05 * (y1 - y0)
    y0, y1 = y0 - pad, y1 + pad
    L, R, T, B = 70, 20, 40, 50
    W, H = width - L - R, height - T - B
    sx = lambda x: L + (x - x0) / max(1, x1 - x0) * W
    sy = lambda y: T + (1 - (y - y0) / (y1 - y0)) * H
    out = [f'<svg xmlns="http://www.w3.org/2000/svg" width="{width}" height="{height}" font-family="Helvetica,Arial,sans-serif" font-size="12">',
           f'<rect width="{width}" height="{height}" fill="white"/>',
           f'<text x="{L}" y="22" font-size="15" font-weight="bold">{html.escape(title)}</text>']
    for i in range(6):  # grid and labels
        yv = y0 + i * (y1 - y0) / 5
        out.append(f'<line x1="{L}" x2="{L + W}" y1="{sy(yv):.1f}" y2="{sy(yv):.1f}" stroke="#e5e5e5"/>')
        out.append(f'<text x="{L - 6}" y="{sy(yv) + 4:.1f}" text-anchor="end" fill="#555">{yv:.2f}</text>')
        xv = x0 + i * (x1 - x0) / 5
        out.append(f'<text x="{sx(xv):.1f}" y="{T + H + 18}" text-anchor="middle" fill="#555">{xv / 1e6:.2f}M</text>')
    out.append(f'<text x="{L + W / 2}" y="{height - 8}" text-anchor="middle" fill="#555">training steps</text>')
    out.append(f'<rect x="{L}" y="{T}" width="{W}" height="{H}" fill="none" stroke="#999"/>')
    for k, (label, s) in enumerate(series):
        c = COLOURS[k % len(COLOURS)]
        d = " ".join(f"{sx(x):.1f},{sy(y):.1f}" for x, y in s)
        out.append(f'<polyline points="{d}" fill="none" stroke="{c}" stroke-width="2"/>')
        lx = width - R - 170 * (len(series) - k)   # legend in the title row, right-aligned
        out.append(f'<rect x="{lx}" y="14" width="12" height="4" fill="{c}"/>')
        out.append(f'<text x="{lx + 18}" y="20">{html.escape(label)}</text>')
    out.append("</svg>")
    return "\n".join(out)


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--run", action="append", required=True, help="results/<run-id> directory (repeatable)")
    ap.add_argument("--tag", action="append", default=[], help="scalar tag to chart (repeatable)")
    ap.add_argument("--out", required=True)
    a = ap.parse_args()
    os.makedirs(a.out, exist_ok=True)
    runs = {os.path.basename(os.path.normpath(r)): load(r) for r in a.run}
    for name, data in runs.items():
        path = os.path.join(a.out, f"scalars-{name}.csv")
        with open(path, "w", newline="") as f:
            w = csv.writer(f)
            w.writerow(["tag", "step", "value"])
            for tag, pts in sorted(data.items()):
                for step, v in pts:
                    w.writerow([tag, step, f"{v:.6g}"])
        print(f"wrote {path} ({len(data)} tags)")
    for tag in a.tag:
        svg = svg_chart(tag, [(n, d.get(tag, [])) for n, d in runs.items() if d.get(tag)])
        if svg is None:
            print(f"no data for {tag}")
            continue
        path = os.path.join(a.out, "chart-" + re.sub(r"[^A-Za-z0-9]+", "-", tag).strip("-") + ".svg")
        with open(path, "w") as f:
            f.write(svg)
        print(f"wrote {path}")


if __name__ == "__main__":
    main()
