"""Summarise a perf.csv produced by PerfProbe on device.

Usage:
    python tools/perf_report.py perf.csv
"""

import csv
import sys
from collections import defaultdict


def pct(values, p):
    if not values:
        return float("nan")
    ordered = sorted(values)
    index = min(int(len(ordered) * p), len(ordered) - 1)
    return ordered[index]


def load(path):
    with open(path, newline="", encoding="utf8") as handle:
        return list(csv.DictReader(handle))


def num(row, key):
    try:
        value = float(row[key])
    except (TypeError, ValueError, KeyError):
        return None
    return None if value < 0 else value


def main(path):
    rows = load(path)
    if not rows:
        print("empty csv")
        return

    samples = defaultdict(list)
    marks = defaultdict(list)
    spikes = defaultdict(list)

    for row in rows:
        scene = row.get("scene", "?")
        kind = row.get("type", "?")
        if kind == "sample":
            samples[scene].append(row)
        elif kind == "mark":
            marks[row.get("label", "?")].append(float(row.get("ms", 0)))
        elif kind == "spike":
            spikes[scene].append(row)

    for scene, scene_rows in samples.items():
        print("=" * 60)
        print(scene, "  (%d samples)" % len(scene_rows))

        def column(key):
            return [v for v in (num(r, key) for r in scene_rows) if v is not None]

        for label, key in [
            ("frame avg ms", "frameAvgMs"),
            ("frame p95 ms", "frameP95Ms"),
            ("frame max ms", "frameMaxMs"),
            ("cpu ms", "cpuMs"),
            ("gpu ms", "gpuMs"),
        ]:
            values = column(key)
            if values:
                print("  %-14s p50=%7.2f  p95=%7.2f  max=%7.2f"
                      % (label, pct(values, 0.5), pct(values, 0.95), max(values)))
            else:
                print("  %-14s (not reported)" % label)

        for label, key in [
            ("draw calls", "drawCalls"),
            ("batches", "batches"),
            ("triangles", "triangles"),
            ("setPass", "setPass"),
        ]:
            values = column(key)
            if values:
                print("  %-14s p50=%9.0f  max=%9.0f" % (label, pct(values, 0.5), max(values)))

        for label, key in [
            ("total used MB", "usedMB"),
            ("reserved MB", "reservedMB"),
            ("texture MB", "textureMB"),
            ("mesh MB", "meshMB"),
            ("GC MB", "gcMB"),
        ]:
            values = column(key)
            if values:
                print("  %-14s peak=%9.1f" % (label, max(values)))

        scene_spikes = spikes.get(scene, [])
        if scene_spikes:
            worst = max(float(r["ms"]) for r in scene_spikes)
            print("  spikes over 20ms: %d, worst %.1f ms" % (len(scene_spikes), worst))
            attributed = defaultdict(int)
            for row in scene_spikes:
                attributed[row.get("label", "-")] += 1
            for label, count in sorted(attributed.items(), key=lambda kv: -kv[1])[:5]:
                print("     after %-28s x%d" % (label, count))

    if marks:
        print("=" * 60)
        print("one-shot timings")
        for label in sorted(marks):
            values = marks[label]
            print("  %-34s n=%-3d  worst=%8.2f ms  median=%8.2f ms"
                  % (label, len(values), max(values), pct(values, 0.5)))


if __name__ == "__main__":
    main(sys.argv[1] if len(sys.argv) > 1 else "perf.csv")
