#!/usr/bin/env bash
set +x
set -euo pipefail

if [[ $# -gt 2 ]]; then
    printf 'Usage: %s [EditMode|PlayMode|All] [project-path]\n' "$0" >&2
    exit 2
fi
mode="${1:-All}"
case "${mode,,}" in
    editmode) modes=(EditMode) ;;
    playmode) modes=(PlayMode) ;;
    all) modes=(EditMode PlayMode) ;;
    *) printf 'Test mode must be EditMode, PlayMode, or All.\n' >&2; exit 2 ;;
esac

script_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
project_root="$(cd -- "${2:-${UNITY_PROJECT_PATH:-$script_dir/..}}" && pwd)"
results_root="${UNITY_TEST_RESULTS_DIR:-$project_root/Logs/unity-regression}"
timeout_seconds="${UNITY_TEST_TIMEOUT_SECONDS:-3600}"
stall_seconds="${UNITY_TEST_STALL_SECONDS:-600}"
for value in "$timeout_seconds" "$stall_seconds"; do
    [[ "$value" =~ ^[1-9][0-9]*$ ]] || { printf 'Timeouts must be positive whole seconds.\n' >&2; exit 2; }
done
mkdir -p -- "$results_root"
export SISTERGAME_TEST_TRACE=1 UNITY_NO_CRASH_REPORT=1 UNITY_NO_CLI_INVOKED_TELEMETRY=1 DO_NOT_TRACK=1

# Windows の python3 は Microsoft Store への案内だけのことがあるため、実際に動くものを選ぶ。
py=""
for candidate in python3 python; do
    if "$candidate" -c 'import sys; sys.exit(sys.version_info[0] != 3)' >/dev/null 2>&1; then py="$candidate"; break; fi
done
[[ -n "$py" ]] || { printf 'Python 3 is required.\n' >&2; exit 2; }

if [[ -d "${CAVE_PRIVATE_ASSETS_DIR:-/workspace/.cave-dungeon/private-assets}" && -f "$project_root/tools/ensure_pixel_crushers.py" ]]; then
    "$py" -B "$project_root/tools/ensure_pixel_crushers.py" --download --project "$project_root"
fi

kill_tree() {
    local pid="$1"
    if [[ -r "/proc/$pid/winpid" ]]; then
        taskkill //F //T //PID "$(cat "/proc/$pid/winpid")" >/dev/null 2>&1 || true
    else
        pkill -TERM -P "$pid" 2>/dev/null || true
        kill -TERM "$pid" 2>/dev/null || true
    fi
}

summary() {
    printf '%s\n' "$*"
    if [[ -n "${GITHUB_STEP_SUMMARY:-}" ]]; then printf '%s\n' "$*" >> "$GITHUB_STEP_SUMMARY"; fi
}

status=0
for test_mode in "${modes[@]}"; do
    run_dir="$results_root/$test_mode"
    rm -rf -- "$run_dir"
    mkdir -p -- "$run_dir"
    xml="$run_dir/results.xml"
    editor_log="$run_dir/editor.log"
    : > "$editor_log"

    command_args=(unity test "$project_root" --mode "$test_mode" --output "$xml" --timeout "$timeout_seconds" --non-interactive)
    if [[ -n "${UNITY_TEST_FILTER:-}" ]]; then command_args+=(--filter "$UNITY_TEST_FILTER"); fi
    "${command_args[@]}" -- -logFile "$editor_log" > "$run_dir/cli.log" 2>&1 &
    runner=$!
    stalled=false
    # 1件のテストがこの時間ログを更新しなければ止まったとみなし、ジョブの制限時間を待たずに打ち切る。
    while kill -0 "$runner" 2>/dev/null; do
        sleep 15
        age=$(( $(date +%s) - $(stat -c %Y "$editor_log") ))
        if (( age > stall_seconds )); then
            stalled=true
            kill_tree "$runner"
            break
        fi
    done
    command_status=0
    wait "$runner" || command_status=$?

    last_test="$(grep -o '\[TEST-START\] .*' "$editor_log" | tail -n 1 | cut -d' ' -f2- || true)"
    report="$("$py" - "$xml" "$test_mode" <<'PY'
import pathlib, sys, xml.etree.ElementTree as ET
path, mode = pathlib.Path(sys.argv[1]), sys.argv[2]
if not path.is_file():
    print(f"FAIL|{mode}: no NUnit XML was produced."); raise SystemExit
try:
    root = ET.parse(path).getroot()
except ET.ParseError:
    print(f"FAIL|{mode}: NUnit XML is incomplete or invalid."); raise SystemExit
cases = list(root.iter("test-case"))
failed = [case.get("fullname") for case in cases if case.get("result") == "Failed"]
passed = sum(case.get("result") == "Passed" for case in cases)
ok = root.get("result") == "Passed" and cases and not failed
print(f"{'PASS' if ok else 'FAIL'}|{mode}: {len(cases)} cases, {passed} passed, {len(failed)} failed")
for name in failed[:50]:
    print(f"- {name}")
PY
)"
    verdict="${report%%|*}"
    summary "### ${report#*|}"
    if "$stalled"; then
        summary "Stopped after ${stall_seconds}s without log output. Last started test: ${last_test:-unknown}"
    fi
    if [[ "$verdict" != PASS || "$command_status" != 0 || "$stalled" == true ]]; then
        summary "Artifacts: $run_dir (command exit $command_status)"
        status=1
    fi
done

exit "$status"
