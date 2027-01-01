import io
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tarfile
import tempfile
import unittest


SCRIPT = Path(__file__).resolve().parents[1] / "scripts/setup-codex-unity.sh"
DEMO = "Assets/Plugins/Pixel Crushers/Quest Machine/Demo"
PREFAB = "Assets/Plugins/Pixel Crushers/Quest Machine/Prefabs/UI/Quest HUD.prefab"
CANVAS = "Assets/Plugins/Pixel Crushers/Dialogue System/Prefabs/Art/Animation/Canvas Group Animator"
EDITOR = "Assets/Editor Default Resources"
DIALOGUE = EDITOR + "/Dialogue System"
QUEST = EDITOR + "/Quest Machine"
REQUIRED = (
    "Assets/Plugins/Sirenix/Assemblies/Sirenix.OdinInspector.Attributes.dll",
    "Assets/Plugins/Sirenix/Assemblies/Sirenix.OdinInspector.Editor.dll",
    "Assets/Plugins/Sirenix/Assemblies/Sirenix.OdinValidator.Editor.dll",
    "Assets/Plugins/DarkTonic/MasterAudio/Scripts/Singleton/MasterAudio.cs",
    "Assets/Plugins/Pixel Crushers/Common/Scripts/Message System/MessageSystem.cs",
    "Assets/Plugins/Pixel Crushers/Dialogue System/Scripts/Manager/DialogueManager.cs",
    "Assets/Plugins/Pixel Crushers/Quest Machine/Scripts/Quest Machine/QuestMachine.cs",
    "Assets/Plugins/Pixel Crushers/LoveHate/Scripts/Core/Faction Members/FactionManager.cs",
    "Assets/Plugins/Pixel Crushers/LoveHate/Scripts/Interaction/Deeds/DeedReporter.cs",
)


