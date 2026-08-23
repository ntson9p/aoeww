#!/usr/bin/env python3
"""
tools/ai_report.py  (M7-T7)

Alias for tools/balance_report.py: the AI acceptance matrix and the balance matrix are the
same tool pointed at a different question. Kept as a separate name because the plan refers to
both, and because the two will diverge once M11 adds unit-usage and cost-efficiency columns.

Reads the CSV that `simcli ai-battle --csv <file>` writes and prints the report the plan asks
for: pairwise win rates, match-duration distribution, and any desync.

    dotnet run --project sim/SimCli -- ai-battle --p1 germany:captain --p2 france:captain \
        --games 40 --csv out/germany-france.csv
    python tools/balance_report.py out/*.csv

WORKFLOW LAW (plan M11-T1): balance changes edit data/ only, and each change is one commit with
the before/after matrix rows in the message.

AI-vs-AI is a SMOKE TEST for balance, not truth. Human playtests decide feel; this catches
magnitude errors and never-used content.
"""

import csv
import sys
from collections import defaultdict


FLAG_WINRATE = (45.0, 55.0)          # outside this band, flag the pairing
FLAG_DURATION_MIN_MEDIAN = 18        # minutes
FLAG_DURATION_MAX_MEDIAN = 45


def median(values):
    if not values:
        return 0
    ordered = sorted(values)
    mid = len(ordered) // 2
    if len(ordered) % 2:
        return ordered[mid]
    return (ordered[mid - 1] + ordered[mid]) / 2.0


def load(paths):
    rows = []
    for path in paths:
        with open(path, newline="", encoding="utf-8") as handle:
            for row in csv.DictReader(handle):
                row["_source"] = path
                rows.append(row)
    return rows


def main(argv):
    if len(argv) < 2:
        print(__doc__)
        return 1

    rows = load(argv[1:])
    if not rows:
        print("no rows found")
        return 1

    wins = defaultdict(int)
    games = defaultdict(int)
    durations = defaultdict(list)
    desyncs = 0

    for row in rows:
        source = row["_source"]
        games[source] += 1
        if row.get("desync") == "1":
            desyncs += 1
        winner = int(row.get("winner", -1))
        if winner == 0:
            wins[source] += 1
        durations[source].append(int(row.get("minutes", 0)))

    print("=" * 78)
    print("BALANCE MATRIX")
    print("=" * 78)

    problems = []

    for source in sorted(games):
        total = games[source]
        rate = 100.0 * wins[source] / total if total else 0.0
        med = median(durations[source])
        draws = sum(1 for r in rows if r["_source"] == source and int(r.get("winner", -1)) < 0)

        flag = ""
        if not (FLAG_WINRATE[0] <= rate <= FLAG_WINRATE[1]):
            flag += "  [WIN RATE]"
            problems.append("%s: p1 wins %.1f%% (band %.0f-%.0f)" % (source, rate, *FLAG_WINRATE))
        if med and not (FLAG_DURATION_MIN_MEDIAN <= med <= FLAG_DURATION_MAX_MEDIAN):
            flag += "  [DURATION]"
            problems.append("%s: median match %.0f min (band %d-%d)"
                            % (source, med, FLAG_DURATION_MIN_MEDIAN, FLAG_DURATION_MAX_MEDIAN))
        if total and draws * 100.0 / total > 5.0:
            flag += "  [DRAWS]"
            problems.append("%s: %.0f%% draws (M7 DoD allows under 5%%)" % (source, draws * 100.0 / total))

        print("%-40s  %3d games  p1 %5.1f%%  draws %2d  median %2.0f min%s"
              % (source, total, rate, draws, med, flag))

    print()
    if desyncs:
        print("*** %d DESYNC(S). Nothing else in this report matters until that is zero. ***" % desyncs)
        print("    Paired-seed runs diverged: reproduce with the seed in the row and use")
        print("    simcli replay --verify to find the first divergent tick.")
    else:
        print("desyncs: 0")

    print()
    if problems:
        print("FLAGGED:")
        for p in problems:
            print("  - " + p)
        print()
        print("Act on PERSISTENT drift only, with the smallest lever: cost before stats,")
        print("stats before mechanics. Never tune two interacting systems in one commit.")
    else:
        print("nothing flagged")

    return 1 if desyncs else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
