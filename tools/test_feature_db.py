import contextlib
import copy
import importlib.util
import io
import json
import hashlib
from pathlib import Path
import sqlite3
import subprocess
import tempfile
import unittest
from unittest.mock import patch


spec = importlib.util.spec_from_file_location("feature_db", Path(__file__).with_name("feature-db.py"))
feature_db = importlib.util.module_from_spec(spec)
spec.loader.exec_module(feature_db)


class FeatureCallPathTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.original_db = feature_db.DB_PATH
        self.original_root = getattr(feature_db, "PROJECT_ROOT", None)
        feature_db.DB_PATH = str(self.root / "feature-log.db")
        feature_db.PROJECT_ROOT = self.root
        self.addCleanup(self.restore_paths)
        (self.root / "source.cs").write_text("class Source { void Run() {} }", encoding="utf-8")
        (self.root / "tests.cs").write_text("class SourceTests {}", encoding="utf-8")
        self.capture(feature_db.init_db)
        self.capture(feature_db.add_feature, "Status", impl=["source.cs"])
        self.capture(feature_db.add_feature, "Unregistered")
        self.payload = {
            "key": "hit-to-status", "title": "被弾から付与",
            "implementation_status": "implemented", "connection_status": "connected",
            "verification": "logic_tested", "notes": "純ロジックのテストを実行。Editor未実行。",
            "steps": [
                {"file": "source.cs", "symbol": "Source.Run", "kind": "entry"},
                {"file": "source.cs", "symbol": "Source.State", "kind": "write"}
            ],
            "tests": ["tests.cs"],
            "verification_hashes": {
                file: hashlib.sha256((self.root / file).read_bytes()).hexdigest()
                for file in ["source.cs", "tests.cs"]
            }
        }

    def restore_paths(self):
        feature_db.DB_PATH = self.original_db
        feature_db.PROJECT_ROOT = self.original_root

    def capture(self, function, *args, **kwargs):
        stream = io.StringIO()
        with contextlib.redirect_stdout(stream):
            function(*args, **kwargs)
        return stream.getvalue()

    def paths(self, feature="Status"):
        return json.loads(self.capture(feature_db.list_call_paths, feature))

    def test_call_path_upsert_preserves_order_and_does_not_mark_feature_complete(self):
        self.capture(feature_db.set_call_path, "Status", self.payload)
        changed = copy.deepcopy(self.payload)
        changed["title"] = "更新後"
        self.capture(feature_db.set_call_path, "Status", changed)
        paths = self.paths()
        self.assertEqual(1, len(paths))
        self.assertEqual("更新後", paths[0]["title"])
        self.assertEqual(["entry", "write"], [step["kind"] for step in paths[0]["steps"]])
        feature = json.loads(self.capture(feature_db.get_feature, "Status"))
        self.assertEqual("in_progress", feature["status"])
        self.assertEqual("registered", feature["call_path_registration"])
        self.assertEqual(paths, feature["call_paths"])

    def test_call_path_source_changes_require_new_evidence_to_refresh_verification(self):
        self.capture(feature_db.set_call_path, "Status", self.payload)
        self.assertFalse(self.paths()[0]["stale"])
        (self.root / "source.cs").write_text("class Source { void Changed() {} }", encoding="utf-8")
        stale = self.paths()[0]
        self.assertTrue(stale["stale"])
        self.assertEqual(["source.cs"], stale["changed_files"])
        self.assertFalse(stale["verification_current"])
        self.capture(feature_db.set_call_path, "Status", self.payload)
        self.assertTrue(self.paths()[0]["stale"])
        self.payload["verification_hashes"]["source.cs"] = hashlib.sha256((self.root / "source.cs").read_bytes()).hexdigest()
        self.capture(feature_db.set_call_path, "Status", self.payload)
        self.assertTrue(self.paths()[0]["verification_current"])

    def test_call_path_missing_test_file_is_stale(self):
        self.capture(feature_db.set_call_path, "Status", self.payload)
        (self.root / "tests.cs").unlink()
        self.assertEqual(["tests.cs"], self.paths()[0]["changed_files"])

    def test_changed_paths_distinguish_test_changes_from_source_changes(self):
        self.capture(feature_db.set_call_path, "Status", self.payload)

        def candidates():
            return json.loads(self.capture(feature_db.list_call_paths, "Status", changed_only=True))

        self.assertEqual([], candidates())
        (self.root / "dependency.cs").write_text("class Dependency {}", encoding="utf-8")
        self.payload["verification_hashes"]["dependency.cs"] = "0" * 64
        self.capture(feature_db.set_call_path, "Status", self.payload)
        self.assertEqual(["dependency.cs"], candidates()[0]["changed_related"])
        (self.root / "tests.cs").unlink()
        test_only, = candidates()
        self.assertEqual(["tests.cs"], test_only["changed_tests"])
        self.assertEqual([], test_only["changed_implementation"])
        (self.root / "source.cs").write_text("class Changed {}", encoding="utf-8")
        both, = candidates()
        self.assertEqual(["source.cs"], both["changed_implementation"])
        self.assertEqual(["tests.cs"], both["changed_tests"])
        self.assertFalse(both["verification_current"])
        self.assertEqual(self.payload["verification"], both["verification"])
        self.assertEqual(self.payload["verification_hashes"], self.paths()[0]["verification_hashes"])

    def test_call_path_invalid_payloads_do_not_change_existing_registration(self):
        self.capture(feature_db.set_call_path, "Status", self.payload)
        invalid_payloads = []
        for field, value in [("verification", "complete"), ("connection_status", "done"),
                             ("implementation_status", "done"), ("steps", []), ("tests", []),
                             ("notes", ""), ("verification", []), ("tests", {}),
                             ("previous_key", None), ("previous_key", " "), ("previous_key", self.payload["key"])]:
            payload = copy.deepcopy(self.payload)
            payload[field] = value
            invalid_payloads.append(payload)
        for file in ["../outside.cs", str(self.root / "source.cs"), "missing.cs"]:
            payload = copy.deepcopy(self.payload)
            payload["steps"][0]["file"] = file
            invalid_payloads.append(payload)
        payload = copy.deepcopy(self.payload)
        payload["steps"][0]["kind"] = "fiction"
        invalid_payloads.append(payload)
        payload = copy.deepcopy(self.payload)
        payload["steps"][0]["kind"] = []
        invalid_payloads.append(payload)
        for hashes in [None, {}, {"source.cs": "bad", "tests.cs": "0" * 64},
                       {"../source.cs": "0" * 64, "tests.cs": "0" * 64}]:
            payload = copy.deepcopy(self.payload)
            payload["verification_hashes"] = hashes
            invalid_payloads.append(payload)
        for payload in invalid_payloads:
            with self.subTest(payload=payload):
                with self.assertRaises(ValueError):
                    feature_db.set_call_path("Status", payload)
        self.assertEqual("被弾から付与", self.paths()[0]["title"])

    def test_call_path_unknown_feature_is_rejected(self):
        with self.assertRaises(ValueError):
            feature_db.set_call_path("Missing", self.payload)
        with self.assertRaises(ValueError):
            feature_db.list_call_paths("Missing")

    def test_call_path_unregistered_is_visible_without_inventing_a_route(self):
        feature = json.loads(self.capture(feature_db.get_feature, "Unregistered"))
        self.assertEqual("unregistered", feature["call_path_registration"])
        self.assertEqual([], feature["call_paths"])
        summary = self.capture(feature_db.summary)
        self.assertIn("0 registered", summary)
        self.assertIn("2 unregistered", summary)

    def test_call_path_existing_database_is_migrated_without_losing_records(self):
        with contextlib.closing(sqlite3.connect(feature_db.DB_PATH)) as connection:
            connection.execute("DROP TABLE IF EXISTS feature_call_paths")
            connection.commit()
        self.capture(feature_db.set_call_path, "Status", self.payload)
        self.assertEqual(1, len(self.paths()))
        self.assertEqual("Status", json.loads(self.capture(feature_db.get_feature, "Status"))["name"])

    def test_call_path_cli_imports_json_and_lists_registered_route(self):
        payload_file = self.root / "route.json"
        payload_file.write_text(json.dumps(self.payload, ensure_ascii=False), encoding="utf-8")
        with patch.object(feature_db.sys, "argv", ["feature-db.py", "set-call-path", "Status", "--file", str(payload_file)]):
            self.capture(feature_db.main)
        with patch.object(feature_db.sys, "argv", ["feature-db.py", "call-paths", "Status"]):
            result = json.loads(self.capture(feature_db.main))
        self.assertEqual("hit-to-status", result[0]["key"])
        with patch.object(feature_db.sys, "argv", ["feature-db.py", "set-call-path", "Status"]):
            with self.assertRaisesRegex(ValueError, 'Usage'):
                feature_db.main()

    def test_call_path_bulk_import_is_atomic_when_later_entry_is_invalid(self):
        self.capture(feature_db.set_call_path, "Status", self.payload)
        changed = copy.deepcopy(self.payload)
        changed["title"] = "途中更新されない"
        entries = [{"feature": "Status", "path": changed}, {"feature": "Missing", "path": self.payload}]
        with self.assertRaisesRegex(ValueError, 'Missing'):
            feature_db.import_call_paths(entries)
        self.assertEqual("被弾から付与", self.paths()[0]["title"])
        entries[1] = {"feature": "Unregistered", "path": {**self.payload, "verification": "invalid"}}
        with self.assertRaises(ValueError):
            feature_db.import_call_paths(entries)
        self.assertEqual([], self.paths("Unregistered"))
        self.assertEqual("被弾から付与", self.paths()[0]["title"])

    def test_call_path_bulk_cli_import_is_idempotent(self):
        entries = [{"feature": "Status", "path": self.payload}, {"feature": "Unregistered", "path": self.payload}]
        manifest = self.root / "call-paths.json"
        manifest.write_text(json.dumps(entries, ensure_ascii=False), encoding="utf-8")
        with patch.object(feature_db.sys, "argv", ["feature-db.py", "import-call-paths", "--file", str(manifest)]):
            self.capture(feature_db.main)
            self.capture(feature_db.main)
        self.assertEqual(1, len(self.paths("Status")))
        self.assertEqual(1, len(self.paths("Unregistered")))
        self.assertEqual("logic_tested", self.paths()[0]["verification"])

    def test_call_path_rename_converges_on_fresh_old_and_partially_updated_databases(self):
        old = self.payload["key"]
        new = "renamed"
        renamed = {**self.payload, "key": new, "previous_key": old, "title": "訂正後"}
        self.capture(feature_db.set_call_path, "Unregistered", self.payload)
        for name, initial in [("fresh", []), ("old", [old]), ("current", [new]), ("both", [old, new])]:
            with self.subTest(initial=initial):
                self.capture(feature_db.add_feature, name)
                for key in initial + ["unrelated"]:
                    self.capture(feature_db.set_call_path, name, {**self.payload, "key": key})
                for _ in range(2):
                    self.capture(feature_db.import_call_paths, [{"feature": name, "path": renamed}])
                self.assertEqual([(new, "訂正後"), ("unrelated", self.payload["title"])],
                                 [(path["key"], path["title"]) for path in self.paths(name)])
        self.assertEqual([old], [path["key"] for path in self.paths("Unregistered")])

    def test_manifest_rejects_two_routes_claiming_the_same_previous_or_current_key(self):
        old = self.payload["key"]
        rename = {"feature": "Status", "path": {**self.payload, "key": "renamed", "previous_key": old}}
        conflicts = [self.payload, {**self.payload, "key": "other", "previous_key": old}]
        for path in conflicts:
            entry = {"feature": "Status", "path": path}
            for entries in ([rename, entry], [entry, rename]):
                with self.assertRaisesRegex(ValueError, "Duplicate call path"):
                    feature_db.import_call_paths(entries)
                self.assertEqual([], self.paths())

    def test_call_path_bulk_cli_can_restore_missing_features_without_changing_existing_progress(self):
        self.capture(feature_db.update_feature, "Status", "complete", 3, 0)
        existing = json.loads(self.capture(feature_db.get_feature, "Status"))
        entries = [
            {"feature": "Missing", "path": self.payload},
            {"feature": "Missing", "path": {**self.payload, "key": "second-path"}},
            {"feature": "Status", "path": self.payload},
        ]
        manifest = self.root / "call-paths.json"
        manifest.write_text(json.dumps(entries), encoding="utf-8")
        args = ["feature-db.py", "import-call-paths", "--file", str(manifest), "--create-missing-features"]
        with patch.object(feature_db.sys, "argv", args):
            self.capture(feature_db.main)
            self.capture(feature_db.main)

        restored = json.loads(self.capture(feature_db.get_feature, "Missing"))
        self.assertEqual("in_progress", restored["status"])
        self.assertEqual(0, restored["tests_passed"])
        self.assertEqual(["hit-to-status", "second-path"], [path["key"] for path in self.paths("Missing")])
        current = json.loads(self.capture(feature_db.get_feature, "Status"))
        self.assertEqual(1, len(current.pop("call_paths")))
        existing.pop("call_paths")
        self.assertEqual("registered", current.pop("call_path_registration"))
        existing.pop("call_path_registration")
        self.assertEqual(existing, current)

    def test_call_path_restore_rolls_back_missing_features_and_paths_on_write_error(self):
        entries = [
            {"feature": "First", "path": self.payload},
            {"feature": "Second", "path": {**self.payload, "key": "blocked"}},
        ]
        with contextlib.closing(sqlite3.connect(feature_db.DB_PATH)) as connection:
            connection.execute("""
                CREATE TRIGGER block_second_path BEFORE INSERT ON feature_call_paths
                WHEN NEW.path_key = 'blocked'
                BEGIN
                    SELECT RAISE(ABORT, 'cannot insert blocked path');
                END
            """)
        with self.assertRaisesRegex(sqlite3.IntegrityError, "cannot insert blocked path"):
            feature_db.import_call_paths(entries, create_missing_features=True)

        with contextlib.closing(sqlite3.connect(feature_db.DB_PATH)) as connection:
            self.assertEqual(0, connection.execute("SELECT count(*) FROM feature_call_paths").fetchone()[0])
            self.assertEqual(
                ["Status", "Unregistered"],
                [row[0] for row in connection.execute("SELECT name FROM features ORDER BY name")],
            )

    def test_call_path_reimport_preserves_outdated_evidence_hashes(self):
        entries = [{"feature": "Status", "path": self.payload}]
        self.capture(feature_db.import_call_paths, entries)
        (self.root / "source.cs").write_text("class ChangedSource {}", encoding="utf-8")
        self.capture(feature_db.import_call_paths, entries)
        route = self.paths()[0]
        self.assertTrue(route["stale"])
        self.assertFalse(route["verification_current"])
        with contextlib.closing(sqlite3.connect(feature_db.DB_PATH)) as connection:
            hashes = json.loads(connection.execute('SELECT source_hashes_json FROM feature_call_paths').fetchone()[0])
        self.assertEqual(self.payload["verification_hashes"], hashes)

    def test_call_path_verified_payload_requires_hashes_for_all_referenced_files(self):
        payload = copy.deepcopy(self.payload)
        payload.pop("verification_hashes")
        with self.assertRaisesRegex(ValueError, 'hash'):
            feature_db.set_call_path("Status", payload)
        payload["verification_hashes"] = self.payload["verification_hashes"]
        (self.root / "additional.cs").write_text("class Extra {}", encoding="utf-8")
        payload["steps"].append({"file": "additional.cs", "symbol": "Extra", "kind": "call"})
        with self.assertRaisesRegex(ValueError, 'hash'):
            feature_db.set_call_path("Status", payload)

    def test_call_path_unverified_payload_can_omit_hash_evidence(self):
        payload = copy.deepcopy(self.payload)
        payload["verification"] = "unverified"
        payload.pop("verification_hashes")
        self.capture(feature_db.set_call_path, "Status", payload)
        self.assertFalse(self.paths()[0]["verification_current"])


class CallPathReferenceTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)
        self.manifest = self.root / "designs/call-paths.json"
        self.manifest.parent.mkdir()
        (self.root / "Source.cs").write_text("partial class Source { void Call() {} }", encoding="utf-8")
        (self.root / "Tests.cs").write_text("", encoding="utf-8")
        self.git("init", "--quiet", "--template=")
        self.git("add", "--", "Source.cs", "Tests.cs")
        self.payload = {
            "key": "call", "title": "経路",
            "implementation_status": "implemented", "connection_status": "connected",
            "verification": "unverified",
            "steps": [{"file": "Source.cs", "symbol": "Source.Call", "kind": "entry"}],
            "tests": ["Tests.cs"],
        }

    def git(self, *args):
        subprocess.run(["git", *args], cwd=self.root, check=True, capture_output=True)

    def check(self, payload):
        self.manifest.write_text(json.dumps([{"feature": "Feature", "path": payload}]), encoding="utf-8")
        with (
            patch.object(feature_db, "PROJECT_ROOT", self.root),
            patch.object(feature_db, "get_connection", side_effect=AssertionError("Database accessed")),
            patch.object(feature_db.sys, "argv", ["feature-db.py", "check-call-path-references"]),
            contextlib.redirect_stdout(io.StringIO()) as stdout,
        ):
            feature_db.main()
        return stdout.getvalue()

    def test_connected_sources_and_tests_are_checked_without_database(self):
        self.assertIn("1 connected", self.check(self.payload))
        (self.root / "Source.cs").rename(self.root / "Renamed.cs")
        (self.root / "Tests.cs").unlink()
        with self.assertRaisesRegex(ValueError, r"Feature/call: Source\.cs[\s\S]*Feature/call: Tests\.cs"):
            self.check(self.payload)

    def test_connected_paths_must_match_git_index_case_and_include_tracked_tests(self):
        payload = copy.deepcopy(self.payload)
        payload["steps"][0]["file"] = "source.cs"
        self.git("rm", "--cached", "--", "Tests.cs")
        with self.assertRaisesRegex(ValueError, r"Feature/call: Tests\.cs[\s\S]*Feature/call: source\.cs"):
            self.check(payload)

    def test_connected_steps_lookup_identifiers_in_tracked_source_and_partials(self):
        payload = copy.deepcopy(self.payload)
        payload["steps"][0]["symbol"] = "Source.Call / Removed"
        with self.assertRaisesRegex(ValueError, r"Feature/call: Source\.cs has no Removed"):
            self.check(payload)
        (self.root / "Source.Partial.cs").write_text("partial class Source { void Removed() {} }", encoding="utf-8")
        with self.assertRaisesRegex(ValueError, r"Feature/call: Source\.cs has no Removed"):
            self.check(payload)
        self.git("add", "--", "Source.Partial.cs")
        self.assertIn("1 connected", self.check(payload))
        payload["steps"][0]["file"] = "Source.Partial.cs"
        self.assertIn("1 connected", self.check(payload))

    def test_connected_step_identifiers_ignore_comments_and_string_literals(self):
        payload = copy.deepcopy(self.payload)
        payload["steps"][0]["symbol"] = "Source.Call / Source.Removed"
        for text in (
            "// Removed",
            "/* Removed\n */",
            r'string value = "\"Removed\"";',
            'string value = @"""Removed""";',
            'string value = """Removed""";',
            'string value = $"Removed {1}";',
        ):
            with self.subTest(text=text):
                (self.root / "Source.cs").write_text(
                    f"partial class Source {{ void Call() {{}}\n{text}\n}}", encoding="utf-8",
                )
                with self.assertRaisesRegex(ValueError, r"Feature/call: Source\.cs has no Source\.Removed"):
                    self.check(payload)

    def test_connected_steps_can_describe_calls_to_other_types(self):
        payload = copy.deepcopy(self.payload)
        payload["steps"][0]["symbol"] = "Source.Call / Dependency.Notify"
        (self.root / "Source.cs").write_text(
            "class Source { void Call() { Dependency.Notify(); } }", encoding="utf-8",
        )
        self.assertIn("1 connected", self.check(payload))

    def test_descriptive_or_file_name_steps_are_not_checked_as_members(self):
        payload = copy.deepcopy(self.payload)
        for symbol in ("Source", "Source : 登録の説明", "Source.Call (Spatial.Add / Remove)"):
            with self.subTest(symbol=symbol):
                payload["steps"][0]["symbol"] = symbol
                self.assertIn("1 connected", self.check(payload))

    def test_unconnected_steps_may_name_future_members(self):
        payload = copy.deepcopy(self.payload)
        payload["steps"][0]["symbol"] = "Source.Future"
        payload["connection_status"] = "partial"
        self.assertIn("0 connected", self.check(payload))

    def test_planned_or_unconnected_paths_may_name_future_files(self):
        payload = copy.deepcopy(self.payload)
        payload["steps"][0]["file"] = "FutureSource.cs"
        payload["tests"] = ["FutureTests.cs"]
        for implementation, connection in [("planned", "partial"), ("implemented", "unconnected")]:
            with self.subTest(implementation=implementation, connection=connection):
                payload["implementation_status"] = implementation
                payload["connection_status"] = connection
                self.assertIn("0 connected", self.check(payload))



class AssetManifestTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)
        for name, value in (("DB_PATH", str(self.root / "feature-log.db")), ("PROJECT_ROOT", self.root)):
            patcher = patch.object(feature_db, name, value)
            patcher.start()
            self.addCleanup(patcher.stop)
        self.manifest = self.root / "designs" / "asset-manifest.json"
        self.capture(feature_db.init_db)
        self.capture(feature_db.add_feature, "Audio")
        self.entry = {
            "id": "title-theme", "feature": "Audio", "type": "Audio", "description": "タイトルのBGM",
            "priority": "high", "path": "Assets/Audio/BGM/title.ogg",
            "placeholder": "Assets/Audio/PLACEHOLDER_Title.ogg",
            "target": {"file": "Assets/Scenes/Title.unity", "object": "Title/Music",
                       "component": "AudioSource", "property": "m_audioClip"},
            "status": "pending",
        }
        self.minimal = {"id": "cave-ambience", "feature": "Missing", "type": "Audio",
                        "description": "洞窟の環境音", "priority": "medium", "status": "pending"}

    def capture(self, function, *args, **kwargs):
        stream = io.StringIO()
        with contextlib.redirect_stdout(stream):
            function(*args, **kwargs)
        return stream.getvalue()

    def register(self, entry):
        target = entry["target"]
        self.capture(feature_db.add_asset, entry["id"], entry["feature"], entry["type"], entry["description"],
                     None, entry["priority"], entry["path"], target["object"], target["component"],
                     target["property"], placeholder=entry["placeholder"], target_file=target["file"])

    def write_manifest(self, entries):
        self.manifest.parent.mkdir(exist_ok=True)
        self.manifest.write_text(json.dumps(entries, ensure_ascii=False), encoding="utf-8")

    def manifest_entries(self):
        return json.loads(self.manifest.read_text(encoding="utf-8"))

    def database_rows(self):
        with contextlib.closing(sqlite3.connect(feature_db.DB_PATH)) as connection:
            return connection.execute("""
                SELECT asset_id, status, description, expected_path, placeholder, target_file
                FROM pending_assets ORDER BY asset_id
            """).fetchall()

    def run_cli(self, *args):
        scripts = str(Path(feature_db.__file__).parent)
        with patch.object(feature_db.sys, "argv", ["feature-db.py", *args]), \
                patch.object(feature_db.sys, "path", [scripts, *feature_db.sys.path]):
            return self.capture(feature_db.main)

    def test_asset_registration_and_binding_update_the_shared_manifest(self):
        self.register(self.entry)
        self.assertEqual([self.entry], self.manifest_entries())
        self.capture(feature_db.bind_asset, "title-theme")
        self.assertEqual([{**self.entry, "status": "placed"}], self.manifest_entries())
        self.assertEqual("placed", self.database_rows()[0][1])
        listing = self.capture(feature_db.list_assets, "placed")
        for value in ("Assets/Audio/PLACEHOLDER_Title.ogg", "Assets/Scenes/Title.unity", "Title/Music"):
            self.assertIn(value, listing)

    def test_asset_import_rebuilds_the_database_from_the_manifest(self):
        self.write_manifest([self.entry, self.minimal])
        before = self.manifest.read_bytes()
        with self.assertRaisesRegex(ValueError, "Missing"):
            feature_db.import_assets(self.manifest_entries())
        self.assertEqual([], self.database_rows())
        for _ in range(2):
            self.run_cli("import-assets", "--file", str(self.manifest), "--create-missing-features")
        self.assertEqual([
            ("cave-ambience", "pending", "洞窟の環境音", None, None, None),
            ("title-theme", "pending", "タイトルのBGM", "Assets/Audio/BGM/title.ogg",
             "Assets/Audio/PLACEHOLDER_Title.ogg", "Assets/Scenes/Title.unity"),
        ], self.database_rows())
        self.assertEqual(before, self.manifest.read_bytes())
        listing = self.capture(feature_db.list_assets, "pending")
        self.assertLess(listing.index("title-theme"), listing.index("cave-ambience"), "high priority first")
        self.write_manifest([{**self.entry, "status": "placed"}, self.minimal])
        self.capture(feature_db.import_assets, self.manifest_entries())
        self.assertEqual("placed", self.database_rows()[1][1])
        with self.assertRaisesRegex(ValueError, "Usage"):
            self.run_cli("import-assets", str(self.manifest))

    def test_invalid_asset_manifest_changes_nothing(self):
        self.register(self.entry)
        changed = {**self.entry, "description": "途中で書き換えない"}
        for broken in ({**self.minimal, "feature": "Audio", "status": "done"},
                       {**self.minimal, "feature": "Audio", "path": "/tmp/outside.ogg"},
                       {**self.minimal, "feature": "Audio", "target": "Title"},
                       {**self.minimal, "feature": "Audio", "id": "title-theme"}):
            with self.subTest(broken=broken):
                with self.assertRaises(ValueError):
                    feature_db.import_assets([changed, broken])
                self.assertEqual("タイトルのBGM", self.database_rows()[0][2])

    def test_asset_export_merges_local_rows_without_dropping_shared_entries(self):
        self.write_manifest([self.minimal])
        with contextlib.closing(sqlite3.connect(feature_db.DB_PATH)) as connection, connection:
            connection.execute("""
                INSERT INTO pending_assets (asset_id, feature_id, asset_type, description, status)
                VALUES ('legacy', (SELECT id FROM features WHERE name='Audio'), 'Texture', '旧環境の素材', 'placed')
            """)
        self.run_cli("export-assets")
        self.assertEqual([self.minimal, {"id": "legacy", "feature": "Audio", "type": "Texture",
                                         "description": "旧環境の素材", "priority": "medium", "status": "placed"}],
                         self.manifest_entries())

    def test_asset_registration_refuses_an_id_that_is_only_in_the_manifest(self):
        self.write_manifest([{**self.minimal, "id": "title-theme"}])
        before = self.manifest.read_bytes()
        with contextlib.redirect_stderr(io.StringIO()) as error, self.assertRaises(SystemExit):
            self.register(self.entry)
        self.assertIn("import-assets", error.getvalue())
        self.assertEqual([], self.database_rows())
        self.assertEqual(before, self.manifest.read_bytes())

    def test_existing_asset_table_is_migrated_for_placeholder_and_target_file(self):
        with contextlib.closing(sqlite3.connect(feature_db.DB_PATH)) as connection, connection:
            connection.execute("DROP TABLE pending_assets")
            connection.execute("""
                CREATE TABLE pending_assets (
                    id INTEGER PRIMARY KEY AUTOINCREMENT, asset_id TEXT UNIQUE NOT NULL,
                    feature_id INTEGER NOT NULL, asset_type TEXT NOT NULL, description TEXT NOT NULL,
                    format TEXT, priority TEXT DEFAULT 'medium', expected_path TEXT,
                    target_gameobject TEXT, target_component TEXT, target_property TEXT,
                    status TEXT NOT NULL DEFAULT 'pending', placed_at TEXT)
            """)
        self.run_cli("add-asset", "title-theme", "Audio", "Audio", "タイトルのBGM", "--priority", "high",
                     "--path", "Assets/Audio/BGM/title.ogg", "--placeholder", "Assets/Audio/PLACEHOLDER_Title.ogg",
                     "--target", "Title/Music", "AudioSource", "m_audioClip",
                     "--target-file", "Assets/Scenes/Title.unity")
        self.assertEqual([self.entry], self.manifest_entries())

    def committed_status(self):
        with contextlib.closing(sqlite3.connect(feature_db.DB_PATH)) as other:
            return other.execute("SELECT status FROM pending_assets WHERE asset_id = 'title-theme'").fetchone()

    def test_asset_manifest_is_written_after_the_database_change_is_committed(self):
        seen = []
        original = feature_db._write_asset_manifest

        def recording(path, assets):
            seen.append(self.committed_status())
            original(path, assets)

        with patch.object(feature_db, "_write_asset_manifest", recording):
            self.register(self.entry)
            self.capture(feature_db.bind_asset, "title-theme")
        self.assertEqual([("pending",), ("placed",)], seen)

    def test_asset_manifest_write_failure_names_the_recovery_command(self):
        self.register(self.entry)
        stderr = io.StringIO()
        with patch.object(feature_db, "_write_asset_manifest", side_effect=OSError("disk full")), \
                contextlib.redirect_stderr(stderr), self.assertRaises(SystemExit):
            self.capture(feature_db.bind_asset, "title-theme")
        self.assertIn("export-assets", stderr.getvalue())
        self.assertEqual(("placed",), self.committed_status())
        self.assertEqual("pending", self.manifest_entries()[0]["status"])
        self.capture(feature_db.export_assets)
        self.assertEqual("placed", self.manifest_entries()[0]["status"])

    def test_asset_import_keeps_placed_assets_and_a_local_path_and_reports_replaced_values(self):
        self.register(self.entry)
        self.capture(feature_db.bind_asset, "title-theme")
        unchanged = self.capture(feature_db.import_assets, self.manifest_entries())
        self.assertNotIn("replaced", unchanged)
        self.assertNotIn("stay placed", unchanged)

        stale = {key: value for key, value in self.entry.items() if key != "path"}
        output = self.capture(feature_db.import_assets, [stale])
        self.assertNotIn("replaced", output)
        self.assertIn("1 assets stay placed although the manifest lists them as pending: title-theme", output)
        with contextlib.closing(sqlite3.connect(feature_db.DB_PATH)) as other:
            status, placed_at, path = other.execute(
                "SELECT status, placed_at, expected_path FROM pending_assets WHERE asset_id = 'title-theme'"
            ).fetchone()
        self.assertEqual(("placed", "Assets/Audio/BGM/title.ogg"), (status, path))
        self.assertIsNotNone(placed_at)

        changed = dict(stale, description="タイトル画面のBGM")
        output = self.capture(feature_db.import_assets, [changed])
        self.assertIn("1 assets had local values replaced by the manifest: title-theme", output)
        self.assertEqual("placed", self.database_rows()[0][1])

    def bound_entry(self, local_id):
        return {**self.entry, "status": "placed",
                "binding": {"guid": "a" * 32, "localId": local_id, "assetHash": "b" * 64, "targetHash": "c" * 64}}

    def shared_reference(self):
        target = dict(self.entry["target"], object="Title/Credits")
        return dict(self.bound_entry(-8041038728435681692), id="title-theme-ref-1", target=target,
                    description="共有参照 Assets/Scenes/Title.unity / Title/Credits / AudioSource.m_audioClip "
                                "(8300000) （Assets/Audio/PLACEHOLDER_Title.ogg）")

    def test_auto_sync_does_not_overwrite_local_reference_with_reused_id(self):
        child = self.shared_reference()
        self.write_manifest([child])
        self.run_cli("resync-asset", child["id"], "--insert-only")
        before = self.database_rows()
        self.run_cli("resync-asset", child["id"], "--insert-only")
        self.assertEqual(before, self.database_rows())
        self.write_manifest([dict(child, description="別の内容", target=dict(child["target"], object="Title/Different"))])
        with self.assertRaisesRegex(ValueError, "title-theme-ref-1"):
            self.run_cli("resync-asset", child["id"], "--insert-only")
        self.assertEqual(before, self.database_rows())
        self.run_cli("resync-asset", child["id"])
        self.assertNotEqual(before, self.database_rows())

    def reverted_target(self, child):
        path = self.root / child["target"]["file"]
        path.parent.mkdir(parents=True)
        path.write_bytes(b"%YAML 1.1\n--- !u!1 &1\nGameObject: {}\n")
        Path(str(path) + ".meta").write_bytes(b"meta")

    def test_explicit_revert_removes_only_the_named_additional_binding(self):
        child = self.shared_reference()
        self.reverted_target(child)
        other = dict(self.minimal, feature="Audio", status="placed")
        self.capture(feature_db.import_assets, [self.entry, child, other])
        self.write_manifest([self.entry])
        before = self.manifest.read_bytes()
        with self.assertRaises(ValueError):
            self.run_cli("resync-asset", child["id"])
        self.assertEqual(len(self.database_rows()), 3)
        output = self.run_cli("resync-asset", child["id"], "--remove-reverted-ref")
        self.assertIn(child["id"], output)
        self.assertEqual(before, self.manifest.read_bytes())
        for _ in range(2):
            self.run_cli("export-assets")
            self.assertEqual([self.entry, other], self.manifest_entries())
            self.run_cli("import-assets", "--file", str(self.manifest))

    def test_revert_requires_absent_child_and_pending_matching_parent(self):
        child = self.shared_reference()
        self.capture(feature_db.import_assets, [child])
        for entries in ([], [self.entry, child], [dict(self.entry, status="placed")],
                        [dict(self.entry, placeholder="Assets/Audio/PLACEHOLDER_other.ogg")],
                        [dict(self.entry, target=child["target"])], [dict(self.entry, target=None)],
                        [dict(self.entry, feature="Other")], [dict(self.entry, type="Video")]):
            with self.subTest(entries=entries):
                self.write_manifest(entries)
                with self.assertRaises(ValueError):
                    self.run_cli("resync-asset", child["id"], "--remove-reverted-ref")
                self.assertEqual(entries, self.manifest_entries())
                self.assertEqual(len(self.database_rows()), 1)

    def test_cannot_remove_an_ordinary_record_or_invalid_binding(self):
        child = self.shared_reference()
        self.write_manifest([self.entry])
        invalid = [dict(child, id=key) for key in ("other", "title-theme-ref-0", "title-theme-ref-01",
                                                    "title-theme-ref-1-ref-2", "title-theme-ref-1x")]
        for entry in [*invalid, dict(child, description="local notes"),
                      dict(child, path=child["placeholder"]), {k: v for k, v in child.items() if k != "binding"}]:
            with self.subTest(entry=entry):
                self.capture(feature_db.import_assets, [entry])
                before = self.database_rows()
                with self.assertRaises(ValueError):
                    self.run_cli("resync-asset", entry["id"], "--remove-reverted-ref")
                self.assertEqual(before, self.database_rows())
        self.capture(feature_db.import_assets, [child])
        with contextlib.closing(sqlite3.connect(feature_db.DB_PATH)) as conn:
            with conn:
                conn.execute("UPDATE pending_assets SET binding_json='{}' WHERE asset_id=?", (child["id"],))
        with self.assertRaises(ValueError):
            self.run_cli("resync-asset", child["id"], "--remove-reverted-ref")
        self.assertEqual(before, self.database_rows())

    def test_cannot_remove_before_target_reverted(self):
        child = self.shared_reference()
        path = self.root / child["target"]["file"]
        path.parent.mkdir(parents=True)
        path.write_bytes(b"saved")
        Path(str(path) + ".meta").write_bytes(b"meta")
        child["binding"]["targetHash"] = hashlib.sha256(
            hashlib.sha256(b"saved").digest() + hashlib.sha256(b"meta").digest()).hexdigest()
        self.capture(feature_db.import_assets, [child])
        self.write_manifest([self.entry])
        with self.assertRaisesRegex(ValueError, "target"):
            self.run_cli("resync-asset", child["id"], "--remove-reverted-ref")
        self.assertEqual(1, len(self.database_rows()))
        path.write_bytes(b"%YAML 1.1\n--- !u!1 &1\nGameObject: {}\n")
        self.run_cli("resync-asset", child["id"], "--remove-reverted-ref")
        self.assertEqual([], self.database_rows())

    def test_removal_requires_readable_target(self):
        child = self.shared_reference()
        self.capture(feature_db.import_assets, [child])
        self.write_manifest([self.entry])
        with self.assertRaisesRegex(ValueError, "target"):
            self.run_cli("resync-asset", child["id"], "--remove-reverted-ref")
        self.reverted_target(child)
        (self.root / child["target"]["file"]).write_bytes(b"binary")
        with self.assertRaisesRegex(ValueError, "target"):
            self.run_cli("resync-asset", child["id"], "--remove-reverted-ref")
        self.assertEqual(1, len(self.database_rows()))

    def test_cannot_remove_shared_ref_after_unrelated_change(self):
        child = self.shared_reference()
        path = self.root / child["target"]["file"]
        path.parent.mkdir(parents=True)
        meta = Path(str(path) + ".meta")
        data = ("%YAML 1.1\n  m_audioClip: {fileID: -8041038728435681692, guid: "
                + child["binding"]["guid"] + ", type: 3}\n").encode()
        path.write_bytes(data)
        meta.write_bytes(b"meta")
        child["binding"]["targetHash"] = hashlib.sha256(
            hashlib.sha256(data).digest() + hashlib.sha256(meta.read_bytes()).digest()).hexdigest()
        self.capture(feature_db.import_assets, [child])
        self.write_manifest([self.entry])
        for suffix, meta_value in [(b"", b"changed"), (b"  volume: 0\n", b"meta")]:
            path.write_bytes(data + suffix)
            meta.write_bytes(meta_value)
            with self.assertRaisesRegex(ValueError, "target"):
                self.run_cli("resync-asset", child["id"], "--remove-reverted-ref")
            self.assertEqual(1, len(self.database_rows()))

    def test_reverted_binding_transaction_aborts_when_manifest_changes(self):
        child = self.shared_reference()
        self.reverted_target(child)
        self.capture(feature_db.import_assets, [child])
        original = feature_db._database_rows
        for later in ([self.entry, child], [dict(self.entry, status="placed")]):
            self.write_manifest([self.entry])

            def restore_during_read(conn, ids):
                self.write_manifest(later)
                return original(conn, ids)

            with patch.object(feature_db, "_database_rows", side_effect=restore_during_read):
                with self.assertRaises(ValueError):
                    self.run_cli("resync-asset", child["id"], "--remove-reverted-ref")
            self.assertEqual(later, self.manifest_entries())
            self.assertEqual(1, len(self.database_rows()))

    def test_resync_after_git_revert_clears_only_selected_binding_and_omitted_path(self):
        original = dict(self.entry)
        del original["path"]
        other = dict(self.minimal, feature="Audio")
        self.capture(feature_db.import_assets, [self.bound_entry(8041038728435681692), other])
        self.capture(feature_db.bind_asset, other["id"])
        self.write_manifest([original, other])
        before = self.manifest.read_bytes()
        self.run_cli("import-assets", "--file", str(self.manifest))
        self.assertEqual("placed", self.database_rows()[1][1])
        result = self.run_cli("resync-asset", "title-theme")
        self.assertIn("title-theme", result)
        self.assertIn("placed -> pending", result)
        self.assertEqual(before, self.manifest.read_bytes())
        with contextlib.closing(sqlite3.connect(feature_db.DB_PATH)) as conn:
            self.assertEqual((None, None), conn.execute(
                "SELECT expected_path, placed_at FROM pending_assets WHERE asset_id='title-theme'").fetchone())
        for _ in range(2):
            self.run_cli("import-assets", "--file", str(self.manifest))
            self.run_cli("export-assets")
            self.assertEqual([original, dict(other, status="placed")], self.manifest_entries())

    def test_resync_placed_to_placed_restores_exact_subasset_and_keeps_unrelated_local_data(self):
        a, b = self.bound_entry(8041038728435681692), self.bound_entry(-21847483648)
        other = dict(self.minimal, feature="Audio", description="local")
        self.capture(feature_db.import_assets, [b, other])
        self.write_manifest([a, dict(other, description="shared")])
        self.run_cli("resync-asset", "title-theme")
        self.run_cli("export-assets")
        self.assertEqual([a, other], self.manifest_entries())
        self.run_cli("import-assets", "--file", str(self.manifest))
        self.run_cli("export-assets")
        self.assertEqual([a, other], self.manifest_entries())
        self.assertIn("8041038728435681692", self.run_cli("assets", "--status", "placed"))

    def test_legacy_placed_and_new_binding_round_trip_without_changing_id_or_type(self):
        legacy = dict(self.entry, id="older", status="placed")
        entries = [legacy, self.bound_entry(-8041038728435681692)]
        self.capture(feature_db.import_assets, entries)
        self.write_manifest(entries)
        self.run_cli("export-assets")
        self.assertEqual(entries, self.manifest_entries())

    def test_invalid_binding_or_missing_resync_id_cannot_change_local_progress(self):
        self.register(self.entry)
        self.capture(feature_db.bind_asset, "title-theme")
        before = self.database_rows()
        for args in [(), ("title-theme", "other"), ("missing",)]:
            with self.assertRaises(ValueError):
                self.run_cli("resync-asset", *args)
        asset = self.bound_entry(5)
        for field, bad in [("unexpected", 1), ("guid", "unknown"), ("localId", True), ("localId", 2**63),
                           ("localId", "123"), ("localId", 0), ("targetHash", None), ("assetHash", "A")]:
            with self.subTest(field=field, bad=bad):
                self.write_manifest([dict(asset, binding=dict(asset["binding"], **{field: bad}))])
                with self.assertRaisesRegex(ValueError, "title-theme"):
                    self.run_cli("resync-asset", "title-theme")
        for invalid in [dict(asset, status="pending"), dict(asset, path=None), dict(asset, target={}),
                        dict(asset, binding=None), dict(asset, extra=42)]:
            with self.assertRaises(ValueError):
                self.capture(feature_db.import_assets, [invalid])
        self.assertEqual(before, self.database_rows())

    def test_resync_db_failure_is_atomic_and_identifies_recovery(self):
        self.register(self.entry)
        self.capture(feature_db.bind_asset, "title-theme")
        self.write_manifest([self.entry])
        before = self.manifest.read_bytes()
        with contextlib.closing(sqlite3.connect(feature_db.DB_PATH)) as conn:
            conn.execute("CREATE TRIGGER fail_update BEFORE UPDATE ON pending_assets "
                         "BEGIN SELECT RAISE(ABORT, 'write failed'); END")
        with self.assertRaisesRegex(ValueError, "resync-asset title-theme"):
            self.run_cli("resync-asset", "title-theme")
        self.assertEqual(before, self.manifest.read_bytes())
        self.assertEqual("placed", self.database_rows()[0][1])

    def test_resync_rolls_back_if_the_selected_manifest_entry_changes_while_waiting_for_db(self):
        self.register(self.entry)
        self.capture(feature_db.bind_asset, "title-theme")
        before = self.database_rows()
        original_rows = feature_db._database_rows
        for later in ([], [self.bound_entry(99)]):
            self.write_manifest([self.entry])

            def change_while_importing(conn, ids):
                self.write_manifest(later)
                return original_rows(conn, ids)

            with patch.object(feature_db, "_database_rows", side_effect=change_while_importing):
                with self.assertRaisesRegex(ValueError, "title-theme.*changed"):
                    self.run_cli("resync-asset", "title-theme")
            self.assertEqual(later, self.manifest_entries())
            self.assertEqual(before, self.database_rows())

    def test_asset_registration_rejects_invalid_values_before_writing(self):
        for override in ({"path": "../outside.ogg"}, {"description": ""}):
            entry = dict(self.entry, **override)
            with self.subTest(override=override), self.assertRaises(ValueError):
                self.register(entry)
        self.assertEqual([], self.database_rows())
        self.assertFalse(self.manifest.exists())

        self.capture(feature_db.add_asset, "cave-ambience", "Audio", "Audio", "洞窟の環境音", "", "low",
                     None, "", "", "")
        self.assertEqual([{"id": "cave-ambience", "feature": "Audio", "type": "Audio", "description": "洞窟の環境音",
                           "priority": "low", "status": "pending"}], self.manifest_entries())
        with contextlib.closing(sqlite3.connect(feature_db.DB_PATH)) as other:
            self.assertEqual((None, None), other.execute(
                "SELECT format, target_gameobject FROM pending_assets WHERE asset_id = 'cave-ambience'").fetchone())

    def add_legacy_row(self, asset_id, path, status="pending"):
        """A row written by an older version, which stored blanks for omitted values and checked no paths."""
        with contextlib.closing(sqlite3.connect(feature_db.DB_PATH)) as other, other:
            other.execute("""
                INSERT INTO pending_assets (asset_id, feature_id, asset_type, description, format, expected_path,
                                            target_gameobject, target_component, target_property, status)
                SELECT ?, id, 'Audio', '古い素材', '', ?, '', '', '', ? FROM features WHERE name = 'Audio'
            """, (asset_id, path, status))

    def test_legacy_asset_rows_export_blanks_as_absent_and_invalid_rows_name_the_fix(self):
        self.add_legacy_row("blank", "Assets/Audio/blank.ogg")
        self.add_legacy_row("outside", "/outside.ogg", status="placed")
        with self.assertRaisesRegex(ValueError, "outside.*import-assets"):
            feature_db.export_assets()
        with self.assertRaisesRegex(ValueError, "outside.*import-assets"):
            feature_db.bind_asset("outside")

        fixed = {"id": "outside", "feature": "Audio", "type": "Audio", "description": "古い素材",
                 "priority": "medium", "path": "Assets/Audio/outside.ogg", "status": "pending"}
        output = self.capture(feature_db.import_assets, [fixed])
        self.assertIn("replaced by the manifest: outside", output)
        self.assertIn("stay placed although the manifest lists them as pending: outside", output)
        self.capture(feature_db.export_assets)
        self.assertEqual([
            {"id": "blank", "feature": "Audio", "type": "Audio", "description": "古い素材",
             "priority": "medium", "path": "Assets/Audio/blank.ogg", "status": "pending"},
            dict(fixed, status="placed"),
        ], self.manifest_entries())

    def test_normal_import_repairs_invalid_legacy_description_without_erasing_valid_local_path(self):
        self.register(self.entry)
        with contextlib.closing(sqlite3.connect(feature_db.DB_PATH)) as conn, conn:
            conn.execute("UPDATE pending_assets SET description=''")
        self.capture(feature_db.import_assets, [dict(self.entry, path=None)])
        self.assertEqual(self.entry['path'], self.database_rows()[0][3])

    def placeholder_project(self):
        audio = self.root / "Assets" / "Audio"
        audio.mkdir(parents=True)
        for name in ("PLACEHOLDER_Title.ogg", "PLACEHOLDER_Cave.ogg"):
            (audio / name).write_bytes(b"")
            (audio / (name + ".meta")).write_text("guid: 0\n", encoding="utf-8")
        scenes = self.root / "Assets" / "Scenes"
        scenes.mkdir()
        (scenes / "Title.unity").write_text("\n".join((
            "--- !u!1 &1", "GameObject:", "  m_Name: '[PLACEHOLDER] Gate'",
            "--- !u!1 &2", "GameObject:", "  m_Name: '[PLACEHOLDER] Torch'",
            "--- !u!1 &3", "GameObject:", "  m_Name: '[PLACEHOLDER] Torch'",
            "--- !u!1 &4", "GameObject:", "  m_Name: Main Camera",
            "--- !u!1001 &5", "PrefabInstance:", "    - target: {fileID: 1}",
            "      propertyPath: m_Name", "      value: '[PLACEHOLDER] Door'",
        )) + "\n", encoding="utf-8")

    def object_entry(self, asset_id, path, status="pending"):
        return {"id": asset_id, "feature": "Audio", "type": "Model", "description": "仮の見た目",
                "priority": "low", "target": {"file": "Assets/Scenes/Title.unity", "object": path}, "status": status}

    def file_entry(self, asset_id, name, status="pending"):
        return {"id": asset_id, "feature": "Audio", "type": "Audio", "description": "仮の音",
                "priority": "low", "placeholder": "Assets/Audio/" + name, "status": status}

    def test_asset_manifest_check_reports_unlisted_placeholders_and_pending_assets_without_one(self):
        self.placeholder_project()
        self.write_manifest([
            self.entry,
            self.object_entry("gate", "Root/[PLACEHOLDER] Gate"),
            self.object_entry("torch", "Root/[PLACEHOLDER] Torch"),
            self.object_entry("removed-object", "[PLACEHOLDER] Removed"),
            self.file_entry("gone-file", "PLACEHOLDER_Gone.ogg"),
            self.file_entry("replaced-file", "PLACEHOLDER_Old.ogg", status="placed"),
        ])
        result = feature_db.check_asset_manifest()
        self.assertEqual(["Assets/Audio/PLACEHOLDER_Cave.ogg"], result["files"])
        self.assertEqual([("Assets/Scenes/Title.unity", "[PLACEHOLDER] Door"),
                          ("Assets/Scenes/Title.unity", "[PLACEHOLDER] Torch")], result["objects"])
        self.assertEqual(["gone-file", "removed-object"], result["gone"])
        with self.assertRaises(SystemExit) as raised:
            self.run_cli("check-asset-manifest")
        self.assertEqual(1, raised.exception.code)

    def test_asset_manifest_check_passes_when_every_placeholder_is_listed(self):
        self.placeholder_project()
        self.write_manifest([
            self.entry,
            self.file_entry("cave", "PLACEHOLDER_Cave.ogg"),
            self.object_entry("gate", "[PLACEHOLDER] Gate"),
            self.object_entry("torch", "Root/[PLACEHOLDER] Torch"),
            self.object_entry("other-torch", "Other/[PLACEHOLDER] Torch"),
            self.object_entry("door", "Door/[PLACEHOLDER] Door"),
        ])
        output = self.run_cli("check-asset-manifest")
        self.assertIn("lists all 2 placeholder files and 4 placeholder objects", output)


if __name__ == "__main__":
    unittest.main()
