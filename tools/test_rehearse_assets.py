"""一時プロジェクトで本物の交換・復元を実行し、Unity と静的検査だけを置き換える。"""

from contextlib import redirect_stderr, redirect_stdout
import io
import json
from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest.mock import patch

import asset_promote as promote
import rehearse_assets as rehearsal


class RehearsalTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name).resolve()
        self.manifest = self.root / promote.MANIFEST
        self.manifest.parent.mkdir()
        self.manifest.write_text("initial")
        (self.root / "Assets").mkdir()
        self.args = ["--test-filter", "AuthoredSentinel_.*", "--json"]
        for key in ("A", "B"):
            self.args.extend(["--swap", key, f"Assets/New{key}.anim"])
            for name in ("PLACEHOLDER_" + key, "New" + key):
                path = self.root / "Assets" / (name + ".anim")
                path.write_text(name)
                Path(str(path) + ".meta").write_text(name + "-meta")
        self.before = self.snapshot()
        self.mock(rehearsal, "ROOT", self.root)
        self.mock(promote, "prepare", side_effect=self.prepare)
        self.run_command = self.mock(subprocess, "run", return_value=subprocess.CompletedProcess([], 0, "passed", ""))

    def mock(self, *args, **kwargs):
        handle = patch.object(*args, **kwargs)
        self.addCleanup(handle.stop)
        return handle.start()

    def snapshot(self):
        return {p: p.read_bytes() for folder in (self.root / "Assets", self.manifest.parent)
                for p in folder.rglob("*") if p.is_file()}

    def prepare(self, root, key, candidate):
        self.assertEqual(root, self.root)
        old = f"Assets/PLACEHOLDER_{key}.anim"
        summary = dict(id=key, source=old, candidate=str(candidate), destination=f"Assets/{key}.anim")
        manifest = self.manifest.read_text()
        return dict(project=str(root), summary=summary, before=(root / old).read_text(),
                    after=(root / candidate).read_text(), meta=(root / (old + ".meta")).read_text(),
                    manifest=manifest, updated=manifest + key,
                    watch={str(candidate): promote.asset_impact.fingerprint(root / candidate)})

    def invoke(self, run=True):
        with redirect_stdout(io.StringIO()) as out:
            status = rehearsal.main(self.args + (["--run"] if run else []))
        result = json.loads(out.getvalue())
        self.assertEqual(status, int(bool(result["errors"])), result)
        return result

    def test_dry_run_never_writes_or_runs_tests(self):
        self.assertEqual(len(self.invoke(False)["swaps"]), 2)
        self.assertEqual(self.before, self.snapshot())
        self.assertFalse((self.root / promote.JOURNAL).exists())
        self.run_command.assert_not_called()
        with redirect_stderr(io.StringIO()), self.assertRaises(SystemExit):
            rehearsal.main(self.args + ["--r"])

    def test_success_uses_current_manifest_and_reverse_restore(self):
        def inspect(command, **options):
            self.assertEqual("initialAB", self.manifest.read_text())
            self.assertEqual(self.root, options["cwd"])
            self.assertEqual("NewA", (self.root / "Assets/A.anim").read_text())
            return subprocess.CompletedProcess(command, 0, "passed", "")

        self.run_command.side_effect = inspect
        report = self.invoke()
        self.assertEqual([], report["errors"])
        static, play = self.run_command.call_args_list
        self.assertEqual(["-B", "tools/cave.py", "check"], static.args[0][1:])
        self.assertEqual(["bash", "scripts/run-unity-tests.sh", "PlayMode"], play.args[0])
        self.assertEqual("AuthoredSentinel_.*", play.kwargs["env"]["UNITY_TEST_FILTER"])
        self.assertEqual(str(self.root), play.kwargs["env"]["UNITY_PROJECT_PATH"])
        self.assertEqual(report["restored"], report["applied"][::-1])
        self.assertEqual(2, len(report["restored"]))
        self.assertEqual(self.before, self.snapshot())

    def test_missing_candidate_and_duplicate_id_fail_before_first_write(self):
        for replacement in ("A", "missing"):
            with self.subTest(replacement=replacement):
                self.args[-2] = replacement
                self.assertTrue(self.invoke()["errors"])
                self.assertFalse((self.root / promote.JOURNAL).exists())
                self.assertEqual(self.before, self.snapshot())

    def test_editor_lock_blocks_run(self):
        (self.root / "Temp").mkdir()
        (self.root / "Temp/UnityLockfile").touch()
        self.assertTrue(self.invoke()["errors"])
        self.run_command.assert_not_called()
        self.assertEqual(self.before, self.snapshot())

    def test_failed_checks_and_interruption_restore_both(self):
        ok = subprocess.CompletedProcess([], 0, "passed", "")
        bad = subprocess.CompletedProcess([], 1, "", "failed")
        for results in ([bad], [ok, bad], [ok, KeyboardInterrupt()]):
            with self.subTest(results=results):
                self.run_command.side_effect = results
                report = self.invoke()
                self.assertTrue(report["errors"])
                self.assertEqual(self.before, self.snapshot())
                self.assertFalse(report["recovery"])

    def test_candidate_changed_after_first_swap_is_never_applied(self):
        execute = promote.execute

        def changed(*args, **kwargs):
            result = execute(*args, **kwargs)
            (self.root / "Assets/NewB.anim").write_text("changed")
            return result

        self.mock(promote, "execute", side_effect=changed)
        self.assertTrue(self.invoke()["errors"])
        self.run_command.assert_not_called()
        self.assertEqual("initial", self.manifest.read_text())
        self.assertEqual("changed", (self.root / "Assets/NewB.anim").read_text())

    def test_mid_apply_conflict_keeps_the_whole_recovery_chain(self):
        change = promote.change
        output = self.root / "Assets/B.anim"

        def conflict(path, old, new):
            if path == self.manifest and new == b"initialAB":
                output.write_text("edited elsewhere")
                raise OSError("no space")
            change(path, old, new)

        with patch.object(promote, "change", side_effect=conflict):
            report = self.invoke()
        self.assertTrue(report["errors"])
        self.assertEqual(2, len(report["recovery"]))
        self.assertEqual("initialA", self.manifest.read_text())
        self.assertEqual("edited elsewhere", output.read_text())
        output.write_text("NewB")
        for ticket in report["recovery"]:
            promote.restore(self.root, ticket)
        self.assertEqual(self.before, self.snapshot())

    def test_interruption_while_publishing_uses_the_existing_journal(self):
        execute = promote.execute

        def interrupt(*args, **kwargs):
            execute(*args, **kwargs)
            raise KeyboardInterrupt()

        self.mock(promote, "execute", side_effect=interrupt)
        report = self.invoke()
        self.assertTrue(report["errors"])
        self.assertEqual(self.before, self.snapshot())
        self.assertEqual(1, len(report["restored"]))
        self.run_command.assert_not_called()

    def test_changed_candidate_during_static_check_is_preserved_without_playmode(self):
        candidate = self.root / "Assets/NewA.anim"

        def conflict(*args, **kwargs):
            candidate.write_text("third party edit")
            return subprocess.CompletedProcess([], 0, "ok", "")

        self.run_command.side_effect = conflict
        report = self.invoke()
        self.assertTrue(report["errors"])
        self.run_command.assert_called_once()
        self.assertEqual("third party edit", candidate.read_text())
        self.assertEqual("initial", self.manifest.read_text())
        self.assertEqual([], report["recovery"])

    def test_foreign_write_stops_playmode_and_lists_manual_recovery_in_order(self):
        def conflict(*args, **kwargs):
            (self.root / "Assets/B.anim").write_text("edited elsewhere")
            return subprocess.CompletedProcess([], 0, "ok", "")

        self.run_command.side_effect = conflict
        report = self.invoke()
        self.assertTrue(report["errors"])
        self.run_command.assert_called_once()
        self.assertEqual("edited elsewhere", (self.root / "Assets/B.anim").read_text())
        self.assertEqual(report["applied"][::-1], report["recovery"])


if __name__ == "__main__":
    unittest.main()
