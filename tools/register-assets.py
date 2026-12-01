#!/usr/bin/env python3
"""Register a current project's asset with the feature DB CLI."""
from pathlib import Path
import subprocess
import sys


def main(args):
    command = "python tools/feature-db.py add-asset ID FEATURE TYPE DESCRIPTION [--path PATH] [--target OBJECT COMPONENT PROPERTY]"
    if not args or args in (["--help"], ["-h"]):
        print(command, file=sys.stdout if args else sys.stderr)
        return 0 if args else 2
    tool = Path(__file__).with_name("feature-db.py")
    return subprocess.run([sys.executable, str(tool), "add-asset", *args]).returncode


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
