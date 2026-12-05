#!/usr/bin/env bash
set +x
set -euo pipefail
umask 077

if [[ $# -gt 2 ]]; then
    printf 'Usage: %s [EditMode|PlayMode|All] [project-path]\n' "$0" >&2
    exit 2
fi

mode="${1:-All}"
case "${mode,,}" in
    editmode) modes=(EditMode) ;;
    playmode) modes=(PlayMode) ;;
    all) modes=(EditMode PlayMode) ;;
    *) printf 'Performance test mode must be EditMode, PlayMode, or All.\n' >&2; exit 2 ;;
esac

script_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
project_root="$(cd -- "${2:-${UNITY_PROJECT_PATH:-$script_dir/..}}" && pwd)"
results_root="${UNITY_TEST_RESULTS_DIR:-${TMPDIR:-/tmp}/sistergame-unity-performance}"
mkdir -p -- "$results_root"
results_root="$(cd -- "$results_root" && pwd)"
report_root="$(mktemp -d "$results_root/Benchmarks.XXXXXXXX")"
printf '[unity-performance] Run artifacts: %s\n' "$report_root"

status=0
for test_mode in "${modes[@]}"; do
    case "$test_mode" in
        EditMode) filter='^Game\.Tests\.EditMode\.Performance_BaselineBenchmarks\.' ;;
        PlayMode) filter='^Game\.Tests\.PlayMode\.SpatialCombat3DPlayTests\.CombatProfile_' ;;
    esac

    if ! UNITY_TEST_FILTER="$filter" UNITY_TEST_RECORD_PERFORMANCE=1 UNITY_TEST_RESULTS_DIR="$report_root" \
        bash "$script_dir/run-unity-tests.sh" "$test_mode" "$project_root"; then
        status=1
        continue
    fi

    run_dirs=("$report_root/$test_mode."*)
    run_dir="${run_dirs[0]}"
    if python3 - "$run_dir" "$test_mode" <<'PY'
import json
import math
import pathlib
import statistics
import sys
import xml.etree.ElementTree as ET

run_dir = pathlib.Path(sys.argv[1])
test_mode = sys.argv[2]
units = ("ns", "µs", "ms", "s", "B", "KB", "MB", "GB", "—")

try:
    with (run_dir / "performance.json").open(encoding="utf-8") as source:
        run = json.load(source)
    cases = ET.parse(run_dir / "results.xml").iter("test-case")
    passed = {case.attrib["fullname"] for case in cases if case.get("result") == "Passed"}
    results = run["Results"]
    names = [result["Name"] for result in results]
    if not names or len(names) != len(passed) or set(names) != passed:
        raise ValueError("performance measurement names do not match the passed NUnit tests")

    report = [f"## Unity performance ({test_mode})", "", f"Unity {run['Editor']['Version']}", "",
              "Timings are recorded for comparison. Existing NUnit assertions determine test success.", "",
              "| Benchmark | Sample group | Median | Min | Max | Unit | Samples |",
              "| --- | --- | ---: | ---: | ---: | --- | ---: |"]
    for result in results:
        name = result["Name"].rsplit(".", 1)[-1]
        groups = result["SampleGroups"]
        if not isinstance(groups, list) or not groups:
            raise ValueError(f"{name} has no sample groups")
        for group in groups:
            label = group["Name"]
            samples = group["Samples"]
            unit = group["Unit"]
            if type(unit) is not int or not 0 <= unit < len(units):
                raise ValueError(f"{name}/{label} has an invalid sample unit")
            if not isinstance(samples, list) or not samples or not all(
                type(sample) in (int, float) and math.isfinite(sample) for sample in samples
            ):
                raise ValueError(f"{name}/{label} has missing or invalid samples")
            unit_label = "allocations/iteration" if label.endswith(".GC()") and unit == 8 else units[unit]
            report.append(f"| {name} | {label} | {statistics.median(samples):.5g} | {min(samples):.5g} | "
                          f"{max(samples):.5g} | {unit_label} | {len(samples)} |")

    report_path = run_dir / "performance-summary.md"
    report_path.write_text("\n".join(report) + "\n", encoding="utf-8")
except (OSError, ValueError, TypeError, KeyError, OverflowError, ET.ParseError) as error:
    raise SystemExit(f"[unity-performance] {test_mode} produced invalid or missing benchmark results ({error}).")
PY
    then
        summary="$run_dir/performance-summary.md"
        cat "$summary"
        if [[ -n "${GITHUB_STEP_SUMMARY:-}" ]]; then
            cat "$summary" >> "$GITHUB_STEP_SUMMARY"
            printf '\n' >> "$GITHUB_STEP_SUMMARY"
        fi
    else
        status=1
    fi
done

exit "$status"
