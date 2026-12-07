#!/usr/bin/env python3
"""Parallel-training benchmark for the warehouse environment (Stage 6).

Runs `mlagents-learn` once with a given --num-areas / --num-envs setting and measures:
  * training throughput: steps per second, from the trainer's own summary lines
    ("Step: N. Time Elapsed: T s"), fitted by least squares over all summaries after the
    first one, so start-up (Unity launch, connection, first episode) is excluded;
  * CPU use: cores in use by the trainer and all Unity players, from the change in each
    process's cumulative CPU time (ps TIME), sampled every second;
  * memory: resident memory (RSS) of the trainer and the players, peak and mean;
  * swap: system swap in use before and after the run (growth means memory pressure).

Uses only the Python standard library and macOS `ps` / `sysctl` (no extra packages).
Results are appended to a CSV file; the trainer output goes to a log file.

Example:
  python tools/benchmark_parallel.py --label A8 --num-areas 8 --num-envs 1 \
      --config config/archive/stage6/S6_benchmark.yaml --env builds/warehouse/WarehouseTraining.app \
      --out-csv docs/evidence/stage6/benchmark.csv --log-dir logs/stage6
"""
import argparse
import csv
import os
import re
import signal
import subprocess
import sys
import threading
import time

STEP_RE = re.compile(r"Step: (\d+)\. Time Elapsed: ([\d.]+) s\.")


def cpu_seconds(text):
    """Parse ps TIME ('m:ss.cc', 'h:mm:ss' or 'd-hh:mm:ss') into seconds."""
    days = 0
    if "-" in text:
        d, text = text.split("-", 1)
        days = int(d)
    parts = [float(p) for p in text.split(":")]
    secs = 0.0
    for p in parts:
        secs = secs * 60 + p
    return days * 86400 + secs


def process_table():
    """pid -> (ppid, cpu_seconds, rss_kb, command) for every process."""
    out = subprocess.run(["ps", "-A", "-o", "pid=,ppid=,time=,rss=,comm="],
                         capture_output=True, text=True).stdout
    table = {}
    for line in out.splitlines():
        f = line.split(None, 4)
        if len(f) < 5:
            continue
        try:
            table[int(f[0])] = (int(f[1]), cpu_seconds(f[2]), int(f[3]), f[4])
        except ValueError:
            continue
    return table


def descendants(table, root):
    found, frontier = {root}, [root]
    while frontier:
        p = frontier.pop()
        for pid, (ppid, *_rest) in table.items():
            if ppid == p and pid not in found:
                found.add(pid)
                frontier.append(pid)
    return found


def swap_used_mb():
    out = subprocess.run(["sysctl", "-n", "vm.swapusage"], capture_output=True, text=True).stdout
    m = re.search(r"used = ([\d.]+)M", out)
    return float(m.group(1)) if m else float("nan")


