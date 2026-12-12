import shutil
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

from check_reference_links import check_links


class ReferenceLinkTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)
        self.write("AGENTS.md", "# 参照先\n")
        self.write("CLAUDE.md", "[参照先](AGENTS.md#参照先)\n")
        self.write("CLAUDE-WORKFLOWS.md", "[画面](.claude/rules/game-ui.md)\n")
        self.write(".claude/rules/game-ui.md", "[手順](../../CLAUDE.md)\n")

    def write(self, name, content):
        path = self.root / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(content, encoding="utf-8")
        return path

    def test_relative_links_accept_directories_and_japanese_headings(self):
        self.write(
            "AGENTS.md",
            "# 参照先\n[設計](docs/) [資料](<docs/山田 太郎.md#aiの受入条件>)\n"
            "[同名見出し](docs/山田%20太郎.md#aiの受入条件-1)\n",
        )
        self.write("docs/山田 太郎.md", "# AIの受入条件\n## AIの受入条件\n")

        self.assertEqual([], check_links(self.root))

    def test_code_examples_and_external_links_are_ignored(self):
        self.write(
            "CLAUDE.md",
            "`[例](missing-inline.md)`\n"
            "````md\n```\n[例](missing-fenced.md)\n````\n"
            "~~~\n[例](missing-tilde.md)\n~~~\n"
            "    [例](missing-indented.md)\n"
            "[外部](https://example.org/missing.md#example)\n"
            "`[例](missing-inline.md)` [参照先](AGENTS.md#参照先)\n",
        )

        self.assertEqual([], check_links(self.root))

    def test_cli_fails_on_missing_file_and_anchor(self):
        self.write(
            "AGENTS.md",
            "# 参照先\n[ファイル](missing.md)\n[見出し](docs/design.md#存在しない見出し)\n",
        )
        self.write("docs/design.md", "# 実際の見出し\n```md\n# 存在しない見出し\n```\n")
        script = self.root / "tools/check_reference_links.py"
        script.parent.mkdir()
        shutil.copyfile(Path(__file__).with_name(script.name), script)

        result = subprocess.run(
            [sys.executable, "-X", "utf8", "-B", str(script)],
            check=False, capture_output=True, encoding="utf-8",
        )

        self.assertEqual(1, result.returncode)
        self.assertIn("AGENTS.md:2:", result.stderr)
        self.assertIn("missing.md", result.stderr)
        self.assertIn("AGENTS.md:3:", result.stderr)
        self.assertIn("docs/design.md#存在しない見出し", result.stderr)

    def test_required_guide_must_exist(self):
        (self.root / "AGENTS.md").unlink()

        self.assertIn("AGENTS.md", "\n".join(check_links(self.root)))

    def test_nested_list_links_are_checked(self):
        self.write("AGENTS.md", "# 参照先\n- Topic\n  - Detail\n    - [Missing](missing.md)\n")

        self.assertIn("AGENTS.md:4:", "\n".join(check_links(self.root)))
