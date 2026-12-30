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

    @patch("cave.subprocess.run")
    def test_promote_only_runs_explicitly_and_is_not_part_of_check(self, run):
        run.return_value.returncode = 0
        self.assertEqual(0, cave.main(["promote", "test", "Assets/Blue metal.mat", "--json"]))
        self.assertEqual(["tools/asset_promote.py", "test", "Assets/Blue metal.mat", "--json"],
                         run.call_args.args[0][-4:])
        self.assertNotIn("promote", cave.COMMANDS)

    @patch("cave.subprocess.run")
    def test_rehearsal_requires_an_explicit_command_but_combat_is_checked(self, run):
        self.assertIn("combat", cave.COMMANDS)
        self.assertNotIn("rehearse", cave.COMMANDS)
        run.return_value.returncode = 0
        self.assertEqual(0, cave.main(["rehearse", "--swap", "id", "Assets/A.mat"]))
        self.assertEqual(["tools/rehearse_assets.py", "--swap", "id", "Assets/A.mat"],
                         run.call_args.args[0][-4:])

    @patch("cave.subprocess.run")
    def test_inventory_check_does_not_update_the_list(self, run):
        run.return_value = subprocess.CompletedProcess([], 1, "未登録", "")
        with redirect_stdout(StringIO()):
            self.assertEqual(1, cave.main(["check", "inventory"]))
        self.assertEqual("tools/asset_inventory.py", run.call_args.args[0][-1])
        cave.main(["inventory", "--write"])
        self.assertEqual(["tools/asset_inventory.py", "--write"], run.call_args.args[0][-2:])
