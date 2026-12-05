#!/usr/bin/env python3
"""Report selected Unity performance rules as GitHub Actions warnings."""

import argparse
import json
from pathlib import Path
import subprocess
import sys


RULES = (
    "CS-PERF-NONALLOC-001",
    "CS-PERF-NONALLOC-002",
    "CS-PERF-SCENE-SEARCH-001",
)


def escape_annotation(value: str, *, property_value: bool = False) -> str:
    escaped = value.replace("%", "%25").replace("\r", "%0D").replace("\n", "%0A")
    if property_value:
        escaped = escaped.replace(":", "%3A").replace(",", "%2C")
    return escaped


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("base")
    parser.add_argument("head")
    args = parser.parse_args()

    lint = Path(__file__).resolve().with_name("lint_check.py")
    diff = f"{args.base}...{args.head}"
    for rule in RULES:
        result = subprocess.run(
            [sys.executable, str(lint), "--phase", "warn", "--rule", rule, "--diff", diff],
            stdout=subprocess.PIPE,
            encoding="utf-8",
        )
        if result.returncode != 0:
            return result.returncode

        for finding in json.loads(result.stdout)["findings"]:
            path = escape_annotation(finding["file"], property_value=True)
            title = escape_annotation(finding["pattern_id"], property_value=True)
            message = finding["message"]
            if hint := finding.get("hint"):
                message = f"{message} {hint}"
            print(f"::warning file={path},line={finding['line']},title={title}::{escape_annotation(message)}")
    return 0


if __name__ == "__main__":
    if sys.platform == "win32":
        sys.stdout.reconfigure(encoding="utf-8")
    sys.exit(main())
