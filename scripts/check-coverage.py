#!/usr/bin/env python3
"""Fail CI when .NET test coverage is below the thresholds.

coverlet's collector writes one Cobertura report per test project and never fails a build.
This merges the reports given (a line counts as covered if any report covered it; a branch
line takes its best coverage), prints the totals and the weakest files, and exits 1 when
line or branch coverage is below the minimum.

    python3 scripts/check-coverage.py --min-line 90 --min-branch 90 coverage/**/coverage.cobertura.xml
"""
from __future__ import annotations

import argparse
import glob
import re
import sys
import xml.etree.ElementTree as ET

CONDITION = re.compile(r"\((\d+)/(\d+)\)")


def merge(paths: list[str]) -> dict[str, dict[int, tuple[bool, int, int]]]:
    """filename -> line -> (covered, branches covered, branches total)."""
    files: dict[str, dict[int, tuple[bool, int, int]]] = {}
    for path in paths:
        root = ET.parse(path).getroot()
        for cls in root.iter("class"):
            lines = files.setdefault(cls.get("filename", "?"), {})
            for line in cls.iter("line"):
                number = int(line.get("number", "0"))
                covered = int(line.get("hits", "0")) > 0
                taken, total = 0, 0
                if line.get("branch") == "True":
                    match = CONDITION.search(line.get("condition-coverage", ""))
                    if match:
                        taken, total = int(match.group(1)), int(match.group(2))
                was_covered, was_taken, was_total = lines.get(number, (False, 0, 0))
                lines[number] = (covered or was_covered, max(taken, was_taken), max(total, was_total))
    return files


def rate(hit: int, total: int) -> float:
    return 100.0 * hit / total if total else 100.0


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--min-line", type=float, default=90.0)
    parser.add_argument("--min-branch", type=float, default=90.0)
    parser.add_argument("--show", type=int, default=10, help="how many of the weakest files to list")
    parser.add_argument("reports", nargs="+", help="Cobertura files or glob patterns")
    args = parser.parse_args()

    paths = sorted({p for pattern in args.reports for p in glob.glob(pattern, recursive=True)})
    if not paths:
        print(f"No coverage reports match {args.reports}", file=sys.stderr)
        return 1

    files = merge(paths)
    summary = []
    for name, lines in files.items():
        hit = sum(covered for covered, _, _ in lines.values())
        taken = sum(t for _, t, _ in lines.values())
        branches = sum(b for _, _, b in lines.values())
        summary.append((name, hit, len(lines), taken, branches))

    line_rate = rate(sum(s[1] for s in summary), sum(s[2] for s in summary))
    branch_rate = rate(sum(s[3] for s in summary), sum(s[4] for s in summary))

    print(f"Coverage from {len(paths)} report(s), {len(files)} file(s):")
    print(f"  lines    {line_rate:6.2f}%  (minimum {args.min_line:g}%)")
    print(f"  branches {branch_rate:6.2f}%  (minimum {args.min_branch:g}%)")

    weakest = sorted(summary, key=lambda s: (rate(s[1], s[2]), rate(s[3], s[4])))[: args.show]
    if weakest:
        print("Weakest files (lines, branches):")
        for name, hit, total, taken, branches in weakest:
            print(f"  {rate(hit, total):6.1f}%  {rate(taken, branches):6.1f}%  {name}")

    failed = line_rate < args.min_line or branch_rate < args.min_branch
    if failed:
        print("Coverage is below the minimum.", file=sys.stderr)
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
