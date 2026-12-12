"""Compare error entries within one Unity Pipeline console session."""
import json
import os
import subprocess
import sys


def console(command, *args):
    result = subprocess.run(
        ["unity", "command", "console", command, "--project-path", os.getcwd(),
         "--format", "json", "--result-only", *args],
        capture_output=True, check=True, timeout=35,
    )
    data = json.loads(result.stdout)
    state = data["groundTruth"]
    if state["compiling"] is not False or state["compilationFailed"] is not False:
        raise ValueError("compilation incomplete or failed")
    if not data["session"] or type(data["cursor"]) is not int:
        raise ValueError("invalid cursor")
    return data


def check():
    if sys.argv[1:] == ["--baseline"]:
        data = console("status")
        print(json.dumps([data["session"], data["cursor"]]))
        return
    path = json.load(sys.stdin)["tool_input"]["file_path"]
    if not path.lower().endswith(".cs"):
        return
    session, cursor = json.loads(os.environ["UNITY_CONSOLE_CURSOR"])
    if type(cursor) is not int or cursor < 0:
        raise ValueError("invalid baseline")
    data = console("get", "--", "--since", str(cursor), "--level", "error")
    if (data["session"] != session or data["cursor"] < cursor
            or data["dropped"] is not False or data["reset"] is not False
            or not isinstance(data["entries"], list)):
        raise ValueError("console history unavailable")
    if data["entries"]:
        print(f'Unity Console: {len(data["entries"])} new error(s) after editing {path}.', file=sys.stderr)
        if strict:
            sys.exit(2)


strict = os.getenv("UNITY_HOOK_PHASE") == "error"
try:
    check()
except (ValueError, KeyError, TypeError, AttributeError, OSError, subprocess.SubprocessError) as exc:
    if strict:
        print(f"Unity Console: cannot verify changes ({exc}).", file=sys.stderr)
        sys.exit(2)
