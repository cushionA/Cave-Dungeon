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
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.folder = Path(temp.name)
        self.project = self.folder / "dummy project"
        self.write("ProjectSettings/ProjectVersion.txt", "m_EditorVersion: 6000.7.0f1\n")

        # Only these commands are visible. No real installer, CLI, or user credentials are used.
        tools = self.folder / "bin"
        tools.mkdir()
        for name in ("bash", "dirname", "mktemp", "rm"):
            (tools / name).symlink_to(shutil.which(name))
        (tools / "python3").symlink_to(sys.executable)
        doubles = {
            "uname": 'if [ "$1" = "-m" ]; then echo x86_64; else echo Linux; fi',
            "id": "echo 0",
            "apt-get": "exit 0",
            "apt-cache": "exit 0",
            "unity": """echo '{"success":true,"data":{"active":true,"items":[{"version":"6000.7.0f1","status":"accepted"}]}}'""",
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

    def test_setup_filters_old_archive_but_never_removes_existing_user_files(self):
        archive = self.folder / "dummy.tar"
        excluded = (DEMO + "/Legacy.cs", DEMO + ".meta", PREFAB, PREFAB + ".meta")
        with tarfile.open(archive, "w") as output:
            for path in (*REQUIRED, *excluded):
                member = tarfile.TarInfo(path)
                member.size = 1
                output.addfile(member, io.BytesIO(b"x"))
        result = self.setup(archive=archive)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertFalse((self.project / DEMO).exists())
        for path in excluded:
            self.assertFalse((self.project / path).exists(), path)
            self.write(path, "local changes")
        self.assert_blocked(self.setup(archive=archive), DEMO, DEMO + ".meta", PREFAB, PREFAB + ".meta")
        for path in excluded:
            self.assertEqual((self.project / path).read_text(), "local changes")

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