@unittest.skipUnless(os.name == "posix", "Bash setup with POSIX command doubles")
class SetupCodexUnityTests(unittest.TestCase):
    def test_nuget_importer_is_pinned_to_resolved_git_commit(self):
        import json
        packages = SCRIPT.parents[1] / "Packages"
        key = "com.github-glitchenzo.nugetforunity"
        url = json.loads((packages / "manifest.json").read_text())["dependencies"][key]
        locked = json.loads((packages / "packages-lock.json").read_text())["dependencies"][key]
        self.assertEqual(locked["version"], url)
        self.assertRegex(locked["hash"], r"^[a-f0-9]{40}$")
        self.assertEqual(locked["hash"], url.partition("#")[2])

    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.folder = Path(temp.name)
        self.project = self.folder / "dummy project"
        self.write("ProjectSettings/ProjectVersion.txt", "m_EditorVersion: 6000.7.0f1\n")

        # Only these commands are visible. No real installer, CLI, or user credentials are used.
        tools = self.folder / "bin"
        tools.mkdir()
        for name in ("bash", "dirname", "mkdir", "mktemp", "rm"):
            (tools / name).symlink_to(shutil.which(name))
        (tools / "python3").symlink_to(sys.executable)
        doubles = {
            "uname": 'if [ "$1" = "-m" ]; then echo x86_64; else echo Linux; fi',
            "id": "echo 0",
            "apt-get": "exit 0",
            "apt-cache": "exit 0",
            "unity": """if [ "$1" = run ]; then echo "$*" >> "$HOME/editor-runs"; fi
echo '{"success":true,"data":{"active":true,"items":[{"version":"6000.7.0f1","status":"accepted"}]}}'""",
        }
        for name in ("curl", "dotnet", "git", "tar", "timeout", "xvfb-run", "xauth"):
            doubles[name] = "exit 99"
        for name, command in doubles.items():
            path = tools / name
            path.write_text("#!/bin/sh\n" + command + "\n")
            path.chmod(0o755)
        self.env = dict(HOME=str(self.folder), PATH=str(tools), UNITY_CLI_HOME=str(self.folder))

    def write(self, relative, content="fixture"):
        path = self.project / relative
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(content)

    def setup(self, *args, archive=""):
        return subprocess.run(
            ["bash", SCRIPT, *args, self.project, archive], cwd=self.folder, env=self.env,
            capture_output=True, text=True, timeout=15,
        )

    def assert_blocked(self, result, *paths):
        self.assertNotEqual(result.returncode, 0, result.stdout)
        self.assertNotIn("Ready:", result.stdout)
        self.assertIn("README.md", result.stderr)
        self.assertIn("退避", result.stderr)
        for path in paths:
            self.assertIn(path, result.stderr)

    def test_check_reports_every_retired_path_and_accepts_relocated_copy(self):
        for path in (*REQUIRED, DEMO + "Notes/Keep.cs", PREFAB + ".backup"):
            self.write(path)
        retired = (DEMO, DEMO + ".meta", PREFAB, PREFAB + ".meta", "Assets/Destructible 2D.meta")
        self.write(DEMO + "/Legacy.cs")
        for path in retired[1:]:
            self.write(path)
        self.assert_blocked(self.setup("--check"), *retired)
        for path in retired:
            target = self.folder / "private backup" / path
            target.parent.mkdir(parents=True, exist_ok=True)
            (self.project / path).rename(target)
        result = self.setup("--check", archive="unused.tar")
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn("Ready:", result.stdout)

    def test_orphan_metadata_blocks_check_even_with_missing_dependencies(self):
        self.write("Assets/AnyPortrait.meta")
        self.assert_blocked(self.setup("--check"), "Assets/AnyPortrait.meta")

    def asset_archive(self, *files, folders=()):
        archive = self.folder / "dummy.tar"
        with tarfile.open(archive, "w") as output:
            for path in folders:
                member = tarfile.TarInfo(path)
                member.type = tarfile.DIRTYPE
                output.addfile(member)
            for path in (*REQUIRED, *files):
                member = tarfile.TarInfo(path)
                member.size = 1
                output.addfile(member, io.BytesIO(b"x"))
        return archive

    def test_setup_filters_old_archive_but_never_removes_existing_user_files(self):
        excluded = (DEMO + "/Legacy.cs", DEMO + ".meta", PREFAB, PREFAB + ".meta")
        logo = QUEST + "/questMachineLogo.png"
        archive = self.asset_archive(*excluded, logo, logo + ".meta")
        result = self.setup(archive=archive)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual((self.project / logo).read_bytes(), b"x")
        self.assertEqual((self.project / (logo + ".meta")).read_bytes(), b"x")
        self.assertFalse((self.project / DEMO).exists())
        for path in excluded:
            self.assertFalse((self.project / path).exists(), path)
            self.write(path, "local changes")
        self.assert_blocked(self.setup(archive=archive), DEMO, DEMO + ".meta", PREFAB, PREFAB + ".meta")
        for path in excluded:
            self.assertEqual((self.project / path).read_text(), "local changes")

    def test_cloud_restore_delegates_pixel_assets_even_with_an_old_archive(self):
        self.env["CAVE_PRIVATE_ASSETS_DIR"] = str(self.folder)
        self.write("tools/ensure_pixel_crushers.py", """import sys
from pathlib import Path
root = Path(sys.argv[sys.argv.index('--project')+1])
assert '--download' in sys.argv or '--check' in sys.argv
assert not (root / 'Assets/Editor Default Resources/Quest Machine/legacy.png').exists()
for name in %r:
    target = root / name
    if target.exists():
        assert target.read_text() == 'pinned'
    else:
        assert '--download' in sys.argv
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_text('pinned')
""" % (REQUIRED[4:],))
        archive = self.asset_archive(QUEST + "/legacy.png", EDITOR + ".meta",
                                     "Assets/Plugins/Pixel Crushers.meta")
        self.write("Assets/Plugins/Pixel Crushers.meta", "tracked")
        for args in ((), (), ("--check",)):
            result = self.setup(*args, archive=archive)
            self.assertEqual(result.returncode, 0, result.stderr)
            self.assertEqual((self.project / REQUIRED[4]).read_text(), "pinned")
            self.assertEqual((self.project / REQUIRED[0]).read_text(), "x")
            self.assertEqual((self.project / "Assets/Plugins/Pixel Crushers.meta").read_text(), "tracked")
            self.assertFalse((self.project / (EDITOR + ".meta")).exists())
        self.assertFalse((self.folder / "editor-runs").exists())

    def test_setup_restores_editor_resources_and_their_metadata(self):
        folders = (EDITOR, DIALOGUE, QUEST)
        resources = (DIALOGUE + "/theme.uss", DIALOGUE + "/button.png", QUEST + "/icon.png")
        files = (*resources, *(path + ".meta" for path in (*folders, *resources)))
        result = self.setup(archive=self.asset_archive(*files, folders=folders))
        self.assertEqual(result.returncode, 0, result.stderr)
        for path in files:
            self.assertEqual((self.project / path).read_bytes(), b"x", path)

    def test_setup_rejects_unrelated_editor_files_before_extraction(self):
        for path in (EDITOR + "/other.png", EDITOR + "/Other.meta", DIALOGUE + "/plugin.cs",
                     DIALOGUE + "/plugin.cs.meta", DIALOGUE + "/nested/icon.png",
                     QUEST + "/theme.uss", QUEST + "/theme.uss.meta", QUEST + "/icon.png.meta.meta",
                     QUEST + "/questMachineLogo.png/other.cs"):
            with self.subTest(path=path):
                result = self.setup(archive=self.asset_archive(path))
                self.assertNotEqual(result.returncode, 0, result.stdout)
                self.assertIn("outside the permitted asset folders", result.stderr)
                self.assertFalse((self.project / "Assets").exists())

    def test_2d_plugin_defines_require_physics2d(self):
        for path in REQUIRED:
            self.write(path)
        self.write("Packages/packages-lock.json", '{"dependencies": {}}')
        self.write("ProjectSettings/ProjectSettings.asset",
                   "  scriptingDefineSymbols:\n    Standalone: TMP_PRESENT;USE_PHYSICS2D\n"
                   "    Android: PHY2D_ENABLED;TMP_PRESENT\n")
        result = self.setup("--check")
        self.assertNotEqual(result.returncode, 0)
        for name in ("USE_PHYSICS2D", "PHY2D_ENABLED"):
            self.assertIn(name, result.stderr)
        self.write("Packages/packages-lock.json", '{"dependencies": {"com.unity.modules.physics2d": {}}}')
        result = self.setup("--check")
        self.assertEqual(result.returncode, 0, result.stderr)

    def test_dialogue_clip_check_reports_only_legacy_assets_and_never_rewrites_them(self):
        for path in REQUIRED:
            self.write(path)
        legacy = "AnimationClip:\n  serializedVersion: 4\n"
        current = "AnimationClip:\n  serializedVersion: 7\n  m_Settings:\n    serializedVersion: 2\n"
        for name in ("Hide", "Hidden"):
            self.write(f"{CANVAS}/{name}.anim", legacy)
        self.write(f"{CANVAS}/Show.anim", legacy)
        result = self.setup("--check")
        self.assertEqual(result.returncode, 0, result.stderr)
        for name in ("Hide", "Hidden"):
            path = f"{CANVAS}/{name}.anim"
            self.assertIn(path, result.stderr)
            self.assertEqual(legacy, (self.project / path).read_text())
            self.write(path, current)
        self.assertNotIn("Show.anim", result.stderr)
        result = self.setup("--check")
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertNotIn(".anim", result.stderr)

    def test_only_a_full_legacy_clip_restore_runs_the_editor_and_checks_its_result(self):
        archive = self.folder / "dialogue.tar"
        runs = self.folder / "editor-runs"
        legacy = b"AnimationClip:\n  serializedVersion: 4\n"
        current = b"AnimationClip:\n  serializedVersion: 8\n"

        def pack(clips):
            with tarfile.open(archive, "w") as output:
                for path, data in (dict.fromkeys(REQUIRED, b"x") | clips).items():
                    member = tarfile.TarInfo(path)
                    member.size = len(data)
                    output.addfile(member, io.BytesIO(data))

        for name in ("Hide", "Hidden"):
            self.write(f"{CANVAS}/{name}.anim", legacy.decode())
        pack({f"{CANVAS}/Hide.anim": legacy})
        result = self.setup(archive=archive)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertFalse(runs.exists())

        clips = {f"{CANVAS}/{name}.anim": legacy for name in ("Hide", "Hidden")}
        metadata = {path + ".meta": b"unchanged" for path in clips}
        pack({**clips, **metadata})
        # The CLI double exits successfully without upgrading the files.
        result = self.setup(archive=archive)
        self.assertIn("-executeMethod Game.Editor.GameEditorTools.UpgradeDialogueCanvasClips", runs.read_text())
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("会話アニメーションの更新に失敗", result.stderr)
        self.assertNotIn("Ready:", result.stdout)

        pack({**dict.fromkeys(clips, current), **metadata})
        result = self.setup(archive=archive)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(1, len(runs.read_text().splitlines()))
        for path, data in metadata.items():
            self.assertEqual(data, (self.project / path).read_bytes())
