#!/usr/bin/env bash
set -euo pipefail

script_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
scratch="$(mktemp -d)"
trap 'rm -rf -- "$scratch"' EXIT
mkdir -p "$scratch/scripts" "$scratch/cli/bin" "$scratch/project/ProjectSettings"
cp "$script_dir"/run-unity-{performance,tests}.sh "$scratch/scripts/"
cp "$script_dir/../ProjectSettings/ProjectVersion.txt" "$scratch/project/ProjectSettings/"
printf 'exit 0\n' > "$scratch/scripts/setup-codex-unity.sh"

cat > "$scratch/cli/bin/unity" <<'PY'
#!/usr/bin/env python3
import json
import os
import pathlib
import sys
import xml.etree.ElementTree as ET

args = sys.argv[1:]
def option(flag):
    return args[args.index(flag) + 1]

mode = option("--mode")
if mode == "EditMode":
    prefix = "Game.Tests.EditMode.Performance_BaselineBenchmarks."
    name = prefix + "MeasureBaseline"
else:
    prefix = "Game.Tests.PlayMode.SpatialCombat3DPlayTests.CombatProfile_"
    name = prefix + "Fixture"

scenario = os.environ.get("PERFORMANCE_FIXTURE", "success")
result = "Failed" if scenario == "nunit-failure" else "Passed"
run = ET.Element("test-run", result=result, failed=str(int(result == "Failed")))
ET.SubElement(run, "test-case", fullname=name, result=result)
ET.ElementTree(run).write(option("--output"))
assert pathlib.Path(option("-logFile")).name == "editor.log"

if scenario == "normal-tests":
    assert "-perfTestResults" not in args
    sys.exit()

assert args.index("-perfTestResults") > args.index("--")
assert option("--filter") == "^" + prefix.replace(".", r"\.")
if scenario == "missing":
    sys.exit()

path = pathlib.Path(option("-perfTestResults"))
if scenario == "malformed":
    path.write_text("{")
    sys.exit()

if scenario == "mismatched":
    name += "Other"
data = {"Editor": {"Version": "6000.6.8f1"}, "Hardware": {"DeviceName": "fixture-host"}, "Results": [{
    "Name": name, "SampleGroups": [
        {"Name": "Time", "Unit": 2, "Samples": [] if scenario == "empty" else [1, 2, 3]},
        {"Name": "Time.GC()", "Unit": 8, "Samples": [0, 0, 0]},
    ],
}]}
path.write_text(json.dumps(data))
PY
chmod +x "$scratch/cli/bin/unity"

export UNITY_CLI_HOME="$scratch/cli" UNITY_TEST_RESULTS_DIR="$scratch/results"
export UNITY_TEST_TIMEOUT_SECONDS=15 UNITY_TEST_FILTER= UNITY_TEST_RECORD_PERFORMANCE=0
export DISPLAY=:fixture GITHUB_STEP_SUMMARY="$scratch/summary.md"
unset UNITY_TEST_RUN_DIR

bash "$scratch/scripts/run-unity-performance.sh" All "$scratch/project" > "$scratch/output"
benchmark_dirs=("$scratch"/results/Benchmarks.*)
[[ ${#benchmark_dirs[@]} -eq 1 ]]
for mode in EditMode PlayMode; do
    test -s "${benchmark_dirs[0]}/$mode/results.xml"
    test -s "${benchmark_dirs[0]}/$mode/performance.json"
    test -s "${benchmark_dirs[0]}/$mode/performance-summary.md"
done
grep -F 'Unity performance (EditMode)' "$GITHUB_STEP_SUMMARY"
grep -F 'Unity performance (PlayMode)' "$GITHUB_STEP_SUMMARY"
grep -F '| Time | 2 | 1 | 3 | ms | 3 |' "$GITHUB_STEP_SUMMARY"
grep -F 'allocations/iteration' "$GITHUB_STEP_SUMMARY"
if grep -Fq 'fixture-host' "$GITHUB_STEP_SUMMARY"; then
    printf 'Benchmark summary exposed the fixture machine name.\n' >&2
    exit 1
fi

for scenario in missing malformed mismatched empty nunit-failure; do
    if PERFORMANCE_FIXTURE="$scenario" bash "$scratch/scripts/run-unity-performance.sh" EditMode "$scratch/project" \
        > "$scratch/output" 2>&1; then
        printf 'Benchmark unexpectedly passed with fixture %s.\n' "$scenario" >&2
        exit 1
    fi
    if [[ "$scenario" == nunit-failure ]]; then
        grep -Fq '[unity-test] EditMode failed' "$scratch/output"
    else
        grep -Fq 'invalid or missing benchmark results' "$scratch/output"
    fi
done

PERFORMANCE_FIXTURE=normal-tests UNITY_TEST_RESULTS_DIR="$scratch/normal-results" \
    bash "$scratch/scripts/run-unity-tests.sh" EditMode "$scratch/project"
normal_runs=("$scratch"/normal-results/EditMode.*)
[[ ${#normal_runs[@]} -eq 1 ]]
test -s "${normal_runs[0]}/results.xml"

existing_run="$scratch/existing run"
mkdir -- "$existing_run"
printf 'Existing run\n' > "$existing_run/results.xml"
if PERFORMANCE_FIXTURE=normal-tests UNITY_TEST_RUN_DIR="$existing_run" \
    bash "$scratch/scripts/run-unity-tests.sh" EditMode "$scratch/project" > "$scratch/output" 2>&1; then
    printf 'Unity test runner accepted an existing results directory.\n' >&2
    exit 1
fi
grep -Fxq 'Existing run' "$existing_run/results.xml"

if PERFORMANCE_FIXTURE=normal-tests UNITY_TEST_RUN_DIR="$scratch/shared" \
    bash "$scratch/scripts/run-unity-tests.sh" All "$scratch/project" > "$scratch/output" 2>&1; then
    printf 'Unity test runner accepted one run directory for multiple modes.\n' >&2
    exit 1
fi
test ! -e "$scratch/shared"
printf 'Unity performance harness fixtures passed.\n'
