"""クラウド起動時の差し替えを架空のファイルで検査する。"""
from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest.mock import patch

import ensure_pixel_crushers as pin


class EnsurePixelTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.project = self.root / "project"
        self.project.mkdir()
        subprocess.run(["git", "init", "-q"], cwd=self.project, check=True)
        (self.project / ".gitignore").write_text("Assets/Plugins/Pixel Crushers/\nAssets/Editor Default Resources*\n")
        self.populate(self.project, "old")
        self.extra = self.project / "Assets/Editor Default Resources/Something else"
        self.extra.write_text("owned")
        self.populate(self.root / "reference", "new")
        self.old = pin.pixel.tree_hash(self.project)
        self.new = pin.pixel.tree_hash(self.root / "reference")
        self.start(patch.object(pin.pixel, "LEGACY", {self.old}))
        self.start(patch.object(pin.pixel, "CURRENT", {self.new}))
        self.archive = self.root / "private.tar.gz"
        self.archive.touch()
        self.stage = self.start(patch.object(pin.pixel, "stage_archive",
                                             side_effect=lambda src, dest: self.populate(dest, "new")))
        self.download = self.start(patch.object(pin, "download_packages"))

    def start(self, mock):
        self.addCleanup(mock.stop)
        return mock.start()

    def populate(self, project, text):
        for name in pin.pixel.ROOTS:
            path = project / name
            if not name.endswith(".meta"):
                path /= "data"
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text(text)

    def ensure(self, **kwargs):
        pin.ensure(self.project, self.archive, self.root / "cache", **kwargs)

    def test_current_does_not_rewrite_or_download(self):
        self.ensure()
        self.ensure(download=True)
        self.ensure(check=True)
        self.stage.assert_called_once()
        self.download.assert_not_called()
        self.assertEqual(pin.pixel.tree_hash(self.project), self.new)
        self.assertEqual(self.extra.read_text(), "owned")

    def test_check_does_not_change_anything(self):
        with self.assertRaises(ValueError):
            self.ensure(check=True)
        self.stage.assert_not_called()
        self.assertFalse((self.project / "Library").exists())

    def test_unknown_or_busy_is_preserved(self):
        lock = self.project / "Temp/UnityLockfile"
        lock.parent.mkdir()
        lock.touch()
        with self.assertRaises(ValueError):
            self.ensure(download=True)
        lock.unlink()
        self.populate(self.project, "edited")
        with self.assertRaises(ValueError):
            self.ensure(download=True)
        self.stage.assert_not_called()
        self.download.assert_not_called()

    def test_bad_archive_does_not_fall_back_or_change_project(self):
        self.stage.side_effect = ValueError("digest")
        with self.assertRaisesRegex(ValueError, "digest"):
            self.ensure(download=True)
        self.assertEqual(pin.pixel.tree_hash(self.project), self.old)
        self.download.assert_not_called()

    def test_fresh_download_requires_explicit_flag_then_rechecks(self):
        self.archive.unlink()
        with patch.object(pin.pixel, "stage_packages", side_effect=ValueError("not pinned")) as stage:
            with self.assertRaises(ValueError):
                self.ensure()
            self.download.assert_not_called()
            with self.assertRaises(ValueError):
                self.ensure(download=True)
            self.download.assert_called_once()
            self.assertEqual(stage.call_count, 3)
        self.assertEqual(pin.pixel.tree_hash(self.project), self.old)

    def test_local_edit_during_staging_is_preserved(self):
        def edit(src, dest):
            self.populate(dest, "new")
            self.populate(self.project, "edit")
        self.stage.side_effect = edit
        with self.assertRaises(ValueError):
            self.ensure()
        self.assertEqual((self.project / pin.pixel.ROOTS[0] / "data").read_text(), "edit")

    def test_edit_immediately_before_swap_is_rolled_back(self):
        install = pin.install
        def late_edit(*args):
            self.populate(self.project, "last edit")
            install(*args)
        with patch.object(pin, "install", late_edit), self.assertRaises(ValueError):
            self.ensure()
        self.assertEqual((self.project / pin.pixel.ROOTS[0] / "data").read_text(), "last edit")

    def test_swap_failure_restores_previous_files(self):
        rename = Path.rename
        def fail_second(source, dest):
            if dest == self.project / pin.pixel.ROOTS[1] and source.read_text() == "new":
                raise OSError("failure")
            return rename(source, dest)
        with patch.object(Path, "rename", fail_second), self.assertRaises(OSError):
            self.ensure()
        self.assertEqual(pin.pixel.tree_hash(self.project), self.old)
        self.assertEqual(self.extra.read_text(), "owned")