def fit_rate(points):
    """Least-squares slope (steps per second) through (time, step) points."""
    if len(points) < 2:
        return float("nan")
    n = len(points)
    mt = sum(t for t, _ in points) / n
    ms = sum(s for _, s in points) / n
    num = sum((t - mt) * (s - ms) for t, s in points)
    den = sum((t - mt) ** 2 for t, _ in points)
    return num / den if den > 0 else float("nan")


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--label", required=True)
    ap.add_argument("--num-areas", type=int, required=True)
    ap.add_argument("--num-envs", type=int, default=1)
    ap.add_argument("--config", required=True)
    ap.add_argument("--env", required=True)
    ap.add_argument("--seed", type=int, default=1)
    ap.add_argument("--out-csv", required=True)
    ap.add_argument("--log-dir", default="logs/stage6")
    ap.add_argument("--results-dir", default="logs/stage6/results")
    ap.add_argument("--time-scale", type=float, default=None,
                    help="Optional --time-scale for the Unity players (ML-Agents default: 20)")
    ap.add_argument("--sample-interval", type=float, default=1.0)
    ap.add_argument("--mlagents-learn", default=os.path.expanduser("~/miniforge3/envs/mlagents/bin/mlagents-learn"))
    a = ap.parse_args()

    os.makedirs(a.log_dir, exist_ok=True)
    os.makedirs(os.path.dirname(a.out_csv) or ".", exist_ok=True)
    run_id = f"S6_bench_{a.label}"
    log_path = os.path.join(a.log_dir, f"{run_id}.log")
    cmd = [a.mlagents_learn, a.config, "--env", a.env, "--run-id", run_id,
           "--num-areas", str(a.num_areas), "--num-envs", str(a.num_envs),
           "--no-graphics", "--seed", str(a.seed), "--force", "--results-dir", a.results_dir]
    if a.time_scale is not None:
        cmd += ["--time-scale", str(a.time_scale)]

    swap_before = swap_used_mb()
    t0 = time.time()
    log = open(log_path, "w")
    proc = subprocess.Popen(cmd, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, bufsize=1)

    # A reader thread copies trainer output to the log and collects (time, step) points.
    points = []

    def reader():
        for line in proc.stdout:
            log.write(line)
            log.flush()
            m = STEP_RE.search(line)
            if m:
                points.append((float(m.group(2)), int(m.group(1))))

    rt = threading.Thread(target=reader, daemon=True)
    rt.start()
    last_cpu, last_t = {}, None
    cores_samples, unity_cores_samples, rss_samples, unity_counts = [], [], [], []
    peak_rss_mb = 0.0
    try:
        while True:
            table = process_table()
            now = time.time()
            tree = descendants(table, proc.pid) if proc.pid in table else set()
            cpu = {pid: table[pid][1] for pid in tree}
            if last_t is not None and points:  # sample CPU only once training is under way
                dt = now - last_t
                total = sum(max(0.0, cpu[p] - last_cpu.get(p, cpu[p])) for p in cpu) / dt
                unity = sum(max(0.0, cpu[p] - last_cpu.get(p, cpu[p])) for p in cpu
                            if "WarehouseRobot" in table[p][3] or "Unity" in table[p][3]) / dt
                rss = sum(table[p][2] for p in tree) / 1024.0
                cores_samples.append(total)
                unity_cores_samples.append(unity)
                rss_samples.append(rss)
                peak_rss_mb = max(peak_rss_mb, rss)
                unity_counts.append(sum(1 for p in tree if "WarehouseRobot" in table[p][3]))
            last_cpu, last_t = cpu, now
            if proc.poll() is not None:
                rt.join(timeout=10)
                break
            time.sleep(a.sample_interval)
    except KeyboardInterrupt:
        proc.send_signal(signal.SIGINT)
        proc.wait()
        raise
    finally:
        log.close()

    wall = time.time() - t0
    swap_after = swap_used_mb()
    steady = points[1:]
    rate = fit_rate(steady)

    def mean(xs):
        return sum(xs) / len(xs) if xs else float("nan")

    row = {
        "label": a.label,
        "num_envs": a.num_envs,
        "num_areas": a.num_areas,
        "agents": a.num_envs * a.num_areas,
        "exit_code": proc.returncode,
        "final_step": points[-1][1] if points else 0,
        "trainer_elapsed_s": round(points[-1][0], 1) if points else float("nan"),
        "wall_s": round(wall, 1),
        "steps_per_s": round(rate, 1),
        "steps_per_s_per_agent": round(rate / (a.num_envs * a.num_areas), 1),
        "summaries_used": len(steady),
        "cpu_cores_mean": round(mean(cores_samples), 2),
        "cpu_cores_unity_mean": round(mean(unity_cores_samples), 2),
        "cpu_cores_p95": round(sorted(cores_samples)[int(0.95 * (len(cores_samples) - 1))], 2) if cores_samples else float("nan"),
        "rss_mean_mb": round(mean(rss_samples)),
        "rss_peak_mb": round(peak_rss_mb),
        "unity_processes_max": max(unity_counts) if unity_counts else 0,
        "swap_before_mb": round(swap_before),
        "swap_after_mb": round(swap_after),
        "time_scale": a.time_scale if a.time_scale is not None else 20,
        "seed": a.seed,
    }
    new = not os.path.exists(a.out_csv)
    with open(a.out_csv, "a", newline="") as f:
        w = csv.DictWriter(f, fieldnames=list(row))
        if new:
            w.writeheader()
        w.writerow(row)
    print(" ".join(f"{k}={v}" for k, v in row.items()))
    return 0 if proc.returncode == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
