"""制作の入口からも個別コマンドの失敗が伝わることを確認する。"""
from contextlib import redirect_stdout
from io import StringIO
import json
import subprocess
import unittest
from unittest.mock import patch

import cave


class CommandTests(unittest.TestCase):
    @patch("cave.subprocess.run")
    def test_checks_continue_and_keep_failure(self, run):
        run.side_effect = [subprocess.CompletedProcess([], 1, "", "参照抜け"),
                           subprocess.CompletedProcess([], 0, "ok", "")]
        with redirect_stdout(StringIO()) as stdout:
            self.assertEqual(1, cave.main(["check", "--json", "assets", "ui"]))
        data = json.loads(stdout.getvalue())
        self.assertEqual(["assets", "ui"], list(data))
        self.assertEqual(1, data["assets"]["code"])
        self.assertIn("参照抜け", data["assets"]["output"])
        self.assertEqual(0, data["ui"]["code"])
        self.assertIn("--check", run.call_args_list[0].args[0])

    @patch("cave.subprocess.run")
    def test_forwards_arguments_without_shell_or_implicit_apply(self, run):
        run.return_value.returncode = 2
        self.assertEqual(2, cave.main(["master", "patch", "data 1.csv"]))
        self.assertEqual(["patch", "data 1.csv"], run.call_args.args[0][-2:])
        self.assertEqual(run.call_args.kwargs["cwd"], cave.ROOT)
        self.assertNotIn("shell", run.call_args.kwargs)
