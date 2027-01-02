import contextlib
import importlib.util
import io
import json
import os
import shutil
from pathlib import Path
import sqlite3
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch
import zipfile


def load_tool(name):
    spec = importlib.util.spec_from_file_location(name, Path(__file__).with_name(name + ".py"))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


db = load_tool("feature-db")
images = load_tool("generate-images")
audio = load_tool("asset-index")


class AssetProductionTests(unittest.TestCase):
    def setUp(self):
        self.cleanup = contextlib.ExitStack()
        self.addCleanup(self.cleanup.close)
        self.root = Path(self.cleanup.enter_context(tempfile.TemporaryDirectory()))
        self.cleanup.enter_context(contextlib.redirect_stdout(io.StringIO()))
        for module, values in [
            (db, {"DB_PATH": self.root / "feature-log.db", "PROJECT_ROOT": self.root}),
            (audio, {"PROJECT_ROOT": self.root}),
            (images, {"PROJECT_ROOT": self.root, "CONFIG_PATH": self.root / "config.json",
                      "REQUEST_PATH": self.root / "request.json", "NOTEBOOK_DIR": self.root / "notebook",
                      "DB_PATH": self.root / "feature-log.db"}),
        ]:
            for key, value in values.items():
                self.cleanup.enter_context(patch.object(module, key, value))
        images.CONFIG_PATH.write_text(json.dumps({"image_generation": {"kaggle": {"kernel_id": "fixture"}}}))
        db.init_db()
        db.add_feature("CurrentFeature")

    def register_image(self, asset_id="MAP", target=True):
        expected = "Assets/" + asset_id + ".png"
        fields = ("Map visual", "Image", "sprite") if target else (None, None, None)
        db.add_asset(asset_id, "CurrentFeature", "Texture", "Map", expected_path=expected,
                     target_go=fields[0], target_comp=fields[1], target_prop=fields[2])
        return self.root / expected

    def test_default_request_matches_kaggle_notebook_model(self):
        self.register_image()
        self.assertEqual("flux.2-klein-4b", images.prepare()["model"])

    def listing(self):
        with contextlib.redirect_stdout(io.StringIO()) as out:
            db.list_assets("pending")
        return out.getvalue()

    def test_file_copy_waits_for_binding_and_lists_the_registered_placement(self):
        dest = self.register_image()
        self.register_image("standalone", target=False)
        dest.parent.mkdir()
        dest.write_bytes(b"image")
        listing = self.listing()
        for value in ["Assets/MAP.png", "Map visual", "Image", "sprite", "Assets/standalone.png"]:
            self.assertIn(value, listing)
        db.bind_asset("MAP")
        self.assertNotIn("Assets/MAP.png", self.listing())
        self.assertIn("standalone", self.listing())

    def test_empty_run_replaces_the_previous_request_and_never_submits(self):
        self.register_image()
        images.prepare()
        with patch.object(images, "submit") as submit, patch.object(images, "fetch") as fetch:
            images.run(["not-registered"])
        submit.assert_not_called()
        fetch.assert_not_called()
        self.assertEqual([], json.loads(images.REQUEST_PATH.read_text())["assets"])
        with patch.object(images, "_get_api") as api, patch.object(sys, "argv", ["generate-images.py", "run", "--asset-ids"]):
            images.main()
            images.submit()
            images.fetch()
        api.assert_not_called()

    def test_fetch_ignores_cached_images_and_requires_all_requested_results(self):
        first = self.register_image()
        second = self.register_image("missing")
        images.prepare()
        old = images.NOTEBOOK_DIR / "output" / "extracted"
        old.mkdir(parents=True)
        (old / "missing.png").write_bytes(b"old")
        with patch.object(images, "_get_api") as api:
            api.return_value.kernels_output.return_value = ([], None)
            with self.assertRaises((ValueError, SystemExit)):
                images.fetch()
        self.assertFalse(first.exists())
        self.assertFalse(second.exists())

    def test_fetch_validates_generation_and_keeps_mapped_file_pending(self):
        dest = self.register_image()
        images.prepare()
        request = json.loads(images.REQUEST_PATH.read_text())
        generation = "another-job"

        def download(kernel, output, quiet):
            with zipfile.ZipFile(Path(output) / "generated_assets.zip", "w") as result:
                result.writestr("generation-id.txt", generation)
                result.writestr("MAP.png", b"new")
            return ["generated_assets.zip"], None

        with patch.object(images, "_get_api") as api:
            api.return_value.kernels_output.side_effect = download
            with self.assertRaises((ValueError, SystemExit)):
                images.fetch()
            self.assertFalse(dest.exists())
            generation = request["generation_id"]
            images.fetch()
            images.fetch()
        self.assertEqual(b"new", dest.read_bytes())
        self.assertIn("Assets/MAP.png", self.listing())

    def test_fetch_legacy_request_reads_only_fresh_files(self):
        dest = self.register_image()
        images.REQUEST_PATH.write_text(json.dumps({"assets": [{"asset_id": "MAP", "expected_path": "Assets/MAP.png"}]}))

        def download(kernel, output, quiet):
            (Path(output) / "MAP.png").write_bytes(b"legacy")
            return ["MAP.png"], None

        with patch.object(images, "_get_api") as api:
            api.return_value.kernels_output.side_effect = download
            images.fetch()
        self.assertEqual(b"legacy", dest.read_bytes())
        self.assertIn("Assets/MAP.png", self.listing())

    def test_notebook_packages_only_this_request_with_its_generation_id(self):
        self.register_image()
        request = images.prepare()
        notebook = json.loads(images.generate_notebook().read_text(encoding="utf-8"))
        output = self.root / "output"
        output.mkdir()
        (output / "MAP.png").write_bytes(b"image")
        (output / "leftover.png").write_bytes(b"different request")
        packaging_code = "".join(notebook["cells"][-1]["source"]).replace("/kaggle/working", self.root.as_posix())
        exec(packaging_code, {"request_data": request, "os": os})
        with zipfile.ZipFile(self.root / "generated_assets.zip") as archive:
            self.assertEqual({"generation-id.txt", "MAP.png"}, set(archive.namelist()))
            self.assertEqual(request["generation_id"], archive.read("generation-id.txt").decode())

    def test_installation_checks_all_destinations_and_preserves_legacy_mapping(self):
        self.register_image("new")
        conflict = self.register_image("existing")
        source = self.root / "download.png"
        source.write_bytes(b"generated")
        conflict.parent.mkdir()
        conflict.write_bytes(b"already assigned")
        assets = [{"asset_id": name, "expected_path": "Assets/" + name + ".png"}
                  for name in ("new", "existing")]
        with self.assertRaises(ValueError):
            images.install_images(assets, {"new": source, "existing": source}, self.root)
        self.assertFalse((conflict.parent / "new.png").exists())
        self.assertEqual(b"already assigned", conflict.read_bytes())

        db.add_asset("legacy", "CurrentFeature", "Texture", "Old row without a path")
        legacy_path = "Assets/Sprites/legacy.png"
        committed_at_write = []
        original = db._write_asset_manifest

        def recording(path, entries):
            with contextlib.closing(sqlite3.connect(db.DB_PATH)) as other:
                committed_at_write.append(other.execute(
                    "select expected_path from pending_assets where asset_id = 'legacy'").fetchone())
            original(path, entries)

        self.assertIs(images._feature_db(), images._feature_db())
        with patch.object(images, "_feature_db", return_value=db), patch.object(db, "_write_asset_manifest", recording):
            images.install_images([{"asset_id": "legacy", "expected_path": legacy_path}], {"legacy": source}, self.root)
        self.assertEqual([(legacy_path,)], committed_at_write)
        with sqlite3.connect(db.DB_PATH) as connection:
            self.assertEqual((legacy_path, "pending"), connection.execute(
                "select expected_path, status from pending_assets where asset_id = 'legacy'").fetchone())
        manifest = json.loads((self.root / "designs" / "asset-manifest.json").read_text(encoding="utf-8"))
        self.assertEqual(legacy_path, {entry["id"]: entry for entry in manifest}["legacy"].get("path"))

    def test_manifest_write_failure_after_installation_names_the_recovery_command(self):
        db.add_asset("legacy", "CurrentFeature", "Texture", "Old row without a path")
        source = self.root / "download.png"
        source.write_bytes(b"generated")
        legacy_path = "Assets/Sprites/legacy.png"
        with patch.object(images, "_feature_db", return_value=db), \
                patch.object(db, "_write_asset_manifest", side_effect=OSError("disk full")), \
                self.assertRaisesRegex(ValueError, "export-assets"):
            images.install_images([{"asset_id": "legacy", "expected_path": legacy_path}], {"legacy": source}, self.root)
        self.assertEqual(b"generated", (self.root / legacy_path).read_bytes())
        with sqlite3.connect(db.DB_PATH) as connection:
            self.assertEqual((legacy_path,), connection.execute(
                "select expected_path from pending_assets where asset_id = 'legacy'").fetchone())

    def test_unmounted_library_retains_its_entries_while_other_library_updates(self):
        one, two = self.root / "one", self.root / "two"
        one.mkdir()
        two.mkdir()
        (one / "keep.wav").touch()
        (two / "old.wav").touch()
        cfg = {"audio_libraries": [{"name": "one", "path": str(one)}, {"name": "two", "path": str(two)}]}
        audio.build_index(cfg)
        moved = self.root / "offline"
        one.rename(moved)
        (two / "old.wav").unlink()
        (two / "new.wav").touch()
        with contextlib.redirect_stderr(io.StringIO()):
            audio.update_index(cfg)
        idx = audio.load_index(cfg)
        self.assertEqual({"keep", "new"}, {f["name"] for f in idx["files"]})
        self.assertEqual([1, 1], [lib["file_count"] for lib in idx["libraries"]])
        moved.rename(one)
        (one / "keep.wav").unlink()
        audio.update_index(cfg)
        self.assertEqual(["new"], [f["name"] for f in audio.load_index(cfg)["files"]])

    def test_registration_uses_current_features_and_propagates_failures(self):
        scripts = self.root / "tools"
        scripts.mkdir()
        for filename in ("feature-db.py", "register-assets.py"):
            shutil.copy2(Path(__file__).with_name(filename), scripts / filename)
        command = [sys.executable, str(scripts / "register-assets.py")]
        def invoke(args):
            return subprocess.run(command + args, cwd=self.root, capture_output=True, text=True)
        no_request = invoke([])
        self.assertNotEqual(0, no_request.returncode)
        self.assertIn("add-asset", no_request.stderr)
        self.assertNotEqual(0, invoke(["item", "missing", "Model", "example"]).returncode)
        self.assertNotEqual(0, invoke(["item", "CurrentFeature", "Model", "example", "--target", "Incomplete"]).returncode)
        self.assertEqual(0, invoke(["item", "CurrentFeature", "Model", "example", "--path", "Assets/Map.png",
                                    "--target", "Map UI", "Image", "sprite"]).returncode)
        with sqlite3.connect(db.DB_PATH) as connection:
            self.assertEqual([("item", "Assets/Map.png", "Map UI", "Image", "sprite")], connection.execute(
                "select asset_id, expected_path, target_gameobject, target_component, target_property from pending_assets"
            ).fetchall())


if __name__ == "__main__":
    unittest.main()
