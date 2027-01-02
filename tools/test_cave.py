"""制作の入口からも個別コマンドの失敗が伝わることを確認する。"""
from contextlib import redirect_stdout
from io import StringIO
import json
import subprocess
import unittest
from unittest.mock import patch

import cave
from combat_trace import summarize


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

    @patch("cave.subprocess.run")
    def test_analysis_commands_require_explicit_invocation(self, run):
        run.return_value = subprocess.CompletedProcess([], 0, "", "")
        for name, script in (("trace", "combat_trace.py"), ("regression", "asset_regression.py"),
                             ("feel", "action_feel.py")):
            self.assertNotIn(name, cave.COMMANDS)
            self.assertEqual(0, cave.main([name, "sample", "--json"]))
            self.assertEqual(["tools/" + script, "sample", "--json"], run.call_args.args[0][-3:])


class TraceSummaryTests(unittest.TestCase):
    def test_marker_traces_one_input_with_its_derived_hits_only_up_to_the_marker(self):
        data = dict(session="a", scenario="training", dropped=0, rows=[
            dict(kind="Input", request=1, reason="Attack", generation=1),
            dict(kind="Started", request=1, instance=17),
            dict(kind="Input", request=2, reason="Dodge", generation=1),
            dict(kind="Rejected", request=2, reason="Stamina"),
            dict(kind="Derived", request=1, instance=18, parent=17),
            dict(kind="Damage", request=1, instance=18, target=8, targetGeneration=3, hpLost=2),
            dict(kind="Marker", request=0, reason="回避できない"),
            dict(kind="Damage", request=1, instance=18, target=8, targetGeneration=4, hpLost=1)])
        r = summarize(data, marker=6)
        self.assertEqual(2, r["detail"]["request"])
        self.assertEqual([2, 3], [row["index"] for row in r["detail"]["rows"]])
        self.assertEqual("Stamina", r["detail"]["rows"][-1]["reason"])
        r = summarize(data, marker=6, request=1)
        self.assertEqual([0, 1, 4, 5], [row["index"] for row in r["detail"]["rows"]])
        self.assertEqual(3, r["detail"]["rows"][-1]["targetGeneration"])
        self.assertEqual(1, r["detail"]["rows"][-2]["request"])
        self.assertNotIn("index", data["rows"][0])

    def test_marker_cannot_guess_an_input_from_a_dropped_prefix(self):
        data = dict(session="a", scenario="training", dropped=2, rows=[
            dict(kind="Started", request=7, instance=1), dict(kind="Marker", reason="遅い")])
        for args in (dict(marker=1), dict(marker=0), dict(marker=-1), dict(request=7),
                     dict(request=100), dict(marker=2)):
            with self.subTest(args=args), self.assertRaises(ValueError):
                summarize(data, **args)

    def test_observed_requests_and_attack_outcomes_have_separate_denominators(self):
        data = dict(session="test", scenario="drill", dropped=0, rows=[])
        def event(request, kind, **fields):
            data["rows"].append(dict(kind=kind, request=request, generation=1, **fields))
        for i in range(1, 7):
            event(i, "Input", reason="Dodge" if i == 2 else "Attack", realtime=10.)
        event(1, "Rejected", reason="Stamina")
        event(2, "Discarded", reason="Expired")
        event(3, "Started", instance=10, realtime=10.01)
        event(3, "Interrupted", instance=10, reason="Flinch")
        for i in (4, 5):
            event(i, "Started", instance=i, realtime=10.02)
            event(i, "PhaseChanged", instance=i, phase="Active")
        event(4, "Derived", instance=100, parent=4)
        for target in (8, 9):
            event(4, "Damage", instance=100, target=target, targetGeneration=1, hpLost=2)
            event(4, "Damage", instance=100, target=target, targetGeneration=1, hpLost=5)
        event(5, "Damage", instance=5, target=9, targetGeneration=1, guard="Guarded", hpLost=0, mpLost=1)
        event(6, "Marker", reason="one")
        r = summarize(data)
        self.assertEqual("3/6", r["started"])
        self.assertEqual("2/3", r["contact"])
        self.assertEqual("1/3", r["hpLoss"])
        self.assertEqual("2/2", r["activeContact"])
        self.assertEqual([3], r["interruptedBeforeActive"])
        self.assertEqual([5], r["guarded"])
        self.assertEqual([5], r["mpOnly"])
        self.assertEqual([6], r["unresolved"])
        self.assertEqual([2], r["discarded"]["Expired"])
        self.assertEqual([1], r["rejected"]["Stamina"])
        self.assertEqual(20, r["latencyMs"]["median"])
        self.assertEqual("one", r["markers"][0]["reason"])

    def test_missing_prefix_cannot_be_a_success_rate(self):
        data = dict(session="test", scenario="drill", dropped=2, rows=[dict(request=1, kind="Started")])
        r = summarize(data)
        self.assertIsNone(r["started"])
        self.assertEqual(2, r["dropped"])
        self.assertEqual([1], r["missingInputs"])

    def test_two_links_to_one_input_do_not_count_as_two_starts(self):
        data = dict(session="test", scenario="late-dodge", dropped=0, rows=[
            dict(kind="Input", reason="Dodge", request=1),
            dict(kind="Started", request=1, instance=1),
            dict(kind="Started", request=1, instance=2)])
        result = summarize(data)
        self.assertEqual("1/1", result["started"])
        self.assertIsNone(result["contact"])
        self.assertIsNone(result["latencyMs"])
