import argparse
import json
from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest.mock import patch

import build_player


class PlayerBuildTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.tmp = Path(temp.name)
        self.project = self.tmp / "project"
        for name in ("Assets", "Packages", "ProjectSettings"):
            (self.project / name).mkdir(parents=True)
        (self.project / "Packages/manifest.json").write_text('{"dependencies": {}}')
        self.scene = "Assets/Scenes/Actual.unity"
        self.demo = "Assets/Vendor/Demo/Resources/example.ogg"
        self.ui = "Assets/Vendor/Resources/Dialogue UI.prefab"
        self.keep = "Assets/Vendor/Demo/Resources/used.ogg"
        for name in (self.scene, self.demo, self.ui, self.keep):
            f = self.project / name
            f.parent.mkdir(parents=True, exist_ok=True)
            f.write_bytes(name.encode())
            Path(str(f) + ".meta").write_bytes(b"unchanged " + name.encode())

    def resolved_rider(self):
        name = "com.unity.ide.rider"
        version = "3.1.0"
        fingerprint = "abc1234567" * 4
        cache = self.project / "Library/PackageCache" / f"{name}@{fingerprint[:12]}"
        cache.mkdir(parents=True)
        resolution = self.project / "Library/PackageManager/projectResolution.json"
        resolution.parent.mkdir()
        lock = {"version": version, "source": "registry", "url": "https://packages.unity.com"}
        resolved = {"name": name, "version": version, "source": "registry",
                    "resolvedPath": str(cache), "fingerprint": fingerprint}
        package = {"name": name, "version": version, "_fingerprint": fingerprint}
        (self.project / "Packages/manifest.json").write_text(json.dumps({"dependencies": {name: version}}))
        (self.project / "Packages/packages-lock.json").write_text(json.dumps({"dependencies": {name: lock}}))
        resolution.write_text(json.dumps({"outputs": {f"{name}@{version}": resolved}}))
        (cache / "package.json").write_text(json.dumps(package))
        return cache

    def test_only_the_resolved_rider_package_is_embedded_in_the_build_copy(self):
        cache = self.resolved_rider()
        (cache / "editor.cs").write_text("resolved")
        (cache.parent / "com.unity.ide.rider@000000000000").mkdir()
        stage = self.tmp / "stage"
        build_player.stage_project(self.project, stage, [])
        package = Path("Packages/com.unity.ide.rider")
        self.assertEqual((stage / package / "editor.cs").read_text(), "resolved")
        (stage / package / "editor.cs").write_text("changed")
        self.assertEqual((cache / "editor.cs").read_text(), "resolved")
        self.assertFalse((self.project / package).exists())
        for path in ("Packages/manifest.json", "Packages/packages-lock.json"):
            self.assertEqual((self.project / path).read_bytes(), (stage / path).read_bytes())

    def test_unity_67_stores_the_fingerprint_in_the_install_database(self):
        cache = self.resolved_rider()
        metadata = cache / "package.json"
        package = json.loads(metadata.read_text())
        fingerprint = package.pop("_fingerprint")
        metadata.write_text(json.dumps(package))
        install = self.project / "Library/PackageManager/install.db"
        install.write_text(json.dumps({"packages": {package["name"]: {"fingerprint": fingerprint}}}))
        stage = self.tmp / "stage"
        build_player.stage_project(self.project, stage, [])
        self.assertEqual((stage / "Packages/com.unity.ide.rider/package.json").read_bytes(), metadata.read_bytes())
        install.write_text(install.read_text().replace(fingerprint, "0" * 40))
        with self.assertRaisesRegex(ValueError, "com.unity.ide.rider"):
            build_player.stage_project(self.project, self.tmp / "invalid", [])

    def test_unavailable_or_inconsistent_rider_reports_how_to_restore_it(self):
        cache = self.resolved_rider()
        lock = self.project / "Packages/packages-lock.json"
        resolution = self.project / "Library/PackageManager/projectResolution.json"
        metadata = cache / "package.json"
        for index, (path, before, after) in enumerate([
            (lock, "3.1.0", "3.0.0"),
            (lock, "registry", "git"),
            (lock, "packages.unity.com", "example.invalid"),
            (resolution, "registry", "git"),
            (resolution, "PackageCache", "OtherCache"),
            (resolution, None, None),
            (resolution, "abc123", "def456"),
            (metadata, "3.1.0", "3.0.0"),
            (metadata, "com.unity.ide.rider", "other"),
            (metadata, "abc123", "def456"),
            (metadata, None, None),
        ]):
            with self.subTest(path=path, before=before):
                original = path.read_text()
                if before is None:
                    path.unlink()
                else:
                    path.write_text(original.replace(before, after))
                with self.assertRaisesRegex(ValueError, r"com.unity.ide.rider.*Unity.*Package Manager"):
                    build_player.stage_project(self.project, self.tmp / f"stage-{index}", [])
                path.write_text(original)

    def test_existing_embedded_rider_is_preserved(self):
        self.resolved_rider()
        embedded = self.project / "Packages/com.unity.ide.rider"
        embedded.mkdir()
        (embedded / "package.json").write_text('{"name":"com.unity.ide.rider","version":"3.2.0"}')
        stage = self.tmp / "stage"
        build_player.stage_project(self.project, stage, [])
        self.assertEqual((stage / "Packages/com.unity.ide.rider/package.json").read_bytes(),
                         (embedded / "package.json").read_bytes())

    def test_build_copy_excludes_only_listed_audio_from_resources_and_keeps_its_guid(self):
        stage = self.tmp / "stage"
        shader = Path("Library/ShaderCache/shader/test-variant.bin")
        (self.project / shader).parent.mkdir(parents=True)
        (self.project / shader).write_bytes(b"compiled")
        missing = "Assets/Vendor/Demo/Resources/not-installed.ogg"
        excluded = build_player.stage_project(self.project, stage, [self.demo, missing])
        relocated = self.demo.replace("/Resources/", "/PlayerBuildDemoAudio/")
        self.assertEqual(excluded, [self.demo, relocated])
        self.assertEqual((stage / shader).read_bytes(), b"compiled")
        (stage / shader).write_bytes(b"rebuilt")
        self.assertEqual((self.project / shader).read_bytes(), b"compiled")
        for suffix in ("", ".meta"):
            self.assertFalse((stage / (self.demo + suffix)).exists())
            self.assertEqual((stage / (relocated + suffix)).read_bytes(), (self.project / (self.demo + suffix)).read_bytes())
            for keep in (self.keep, self.ui):
                self.assertEqual((stage / (keep + suffix)).read_bytes(), (self.project / (keep + suffix)).read_bytes())

    def test_il2cpp_override_is_for_desktop_copies_only(self):
        with self.assertRaisesRegex(ValueError, "Standalone"):
            build_player.build(argparse.Namespace(target="WebGL", il2cpp=True))

    def test_command_propagates_selection_and_build_failure_and_cleans_stage(self):
        demo_list = self.tmp / "samples.txt"
        demo_list.write_text(self.demo)
        output = self.tmp / "output" / "Test.x86_64"
        report = self.tmp / "report.json"
        args = argparse.Namespace(target="StandaloneLinux64", mode="release", scenes="enabled",
                                  scene=[self.scene], output=output, report=report, il2cpp=True)
        invoked = []
        def run(command, **options):
            invoked.append(command)
            if command[0] == "bash":
                self.assertEqual(command[2:], ["--release", "--scene", self.scene])
                return
            stage = Path(command[2])
            self.assertTrue((stage / self.scene).is_file())
            self.assertEqual(stage.parent.parent, output.parent)
            self.assertEqual((stage.parent / ".gitignore").read_text(), "*\n")
            self.assertIn("CavePlayerBuilder.Build", command)
            self.assertEqual(command[command.index("--output") + 1], str(output))
            request = json.loads(Path(options["env"]["CAVE_PLAYER_BUILD_REQUEST"]).read_text())
            self.assertTrue(request["il2cpp"])
            self.assertEqual(request["scenes"], [self.scene])
            self.assertEqual(request["target"], "StandaloneLinux64")
            self.assertFalse(request["development"])
            self.assertEqual(request["report"], str(report))
            self.assertIn(self.demo, request["forbidden"])
            raise subprocess.CalledProcessError(8, command)

        with patch.object(build_player, "ROOT", self.project), patch.object(build_player, "DEMO_LIST", demo_list), \
                patch.object(subprocess, "run", side_effect=run), self.assertRaises(subprocess.CalledProcessError):
            build_player.build(args)
        self.assertEqual(len(invoked), 2)
        self.assertFalse(Path(invoked[-1][2]).exists())
        self.assertTrue((self.project / self.demo).is_file())

    def test_release_validation_failure_does_not_start_unity(self):
        args = argparse.Namespace(target="WebGL", mode="release", scenes="enabled", scene=None,
                                  output=self.tmp / "out", report=None)
        with patch.object(build_player, "ROOT", self.project), \
                patch.object(subprocess, "run", side_effect=subprocess.CalledProcessError(1, "validate")) as run, \
                self.assertRaises(subprocess.CalledProcessError):
            build_player.build(args)
        self.assertEqual(run.call_count, 1)
        self.assertEqual(run.call_args.args[0][2:], ["--release"])

    def test_mock_uses_expedition_order_and_development_keeps_sample_resources(self):
        demo_list = self.tmp / "samples.txt"
        demo_list.write_text(self.demo)
        for scene in build_player.EXPEDITION:
            (self.project / scene).write_text("scene")
        for mode in ("mock", "development"):
            with self.subTest(mode=mode):
                args = argparse.Namespace(target="WebGL", mode=mode, scenes="expedition", scene=None,
                                          output=self.tmp / "Web", report=None)

                def check(command, **options):
                    if command[0] == "bash":
                        self.assertEqual(command[2], "--dev")
                        self.assertEqual(command[4::2], build_player.EXPEDITION)
                        return
                    request = json.loads(Path(options["env"]["CAVE_PLAYER_BUILD_REQUEST"]).read_text())
                    self.assertEqual(request["scenes"], build_player.EXPEDITION)
                    self.assertEqual(request["development"], mode == "development")
                    self.assertEqual((Path(command[2]) / self.demo).exists(), mode == "development")

                with patch.object(build_player, "ROOT", self.project), patch.object(build_player, "DEMO_LIST", demo_list), \
                        patch.object(subprocess, "run", side_effect=check):
                    build_player.build(args)

    def test_expedition_probe_is_opt_in_and_only_written_to_the_build_copy(self):
        source = Path("Assets/MyAsset/ExpeditionPlayerProbe.cs")
        (self.project / source.parent).mkdir(parents=True, exist_ok=True)
        for scene in build_player.EXPEDITION:
            (self.project / scene).write_text("scene")
        for enabled in (False, True):
            stages = []
            def check(command, **options):
                if command[0] == "unity":
                    stage = Path(command[2])
                    stages.append(stage)
                    self.assertEqual((stage / source).exists(), enabled)
                    if enabled:
                        self.assertIn(b"CAVE_PLAYER_PROBE", (stage / source).read_bytes())
                    self.assertFalse((self.project / source).exists())

            args = ["build_player.py", "--mode", "mock", "--target", "StandaloneLinux64",
                    "--scenes", "expedition", "--output", str(self.tmp / "Test.x86_64")]
            if enabled:
                args.append("--expedition-probe")
            with self.subTest(enabled=enabled), patch.object(build_player, "ROOT", self.project), \
                    patch("sys.argv", args), patch.object(subprocess, "run", side_effect=check):
                build_player.main()
                self.assertEqual(len(stages), 1)
                self.assertFalse(stages[0].exists())
                self.assertFalse((self.project / source).exists())

    def test_expedition_probe_rejects_other_builds_before_running_commands(self):
        for change in (dict(mode="release"), dict(mode="development"), dict(scenes="enabled"),
                       dict(scenes="long-expedition"), dict(target="WebGL"), dict(scene=[self.scene])):
            args = argparse.Namespace(target="StandaloneLinux64", mode="mock", scenes="expedition",
                                      scene=None, expedition_probe=True, output=self.tmp / "out", report=None)
            vars(args).update(change)
            with self.subTest(change=change), patch.object(subprocess, "run") as run:
                with self.assertRaisesRegex(ValueError, "--expedition-probe"):
                    build_player.build(args)
                run.assert_not_called()

    def test_expedition_probe_refuses_to_replace_an_existing_script(self):
        source = self.project / "Assets/MyAsset/ExpeditionPlayerProbe.cs"
        source.parent.mkdir(parents=True, exist_ok=True)
        source.write_text("existing")
        for scene in build_player.EXPEDITION:
            (self.project / scene).write_text("scene")
        args = argparse.Namespace(target="StandaloneLinux64", mode="mock", scenes="expedition",
                                  scene=None, expedition_probe=True, output=self.tmp / "out", report=None)
        with patch.object(build_player, "ROOT", self.project), patch.object(subprocess, "run") as run:
            with self.assertRaises(FileExistsError):
                build_player.build(args)
            self.assertEqual(run.call_count, 1)
            self.assertEqual(source.read_text(), "existing")

    def test_cli_only_long_expedition_selects_the_long_title_with_the_shared_bootstrap(self):
        bootstrap = "Assets/Scenes/ExpeditionBootstrap.unity"
        (self.project / bootstrap).write_text("scene")
        for preset in ("long-expedition", "expedition", "enabled"):
            with self.subTest(preset=preset):
                command = ["build_player.py", "--target", "StandaloneLinux64", "--mode", "mock",
                           "--scenes", preset, "--output", str(self.tmp / "Test.x86_64")]
                requests = []

                def check(command, **options):
                    scenes = [] if preset == "enabled" else [bootstrap]
                    if command[0] == "bash":
                        self.assertEqual(command[4::2], scenes)
                        return
                    request = json.loads(Path(options["env"]["CAVE_PLAYER_BUILD_REQUEST"]).read_text())
                    self.assertEqual(request["scenes"], scenes)
                    requests.append(request["longExpedition"])

                with patch.object(build_player, "ROOT", self.project), patch("sys.argv", command), \
                        patch.object(subprocess, "run", side_effect=check):
                    build_player.main()
                self.assertEqual(requests, [preset == "long-expedition"])

    def test_actual_exclusion_list_contains_only_known_sample_audio(self):
        demos = build_player.DEMO_LIST.read_text().splitlines()
        self.assertEqual(21, len(set(demos)))
        dialogue = [p for p in demos if p.startswith("Assets/Plugins/Pixel Crushers/Dialogue System/Demo/Resources/")
                    and Path(p).suffix == ".ogg"]
        master = [p for p in demos if p.startswith("Assets/Plugins/DarkTonic/MasterAudio/ExampleScenes/Audio/Resources/")
                  and Path(p).name == "hello.mp3"]
        self.assertEqual((18, 3), (len(dialogue), len(master)))

    def test_stage_project_hardlinks_immutable_media_and_copies_editable_assets(self):
        model = self.project / "Assets/Models/Hero.fbx"
        model.parent.mkdir(parents=True, exist_ok=True)
        model.write_bytes(b"fbx-payload")
        Path(str(model) + ".meta").write_text("guid: abc")
        stage = self.tmp / "stage"
        build_player.stage_project(self.project, stage, [self.demo])

        staged_model = stage / "Assets/Models/Hero.fbx"
        self.assertEqual(staged_model.read_bytes(), b"fbx-payload")
        self.assertEqual(model.stat().st_ino, staged_model.stat().st_ino)
        # Editable text assets and .meta files stay isolated copies.
        self.assertNotEqual(Path(str(model) + ".meta").stat().st_ino, Path(str(staged_model) + ".meta").stat().st_ino)
        self.assertNotEqual((self.project / self.scene).stat().st_ino, (stage / self.scene).stat().st_ino)
        self.assertNotEqual((self.project / "Packages/manifest.json").stat().st_ino,
                            (stage / "Packages/manifest.json").stat().st_ino)
        # Relocated demo audio still leaves the source file intact.
        self.assertTrue((self.project / self.demo).is_file())
        self.assertEqual((self.project / self.demo).read_bytes(), self.demo.encode())

    def test_stage_project_falls_back_to_copy_when_hardlink_fails(self):
        model = self.project / "Assets/Models/Hero.fbx"
        model.parent.mkdir(parents=True, exist_ok=True)
        model.write_bytes(b"fbx-payload")
        stage = self.tmp / "stage-fallback"
        with patch("os.link", side_effect=OSError("cross-device link")):
            build_player.stage_project(self.project, stage, [])
        staged_model = stage / "Assets/Models/Hero.fbx"
        self.assertEqual(staged_model.read_bytes(), b"fbx-payload")
        self.assertNotEqual(model.stat().st_ino, staged_model.stat().st_ino)

    def test_stage_project_copy_all_disables_hardlinks(self):
        model = self.project / "Assets/Models/Hero.fbx"
        model.parent.mkdir(parents=True, exist_ok=True)
        model.write_bytes(b"fbx-payload")
        stage = self.tmp / "stage-copy"
        build_player.stage_project(self.project, stage, [], link_media=False)
        staged_model = stage / "Assets/Models/Hero.fbx"
        self.assertEqual(staged_model.read_bytes(), b"fbx-payload")
        self.assertNotEqual(model.stat().st_ino, staged_model.stat().st_ino)

    def test_cli_copy_all_flag_propagates_to_stage_project(self):
        model = self.project / "Assets/Models/Hero.fbx"
        model.parent.mkdir(parents=True, exist_ok=True)
        model.write_bytes(b"fbx-payload")
        command = ["build_player.py", "--target", "StandaloneLinux64", "--mode", "mock",
                   "--copy-all", "--scene", self.scene, "--output", str(self.tmp / "Out/Game.x86_64")]
        observed_inodes = []

        def check(cmd, **options):
            if cmd[0] == "bash":
                return
            staged_model = Path(cmd[2]) / "Assets/Models/Hero.fbx"
            observed_inodes.append(staged_model.stat().st_ino)

        with patch.object(build_player, "ROOT", self.project), patch("sys.argv", command), \
                patch.object(subprocess, "run", side_effect=check):
            build_player.main()
        self.assertEqual(len(observed_inodes), 1)
        self.assertNotEqual(model.stat().st_ino, observed_inodes[0])

    def test_stage_project_does_not_hardlink_minekit_or_symlinked_media(self):
        minekit = self.project / "Assets/Data/Galleries.minekit"
        minekit.parent.mkdir(parents=True, exist_ok=True)
        minekit.write_text('{"rooms":[]}', encoding="utf-8")
        target = self.tmp / "external.fbx"
        target.write_bytes(b"external-fbx")
        link = self.project / "Assets/Models/Linked.fbx"
        link.parent.mkdir(parents=True, exist_ok=True)
        link.symlink_to(target)
        stage = self.tmp / "stage-symlink"
        build_player.stage_project(self.project, stage, [])
        self.assertNotEqual(minekit.stat().st_ino, (stage / "Assets/Data/Galleries.minekit").stat().st_ino)
        self.assertNotEqual(target.stat().st_ino, (stage / "Assets/Models/Linked.fbx").stat().st_ino)


