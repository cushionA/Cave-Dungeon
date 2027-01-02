"""実際のコマンドと同じ Git 対象から、台帳にない収録素材を見つける。"""
from contextlib import redirect_stdout
from io import StringIO
import json
from pathlib import Path
import subprocess
import tempfile
import unittest

import asset_inventory as inventory


class InventoryTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name).resolve()
        subprocess.run(["git", "init", "-q", str(self.root)], check=True)
        self.put("designs/asset-manifest.json", "[]")
        self.listing = self.put("designs/asset-inventory.json", "{}")
        self.scene = "Assets/Scenes/ExpeditionBootstrap.unity"
        self.put("ProjectSettings/EditorBuildSettings.asset", f"  - enabled: 1\n    path: {self.scene}\n")
        self.put(self.scene, self.ref("b"), "a")
        self.prefab = self.put("Assets/MyAsset/Hero.prefab", self.ref("c"), "b")
        self.mesh = self.put("Assets/Models/Hero.fbx", "", "c")
        self.put("Assets/Drafts/Unused.mat", "", "d")
        self.put("Assets/AddressableAssetsData/AddressableAssetSettings.asset",
                 "  m_GroupAssets:\n  - " + self.ref("e") + "  m_BuildSettings:\n", "f")
        self.group = self.put("Assets/AddressableAssetsData/AssetGroups/UI.asset",
                              "  - m_GUID: " + "1"*32 + "\n    m_Address: menus\n  m_SchemaSet:\n    - " + self.ref("2"), "e")
        self.schema = self.put("Assets/AddressableAssetsData/AssetGroups/Schemas/UI.asset",
                               "  m_IncludeInBuild: 1\n  m_IncludeAddressInCatalog: 0\n", "2")
        self.view = self.put("Assets/MyAsset/UI/Menu.uss", 'a { background-image: url("My%20Icon.png"); }', "1")
        self.put("Assets/MyAsset/UI/My Icon.png", "", "3")

    @staticmethod
    def ref(key):
        return "{fileID: 11400000, guid: " + key*32 + ", type: 2}\n"

    def put(self, name, data, key=None):
        p = self.root / name
        p.parent.mkdir(parents=True, exist_ok=True)
        p.write_text(("%YAML 1.1\n" if key and p.suffix in (".unity", ".prefab", ".asset", ".mat") else "") + data)
        if key:
            Path(str(p) + ".meta").write_text("guid: " + key*32 + "\n")
        return p

    def run_check(self, *args, code=0):
        with redirect_stdout(StringIO()) as out:
            status = inventory.main([*args, "--json"], root=self.root)
        data = json.loads(out.getvalue())
        self.assertEqual(code, status, data)
        return data

    def test_private_dialogue_registration_is_external_only_for_git_inventory(self):
        key = "720348da784b8fa49a7c48365da6f1b1"
        self.group.write_text(self.group.read_text().replace("1"*32, key))
        assets = {b"e"*32: self.group, b"2"*32: self.schema}
        entries = inventory.build.included_catalog_entries
        with self.assertRaisesRegex(ValueError, "Missing Addressable asset"):
            list(entries(assets, root=self.root))
        self.assertEqual([], list(entries(assets, root=self.root, allow_packages=True)))
        self.group.write_text(self.group.read_text().replace(key, "f"*32))
        with self.assertRaisesRegex(ValueError, "Missing Addressable asset"):
            list(entries(assets, root=self.root, allow_packages=True))

    def test_preview_uses_scene_and_catalog_and_explicit_write_is_idempotent(self):
        report = self.run_check(code=1)
        self.assertEqual(4, len(report["added"]))
        self.assertIn("Assets/MyAsset/UI/My Icon.png", report["added"])
        self.assertIn("Assets/MyAsset/Hero.prefab", str(report["via"]["Assets/Models/Hero.fbx"]))
        self.assertEqual("{}", self.listing.read_text())
        self.run_check("--write")
        before = self.listing.read_bytes()
        self.assertEqual("c"*32, json.loads(before)["Assets/Models/Hero.fbx"])
        self.run_check("--write")
        self.assertEqual(before, self.listing.read_bytes())
        self.assertEqual([], self.run_check()["errors"])

    def test_changed_guid_and_unreferenced_records_are_different(self):
        self.run_check("--write")
        self.schema.write_text("  m_IncludeInBuild: 0\n")
        self.assertEqual(2, len(self.run_check()["unused"]))
        self.put("Assets/MyAsset/UI/My Icon.png", "", "4")
        self.schema.write_text("  m_IncludeInBuild: 1\n")
        self.assertIn("Assets/MyAsset/UI/My Icon.png", self.run_check(code=1)["changed"])

    def test_old_guid_in_a_live_reference_cannot_be_pruned_as_unused(self):
        self.run_check("--write")
        before = self.listing.read_bytes()
        meta = Path(str(self.mesh) + ".meta")
        meta.write_text("guid: " + "8"*32)
        for missing in (False, True):
            if missing:
                self.mesh.unlink()
                meta.unlink()
            report = self.run_check("--write", code=1)
            self.assertIn("Hero.fbx", str(report["errors"]))
            self.assertIn("Hero.prefab", str(report["errors"]))
            self.assertEqual(before, self.listing.read_bytes())

    def test_old_guid_referenced_only_by_an_importer_is_also_protected(self):
        self.prefab.write_text("%YAML 1.1\n")
        meta = Path(str(self.prefab) + ".meta")
        meta.write_text(meta.read_text() + "  external: " + self.ref("c"))
        self.run_check("--write")
        Path(str(self.mesh) + ".meta").unlink()
        self.assertIn("Hero.prefab.meta", str(self.run_check("--write", code=1)["errors"]))

    def test_addressable_folder_and_meta_remaps_including_cycles(self):
        self.group.write_text(self.group.read_text().replace("1"*32, "5"*32))
        self.put("Assets/Drafts.meta", "guid: " + "5"*32)
        self.put("Assets/Models/Hero.fbx.meta", "guid: " + "c"*32 + "\n  other: " + self.ref("6"))
        self.put("Assets/Fur.mat", self.ref("b"), "6")
        new = self.run_check(code=1)["added"]
        self.assertIn("Assets/Fur.mat", new)
        self.assertIn("Assets/Drafts/Unused.mat", new)
        self.assertNotIn("Assets/MyAsset/UI/Menu.uss", new)

    def test_build_inclusions_and_explicit_scene_selection(self):
        self.put("Assets/Resources/Loot.png", "", "7")
        self.put("Assets/StreamingAssets/dialog.json", "{}", "8")
        self.put("Assets/Editor/Resources/Editor.png", "", "9")
        other = self.put("Assets/Scenes/Other.unity", self.ref("d"), "0")
        new = self.run_check(code=1)["added"]
        self.assertIn("Assets/Resources/Loot.png", new)
        self.assertIn("Assets/StreamingAssets/dialog.json", new)
        self.assertNotIn("Assets/Editor/Resources/Editor.png", new)
        self.run_check("--write")
        errors = inventory.release_errors(self.root, [other.relative_to(self.root)])
        self.assertIn("Assets/Drafts/Unused.mat", str(errors))
        self.assertNotIn("Assets/MyAsset/UI/Menu.uss", str(errors))

    def test_manifest_owns_promoted_files_and_its_target_is_not_an_entry(self):
        self.put("designs/asset-manifest.json", json.dumps([
            dict(id="model", feature="test", description="hero", status="placed", type="Model",
                 placeholder="Assets/PLACEHOLDER_Hero.fbx", path="Assets/Models/Hero.fbx",
                 target=dict(file="Assets/MyAsset/Hero.prefab"))]))
        new = self.run_check(code=1)["added"]
        self.assertNotIn("Assets/Models/Hero.fbx", new)
        self.assertIn("Assets/MyAsset/Hero.prefab", new)

    def test_unlisted_placeholder_cannot_be_registered_as_normal(self):
        self.put("Assets/PLACEHOLDER_Test.mat", "", "7")
        self.prefab.write_text("%YAML 1.1\n" + self.ref("7"))
        self.assertIn("PLACEHOLDER_Test.mat", str(self.run_check("--write", code=1)["errors"]))
        self.assertEqual("{}", self.listing.read_text())

    def test_proposed_swap_can_pre_register_dependencies_without_approving_the_candidate(self):
        self.put("Assets/New.mat", self.ref("7"), "8")
        self.put("Assets/Textures/Flame.png", "", "7")
        self.run_check("--candidate", "Assets/New.mat", "--write")
        content = json.loads(self.listing.read_text())
        self.assertIn("Assets/Textures/Flame.png", content)
        self.assertNotIn("Assets/New.mat", content)
        self.prefab.write_text("%YAML 1.1\n" + self.ref("7"))
        self.run_check()

    def test_always_included_asset_without_meta_is_not_silently_skipped(self):
        for path in ("Assets/Resources/Orphan.png", "Assets/StreamingAssets/data.bin"):
            with self.subTest(path=path):
                asset = self.put(path, "")
                with self.assertRaisesRegex(ValueError, path):
                    self.run_check("--write")
                asset.unlink()
                self.assertEqual("{}", self.listing.read_text())

    def test_unquoted_ui_url_and_serialized_dependency_with_unusual_extension(self):
        self.view.write_text("a { background-image: url( My%20Icon.png ); }")
        self.prefab.write_text("%YAML 1.1\n" + self.ref("7"))
        self.put("Assets/Sky.lighting", "%YAML 1.1\n" + self.ref("c"), "7")
        new = self.run_check(code=1)["added"]
        self.assertIn("Assets/Models/Hero.fbx", new)
        self.assertIn("Assets/MyAsset/UI/My Icon.png", new)

    def test_missing_catalog_schema_cannot_remove_an_entire_group(self):
        self.run_check("--write")
        before = self.listing.read_bytes()
        self.schema.unlink()
        with self.assertRaisesRegex(ValueError, "schema"):
            self.run_check("--write")
        self.assertEqual(before, self.listing.read_bytes())

    def test_missing_scene_metadata_cannot_empty_inventory(self):
        self.run_check("--write")
        before = self.listing.read_bytes()
        (self.root / (self.scene + ".meta")).unlink()
        with self.assertRaises(ValueError):
            self.run_check("--write")
        self.assertEqual(before, self.listing.read_bytes())

    def audio(self, path="Assets/Audio/Voice.ogg"):
        asset = self.put(path, "", "7")
        Path(str(asset) + ".meta").write_text("guid: " + "7"*32 + "\nAudioImporter:\n  externalObjects: {}\n")
        clip = self.ref("7").replace("11400000", "8300000")
        self.prefab.write_text("%YAML 1.1\n  m_audioClip: " + clip + "  m_Resource: " + clip)
        return asset

    def test_audio_dependency_stops_at_shared_addressable_even_in_a_cycle(self):
        links = {"stage": ["sword"], "sword": ["attack"], "attack": ["sword", "clip"]}
        seeds = [("stage", "Addressables Stage / boss"), ("sword", "Addressables Weapons / blade")]
        self.assertEqual({"clip": ["Addressables Weapons"]}, inventory.audio_groups(links, seeds, ["clip"]))
        seeds.append(("stage", "Build Settings"))
        self.assertEqual(["Addressables Weapons", "Build Settings"],
                         inventory.audio_groups(links, seeds, ["clip"])["clip"])

    def test_shared_clip_reports_scene_and_addressable_owners_and_stops_at_explicit_group(self):
        path = "Assets/Audio/Voice.ogg"
        self.audio(path)
        card = "Assets/MyAsset/Card.asset"
        self.put(card, "  sound: " + self.ref("7").replace("11400000", "8300000"), "4")
        self.group.write_text(self.group.read_text().replace("  m_SchemaSet:",
            "  - m_GUID: " + "4"*32 + "\n    m_Address: card\n  m_SchemaSet:"))
        report = self.run_check(code=1)
        self.assertEqual(["Addressables UI", "Build Settings"], report["audioGroups"][path])
        self.group.write_text(self.group.read_text().replace("  m_SchemaSet:",
            "  - m_GUID: " + "7"*32 + "\n    m_Address: clip\n  m_SchemaSet:"))
        report = self.run_check(code=1)
        # Player の直接参照はアドレス登録しても残る。
        self.assertEqual(["Addressables UI", "Build Settings"], report["audioGroups"][path])
        self.prefab.write_text("%YAML 1.1\n  m_Resource: {fileID: 0}\n")
        self.assertEqual(["Addressables UI"], self.run_check(code=1)["audioGroups"][path])

    def test_audio_source_checks_new_and_legacy_fields_without_double_counting(self):
        path = "Assets/Audio/Voice.ogg"
        self.audio(path)
        report = self.run_check(code=1)
        self.assertIn(path, report["added"])
        self.assertEqual([path], list(report["audio"]))
        self.run_check("--write")
        self.prefab.write_text("%YAML 1.1\n  m_Resource: " + self.ref("7").replace("11400000", "8300000"))
        self.assertIn(path, self.run_check()["audio"])

    def test_missing_or_ignored_audio_body_cannot_be_approved_by_write(self):
        path = "Assets/Audio/Voice.ogg"
        audio = self.audio(path)
        self.put(".gitignore", "*.ogg\n")
        self.assertIn(path, str(self.run_check("--write", code=1)["errors"]))
        audio.unlink()
        self.assertIn(path, str(self.run_check("--write", code=1)["errors"]))
        Path(str(audio) + ".meta").unlink()
        self.assertIn("7"*32, str(self.run_check("--write", code=1)["errors"]))
        self.assertEqual("{}", self.listing.read_text())

    def test_audio_metadata_without_body_in_streaming_assets_is_not_a_draft(self):
        self.put(".gitignore", "*.mp3\n")
        self.put("Assets/Audio/Studio.mp3", "", "6")
        self.run_check("--write")
        path = "Assets/StreamingAssets/Voice.mp3"
        self.put(path, "", "7")
        self.assertIn(path, str(self.run_check("--write", code=1)["errors"]))

    def test_asset_reference_without_audio_body_is_reported_even_without_fileid(self):
        audio = self.audio()
        self.prefab.write_text("%YAML 1.1\n  m_AssetGUID: " + "7"*32 + "\n")
        audio.unlink()
        self.assertIn("Voice.ogg", str(self.run_check("--write", code=1)["errors"]))

    def test_candidate_with_unresolved_audio_cannot_be_pre_registered(self):
        self.put("Assets/New.prefab", self.ref("9").replace("11400000", "8300000"), "8")
        report = self.run_check("--candidate", "Assets/New.prefab", "--write", code=1)
        self.assertIn("9"*32, str(report["errors"]))
        self.assertEqual("{}", self.listing.read_text())

    def test_ordinary_audio_requires_consistent_file_id_and_type(self):
        self.audio()
        self.run_check("--write")
        source = self.prefab.read_text()
        for bad in (source.replace("8300000", "8800000"), source.replace("7"*32, "1"*32)):
            self.prefab.write_text(bad)
            self.assertIn("AudioClip", str(self.run_check("--write", code=1)["errors"]))

    def test_ignored_music_without_meta_in_always_included_folders_is_detected(self):
        self.put(".gitignore", "*.mp3\nAssets/Private/\n")
        self.put("Assets/Private/Resources/Demo.mp3", "")
        self.run_check("--write")
        for path in ("Assets/StreamingAssets/Voice.mp3", "Assets/Game/Resources/BGM.mp3"):
            with self.subTest(path=path):
                asset = self.put(path, "")
                errors = inventory.release_errors(self.root, [Path(self.scene)])
                self.assertIn(path, str(errors))
                self.assertNotIn("Demo.mp3", str(errors))
                self.assertIn(path, str(self.run_check("--write", code=1)["errors"]))
                asset.unlink()

    def test_commented_out_style_and_uxml_links_are_not_uses(self):
        self.view.write_text('/*\n url("My%20Icon.png") */\n')
        self.assertNotIn("Assets/MyAsset/UI/My Icon.png", self.run_check(code=1)["added"])
        self.view.write_text('<!-- <Style src="My%20Icon.png" /> -->\n')
        self.assertNotIn("Assets/MyAsset/UI/My Icon.png", self.run_check(code=1)["added"])

    def test_registered_image_used_by_path_cannot_disappear_without_an_error(self):
        self.run_check("--write")
        before = self.listing.read_bytes()
        (self.root / "Assets/MyAsset/UI/My Icon.png.meta").unlink()
        self.assertIn("My Icon.png", str(self.run_check("--write", code=1)["errors"]))
        self.assertEqual(before, self.listing.read_bytes())

    def test_invalid_inventory_is_never_overwritten(self):
        original = '{"Assets/B.mat":"bad","Assets/B.mat":"other"}'
        self.listing.write_text(original)
        with self.assertRaises(ValueError):
            self.run_check("--write")
        self.assertEqual(original, self.listing.read_text())


if __name__ == "__main__":
    unittest.main()
