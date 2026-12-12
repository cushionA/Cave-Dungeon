import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest


@unittest.skipUnless(os.name == "posix", "Bash hook with POSIX command doubles")
class ConsoleHookTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        folder = Path(temp.name)
        (folder / "python").symlink_to(sys.executable)
        for tool, script in {
            "python3": "exit 49",
            "unity": """[ "$REPLY_JSON" != "{}" ] || exit 1
            case "$*" in
                *'console status '*|*'console get '*'-- --since 7 --level error') echo "$REPLY_JSON" ;;
                *) exit 1 ;;
            esac""",
        }.items():
            path = folder / tool
            path.write_text("#!/bin/sh\n" + script + "\n")
            path.chmod(0o755)
        self.env = dict(os.environ, PATH=str(folder) + ":" + os.environ["PATH"],
                        UNITY_CLI_HOME="", UNITY_HOOK_PHASE="error",
                        UNITY_CONSOLE_CURSOR='["same", 7]')
        self.data = dict(session="same", cursor=7, entries=[], counts={"error": 8},
                         dropped=False, reset=False,
                         groundTruth=dict(compiling=False, compilationFailed=False))

    def hook(self, *args, path="Test.cs"):
        return subprocess.run(
            ["bash", ".claude/hooks/unity-console-check.sh", *args],
            cwd=Path(__file__).resolve().parents[1],
            input=json.dumps({"tool_input": {"file_path": path}}),
            env=dict(self.env, REPLY_JSON=json.dumps(self.data)),
            capture_output=True, text=True,
        )

    def test_stub_fallback_and_existing_errors(self):
        baseline = self.hook("--baseline")
        self.assertEqual(json.loads(baseline.stdout), ["same", 7])
        self.assertEqual(self.hook().returncode, 0)

    def test_new_errors(self):
        self.data.update(cursor=8, entries=[{"level": "error"}])
        self.assertEqual(self.hook().returncode, 2)
        self.env["UNITY_HOOK_PHASE"] = "warn"
        result = self.hook()
        self.assertEqual(result.returncode, 0)
        self.assertIn("1 new error", result.stderr)

    def test_incomplete_history(self):
        for change in (dict(session="other"), dict(reset=True), dict(dropped=True),
                       dict(cursor=6), dict(groundTruth=None),
                       dict(groundTruth=dict(compiling=True))):
            with self.subTest(change=change):
                original = self.data
                self.data = dict(original, **change)
                self.assertEqual(self.hook().returncode, 2)
                self.data = original

    def test_unavailable_editor(self):
        self.data = {}
        self.assertEqual(self.hook(path="readme.md").returncode, 0)
        self.assertEqual(self.hook().returncode, 2)
        self.env["UNITY_HOOK_PHASE"] = "warn"
        result = self.hook()
        self.assertEqual((result.returncode, result.stderr), (0, ""))
