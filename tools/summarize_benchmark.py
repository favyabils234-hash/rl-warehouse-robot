#!/usr/bin/env python3
"""Summarise benchmark CSV files written by benchmark_parallel.py into a Markdown table.

Rows with the same (num_envs, num_areas, env build) setting are grouped; repeated runs
(different seeds) are shown as mean and min-max. Speed-up is relative to 1 process x 1 area.

Usage: python tools/summarize_benchmark.py [--window main] docs/evidence/stage6/benchmark-*.csv
  --window main   use only rows whose "window" column is "main" (the evidence CSVs mark
                  runs from the early, slower time window as "early"; see stage-06 guide)
"""
import csv
import sys
from collections import OrderedDict


def main(args):
    window = None
    if args[:1] == ["--window"]:
        window, args = args[1], args[2:]
    groups = OrderedDict()
    for path in args:
        with open(path) as f:
            for r in csv.DictReader(f):
                if window and r.get("window", window) != window:
                    continue
                key = (r["label"].split("_s")[0].split("_")[0], int(r["num_envs"]), int(r["num_areas"]))
                groups.setdefault(key, []).append(r)

    base = None
    for (name, e, a), rows in groups.items():
        if e == 1 and a == 1:
            base = sum(float(r["steps_per_s"]) for r in rows) / len(rows)

    print("| Setting | Processes × areas | Robots | Runs | Steps/s mean (min–max) | Speed-up vs 1×1 | "
          "CPU cores mean (p95) | of which Unity | RAM mean / peak (MB) | Unity processes | Swap change (MB) |")
    print("|---|---|---|---|---|---|---|---|---|---|---|")
    for (name, e, a), rows in groups.items():
        rates = [float(r["steps_per_s"]) for r in rows]
        mean = sum(rates) / len(rates)
        cores = sum(float(r["cpu_cores_mean"]) for r in rows) / len(rows)
        p95 = max(float(r["cpu_cores_p95"]) for r in rows)
        unity = sum(float(r["cpu_cores_unity_mean"]) for r in rows) / len(rows)
        ram = sum(float(r["rss_mean_mb"]) for r in rows) / len(rows)
        peak = max(float(r["rss_peak_mb"]) for r in rows)
        procs = max(int(r["unity_processes_max"]) for r in rows)
        swap = max(float(r["swap_after_mb"]) - float(r["swap_before_mb"]) for r in rows)
        bad = [r["label"] for r in rows if r["exit_code"] != "0" or r["final_step"] != "60000"]
        spread = f"{mean:.0f} ({min(rates):.0f}–{max(rates):.0f})" if len(rates) > 1 else f"{mean:.0f}"
        speed = f"{mean / base:.2f}×" if base else "–"
        note = f" ⚠ {', '.join(bad)} incomplete" if bad else ""
        print(f"| {name}{note} | {e} × {a} | {e * a} | {len(rows)} | {spread} | {speed} | {cores:.2f} ({p95:.2f}) | "
              f"{unity:.2f} | {ram:.0f} / {peak:.0f} | {procs} | {swap:+.0f} |")


if __name__ == "__main__":
    main(sys.argv[1:])
