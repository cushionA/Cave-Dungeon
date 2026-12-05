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

bash "$scratch/scripts/run-unity-performance.sh" All "$scratch/project" > "$scratch/output"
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

PERFORMANCE_FIXTURE=normal-tests bash "$scratch/scripts/run-unity-tests.sh" EditMode "$scratch/project"
printf 'Unity performance harness fixtures passed.\n'
