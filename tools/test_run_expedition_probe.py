import os
from pathlib import Path
import subprocess
import unittest
from unittest.mock import patch

import run_expedition_probe as probe


class ExpeditionProbeTests(unittest.TestCase):
    def test_saved_records_must_include_load_release_and_reentry_in_order(self):
        samples = self.sample()
        self.assertEqual(probe.records("\n".join(samples)), samples)
        for broken in (samples[:4] + samples[5:], samples[0:2] + samples[3:5] + [samples[2]] + samples[5:]):
            with self.subTest(broken=broken), self.assertRaises(RuntimeError):
                probe.records("\n".join(broken))

    @staticmethod
    def sample():
        return ["[ExpeditionProbe] 6000.7.0f1 Mesa 800x450"] + [
            f"[ExpeditionProbe] {phase} elapsedMs=1 p95Ms=2"
            for phase in ("title", "world", "passage-a", "passage-b", "release-a", "revisit-a", "done")
        ]

    def test_runs_in_empty_disposable_profile_and_reports_only_probe_records(self):
        profiles = []

        def player(args, **options):
            env = options["env"]
            config = Path(env["XDG_CONFIG_HOME"])
            self.assertFalse(list(config.iterdir()))
            profiles.append(config)
            self.assertEqual(env["CAVE_PLAYER_PROBE"], "1")
            self.assertEqual(env["CAVE_ENTRY_TIMING"], "1")
            self.assertTrue(options["check"])
            log = Path(args[args.index("-logFile") + 1])
            log.write_text("other data\n" + "\n".join(self.sample()))
            return subprocess.CompletedProcess(args, 0)

        with patch.dict(os.environ, {"XDG_CONFIG_HOME": "/original"}), patch.object(subprocess, "run", side_effect=player):
            for _ in range(2):
                lines = probe.run(Path("/test-player"))
                self.assertEqual(lines, self.sample())
            self.assertEqual(os.environ["XDG_CONFIG_HOME"], "/original")
        self.assertNotEqual(*profiles)
        self.assertTrue(all(not p.exists() for p in profiles))

    def test_rejects_incomplete_failed_and_exception_runs_even_after_success_exit(self):
        done = "\n".join(self.sample())
        for log in ("", "[ExpeditionProbe] title", "[ExpeditionProbe] failed load\n" + done,
                    "NullReferenceException: lost\n" + done):
            with self.subTest(log=log), self.assertRaises(RuntimeError):
                probe.records(log)
