import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest


REPO_ROOT = Path(__file__).resolve().parent.parent
LEGACY_RULE = "CS-INPUT-001"
CAST_RULE = "CS-PERF-NONALLOC-001"
OVERLAP_RULE = "CS-PERF-NONALLOC-002"
SCENE_SEARCH_RULE = "CS-PERF-SCENE-SEARCH-001"
CHARACTER_DATA_RULES = "CS-DATA-*"
EMOJI_RULE = "MD-EMOJI-001"


class LintPullRequestTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)
        for path in ("tools/lint_check.py", "tools/lint_character_reads.py", ".claude/rules/lint-patterns.json"):
            destination = self.root / path
            destination.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(REPO_ROOT / path, destination)
        self.git("init", "--quiet", "--template=")
        self.base = self.commit()

    def git(self, *arguments):
        return subprocess.check_output(
            ["git", *arguments], cwd=self.root, encoding="utf-8"
        ).strip()

    def write(self, path, code):
        destination = self.root / path
        destination.parent.mkdir(parents=True, exist_ok=True)
        destination.write_text(code, encoding="utf-8")

    def commit(self):
        self.git("add", ".")
        self.git(
            "-c", "user.name=Lint Test", "-c", "user.email=lint-test@example.invalid",
            "-c", "core.hooksPath=.git/hooks", "-c", "commit.gpgsign=false",
            "commit", "--quiet", "--allow-empty", "-m", "Lint test fixture",
        )
        return self.git("rev-parse", "HEAD")

    def lint(self, *options, phase="error"):
        return subprocess.run(
            [sys.executable, "-B", "tools/lint_check.py", "--phase", phase, *options],
            cwd=self.root, capture_output=True, encoding="utf-8",
        )

    def check_pr(self):
        return self.lint("--rule", LEGACY_RULE, "--diff", f"{self.base}...HEAD")

    def report_performance(self, base):
        path = "tools/report_unity_performance.py"
        shutil.copyfile(REPO_ROOT / path, self.root / path)
        return subprocess.run(
            [sys.executable, "-B", path, base, "HEAD"],
            cwd=self.root, capture_output=True, encoding="utf-8",
        )

    def assert_status(self, result, exit_code):
        self.assertEqual(exit_code, result.returncode, result.stderr or result.stdout)

    def test_existing_rule_dictionary_loads(self):
        result = self.lint("--diff", f"{self.base}...HEAD")
        self.assert_status(result, 0)
        self.assertEqual("ok", json.loads(result.stdout)["status"])

    def test_emoji_rule_matches_only_the_two_inclusive_ranges(self):
        path = "docs/example.md"
        expected = "\u2600\u2615\u26ff\U0001f300\U0001f600\U0001faff"
        self.write(path, "普通の日本語。\u25ff\u2700\U0001f2ff\U0001fb00\n" + expected)

        result = self.lint("--rule", EMOJI_RULE, "--file", path)

        self.assert_status(result, 0)
        findings = json.loads(result.stdout)["findings"]
        self.assertEqual([(2, char) for char in expected],
                         [(item["line"], item["matched"]) for item in findings])

    def test_emoji_rule_respects_document_exclusions(self):
        for path in ("docs/FUTURE_TASKS.md", "docs/ARCHIVED_TASKS.md", ".claude/plans/nested/plan.md"):
            with self.subTest(path=path):
                self.write(path, "\u2600\U0001f600")
                result = self.lint("--rule", EMOJI_RULE, "--file", path)
                self.assert_status(result, 0)
                self.assertEqual([], json.loads(result.stdout)["findings"])

    def test_normal_diff_reports_emoji_without_regex_warnings(self):
        path = "Assets/MyAsset/Runtime/Guide.cs"
        self.write(path, "// 道案内 \U0001f600\n")
        self.commit()

        result = self.lint("--diff", f"{self.base}...HEAD")

        self.assert_status(result, 0)
        self.assertEqual("", result.stderr)
        self.assertEqual([(EMOJI_RULE, "warning", path, "\U0001f600")], [
            (item["pattern_id"], item["severity"], item["file"], item["matched"])
            for item in json.loads(result.stdout)["findings"]
        ])

    def test_invalid_git_revision_fails(self):
        result = self.lint("--diff", "missing-test-ref...HEAD")
        self.assert_status(result, 2)
        self.assertIn("git diff", result.stderr)

    def test_new_legacy_calls_fail_the_pr_check(self):
        sources = {
            "Assets/MyAsset/Runtime/LegacyKey.cs": (
                "using UnityEngine;\n"
                "class LegacyKey { bool Read() => Input.GetKey(KeyCode.Space); }\n"
            ),
            "Assets/MyAsset/Runtime/Input/Actions/LegacyAxis.cs": (
                "class LegacyAxis { float Read() => UnityEngine.Input\n"
                '    .GetAxis("Horizontal"); }\n'
            ),
            "Assets/Integration/LegacyButton.cs": (
                'class LegacyButton { bool Read() => UnityEngine.Input.GetButtonDown("Use"); }\n'
            ),
            "Assets/MyAsset/Runtime/Input/LegacyBinding.cs": (
                "using LegacyInput = global::UnityEngine.Input;\n"
                "class LegacyBinding { bool Read() => LegacyInput.anyKey; }\n"
            ),
            "Assets/MyAsset/Runtime/Input/LegacyPointer.cs": (
                "using UnityEngine;\n"
                "class LegacyPointer { Vector3 Read() => Input.mousePosition; }\n"
            ),
        }
        for path, code in sources.items():
            self.write(path, code)
        self.commit()

        result = self.check_pr()

        self.assert_status(result, 1)
        findings = json.loads(result.stdout)["findings"]
        self.assertCountEqual(
            [(LEGACY_RULE, path) for path in sources],
            [(finding["pattern_id"], finding["file"]) for finding in findings],
        )

    def test_new_input_comments_strings_and_excluded_files_pass(self):
        self.write(
            "Assets/MyAsset/Runtime/Input/CurrentInput.cs",
            "using UnityEngine.InputSystem;\n"
            "class CurrentInput {\n"
            "    bool Read(InputAction action) => action.IsPressed();\n"
            "    // Input.GetKey(KeyCode.Space);\n"
            '    /* UnityEngine.Input.GetAxis("Horizontal"); */\n'
            '    const string Example = "Input.GetKey(KeyCode.Space)";\n'
            "}\n",
        )
        for path in (
            "Assets/MyAsset/Editor/LegacyEditor.cs",
            "Assets/MyAsset/Runtime/Debug/Editor/LegacyInspector.cs",
            "Assets/ThirdParty/LegacyPlugin.cs",
            "Assets/Tests/EditMode/LegacyTest.cs",
        ):
            self.write(path, 'class Legacy { float Read() => UnityEngine.Input.GetAxis("Horizontal"); }\n')
        self.commit()

        result = self.check_pr()

        self.assert_status(result, 0)
        self.assertEqual([], json.loads(result.stdout)["findings"])

    def test_changed_member_on_continuation_line_fails(self):
        path = "Assets/MyAsset/Runtime/入力 チェック.cs"
        old = "using UnityEngine;\nclass Reader { bool Read() => Input\n    .GetKey(KeyCode.Space); }\n"
        self.write(path, old)
        self.base = self.commit()
        self.write(path, old.replace(".GetKey(", ".GetKeyDown("))
        self.commit()

        result = self.check_pr()

        self.assert_status(result, 1)
        findings = json.loads(result.stdout)["findings"]
        self.assertEqual([path], [finding["file"] for finding in findings])

    def test_example_added_to_existing_block_comment_passes(self):
        path = "Assets/MyAsset/Runtime/CommentedInput.cs"
        old = "class Reader {\n    /* Old APIs:\n    */\n}\n"
        self.write(path, old)
        self.base = self.commit()
        self.write(path, old.replace("    */", "    Input.GetKey(KeyCode.Space);\n    */"))
        self.commit()

        self.assert_status(self.check_pr(), 0)

    def test_uncommenting_legacy_input_fails_even_without_added_lines(self):
        path = "Assets/MyAsset/Runtime/CommentedInput.cs"
        old = (
            "using UnityEngine;\n"
            "class Reader {\n"
            "    /*\n"
            "    bool Read() => Input.GetKey(KeyCode.Space);\n"
            "    */\n"
            "}\n"
        )
        self.write(path, old)
        self.base = self.commit()
        self.write(path, old.replace("    /*\n", "").replace("    */\n", ""))
        self.commit()

        self.assert_status(self.check_pr(), 1)

    def test_existing_legacy_calls_and_other_rules_do_not_fail_the_pr_check(self):
        path = "Assets/MyAsset/Runtime/ExistingInput.cs"
        existing = (
            "using UnityEngine;\n"
            "class ExistingInput {\n"
            "    bool Existing() => Input.GetKey(KeyCode.Space);\n"
            "}\n"
        )
        self.write(path, existing)
        self.base = self.commit()
        self.write(path, existing.removesuffix("}\n") + "    int Added() { var value = 1; return value; }\n}\n")
        self.commit()

        result = self.check_pr()

        self.assert_status(result, 0)
        self.assertEqual([], json.loads(result.stdout)["findings"])

    def test_new_performance_candidates_are_advisory(self):
        cases = {
            CAST_RULE: {
                "Assets/MyAsset/Core/Cast3D.cs": (
                    "class Cast3D { void Run() => UnityEngine.Physics\n"
                    "    .BoxCastAll(center, extents, direction); }\n"
                ),
                "Assets/MyAsset/Runtime/Cast2D.cs": (
                    "class Cast2D { void Run() => Physics2D.LinecastAll(start, end); }\n"
                ),
            },
            OVERLAP_RULE: {
                "Assets/MyAsset/Runtime/Overlap3D.cs": (
                    "class Overlap3D { void Run() => Physics.OverlapCapsule(start, end, radius); }\n"
                ),
                "Assets/Integration/Overlap2D.cs": (
                    "class Overlap2D { void Run() => Physics2D.OverlapCircleAll(center, radius); }\n"
                ),
            },
            SCENE_SEARCH_RULE: {
                "Assets/MyAsset/Runtime/FindNamed.cs": (
                    'class FindNamed { void Run() => GameObject.Find("Knight"); }\n'
                ),
                "Assets/Integration/FindAll.cs": (
                    "class FindAll {\n"
                    "    void Generic() => Object.FindObjectsByType<Actor>(mode);\n"
                    "    void TypeArgument() => UnityEngine.Object.FindObjectsByType(typeof(Actor), mode);\n"
                    "}\n"
                ),
            },
        }
        for sources in cases.values():
            for path, code in sources.items():
                self.write(path, code)
        self.commit()

        for rule, sources in cases.items():
            with self.subTest(rule=rule):
                result = self.lint("--rule", rule, "--diff", f"{self.base}...HEAD", phase="warn")

                self.assert_status(result, 0)
                findings = json.loads(result.stdout)["findings"]
                self.assertCountEqual(set(sources), {finding["file"] for finding in findings})
                self.assertEqual(len(sources) + (rule == SCENE_SEARCH_RULE), len(findings))
                self.assertTrue(all(finding["severity"] == "warning" for finding in findings))

    def test_performance_rules_accept_reused_buffers_and_ignore_examples(self):
        allocating_examples = (
            "    void Cast() => Physics2D.RaycastAll(origin, direction);\n"
            "    void Overlap() => Physics.OverlapSphere(origin, radius);\n"
            '    void Find() => GameObject.Find("Knight");\n'
        )
        self.write(
            "Assets/MyAsset/Runtime/Queries.cs",
            "class Queries {\n"
            "    void Cast() => Physics2D.CircleCast(origin, radius, direction, filter, results);\n"
            "    void Overlap() => Physics2D.OverlapCircle(origin, radius, filter, results);\n"
            "    void Cast3D() => Physics.RaycastNonAlloc(origin, direction, hits);\n"
            "    void Overlap3D() => Physics.OverlapSphereNonAlloc(origin, radius, colliders);\n"
            "    void FindOne() => Object.FindAnyObjectByType<Actor>();\n"
            '    const string Example = "Physics.RaycastAll(origin, direction)";\n'
            "    // Physics2D.OverlapCircleAll(origin, radius);\n"
            "    /*\n" + allocating_examples + "    */\n}\n",
        )
        for path in (
            "Assets/MyAsset/Editor/PerformanceExample.cs",
            "Assets/MyAsset/Runtime/Debug/PerformanceExample.cs",
            "Assets/Integration/Tools/Tests/PerformanceExample.cs",
            "Assets/ThirdParty/PerformanceExample.cs",
        ):
            self.write(path, "class PerformanceExample {\n" + allocating_examples + "}\n")
        self.commit()

        for rule in (CAST_RULE, OVERLAP_RULE, SCENE_SEARCH_RULE):
            with self.subTest(rule=rule):
                result = self.lint("--rule", rule, "--diff", f"{self.base}...HEAD", phase="warn")

                self.assert_status(result, 0)
                self.assertEqual([], json.loads(result.stdout)["findings"])

    def test_performance_diff_reports_reintroduced_calls(self):
        path = "Assets/MyAsset/Runtime/Cast3D.cs"
        call = "    void Run() => Physics.RaycastAll(origin, direction);\n"
        self.write(path, "class Cast3D {\n" + call + "}\n")
        old_version = self.commit()
        self.write(path, "class Cast3D {\n    int Count = 1;\n" + call + "}\n")
        shifted_version = self.commit()
        self.write(path, "class Cast3D {\n    int Count = 1;\n}\n")
        removed_version = self.commit()
        self.write(path, "class Cast3D {\n    int Count = 1;\n" + call + "}\n")
        reintroduced_version = self.commit()

        for base, head, expected_lines in (
            (old_version, shifted_version, []),
            (shifted_version, removed_version, []),
            (removed_version, reintroduced_version, [3]),
        ):
            with self.subTest(range=(base, head)):
                result = self.lint("--rule", CAST_RULE, "--diff", f"{base}...{head}", phase="warn")

                self.assert_status(result, 0)
                self.assertEqual(expected_lines, [item["line"] for item in json.loads(result.stdout)["findings"]])

    def test_character_rule_requires_loop_and_component_value_use(self):
        self.write(
            "Assets/MyAsset/Runtime/Targets.cs",
            """class Targets {
    void Run() {
        if (MultiLockTargeting3D.TryGetActor(first, out var single)) Use(single.transform.position);
        foreach (CharacterActor3D target in targets) {
            Use(target.transform.position);
            target.Body.enabled = true;
            Use(this.Body.bounds);
            Use(_owner.Motor.FeetPosition);
            var component = target.GetComponent<Animator>();
            var collider = target.GetComponent<Collider>();
            Use(collider.bounds);
            Use(target.GetComponent<Animator>().speed);
            bool found = MultiLockTargeting3D.TryGetActor(candidate, out var resolved);
            Use(resolved.Motor.FeetPosition);
            bool owns = MultiLockTargeting3D.TryGetActor(_ownerRef, out var own);
            Use(own.Body.bounds);
            MultiLockTargeting3D.TryGetActor(candidate, out var unused);
            target.TryGetComponent(out Collider hitbox);
            Use(hitbox.enabled);
            // Use(target.Body.bounds);
            Debug.Log("Use(target.Body.bounds);");
        }
        foreach (CharacterActor3D target in targets) Use(target.Body.bounds);
        Use(target.Body.bounds);
        for (int i = 0; i < hashes.Length; i++) {
            var managed = data.GetManaged(hash) as CharacterActor3D;
            Use(managed.Body.bounds);
            Use((data.GetManaged(hash) as CharacterActor3D).Motor.Velocity);
        }
    }
}
""",
        )
        self.commit()
        result = self.lint("--rule", CHARACTER_DATA_RULES, "--diff", f"{self.base}...HEAD", phase="warn")
        self.assert_status(result, 0)
        payload = json.loads(result.stdout)
        self.assertEqual("warning", payload["status"])
        self.assertEqual([5, 11, 12, 14, 19, 23, 27, 28], [item["line"] for item in payload["findings"]])

    def test_character_rule_ratchets_existing_reads_and_honors_exclusions(self):
        path = "Assets/MyAsset/Core/TargetLoop.cs"
        read = "    Use(target.transform.position);"
        opening = "void Run() {\n  foreach (CharacterActor3D target in targets) {\n"
        closing = "\n  }\n}\n"
        self.write(path, opening + read + closing)
        old_version = self.commit()
        self.write(path, opening + read + " // existing read" + closing)
        self.write("Assets/MyAsset/Runtime/Character/CharacterSpatialSampler3D.cs", opening + read + closing)
        self.write("Assets/Integration/TargetLoop.cs", opening + read + closing)
        self.commit()
        options = ("--rule", CHARACTER_DATA_RULES, "--diff", f"{old_version}...HEAD", "--fail-on-warning")
        result = self.lint(*options, phase="warn")
        self.assert_status(result, 0)
        self.assertEqual([], json.loads(result.stdout)["findings"])

        self.write(path, opening + read + "\n" + read + closing)
        self.commit()
        result = self.lint(*options, phase="warn")
        self.assert_status(result, 1)
        self.assertEqual([4], [item["line"] for item in json.loads(result.stdout)["findings"]])

    def test_pr_performance_report_escapes_github_annotations(self):
        colon = "" if sys.platform == "win32" else ":"
        escaped_colon = "" if sys.platform == "win32" else "%3A"
        self.write(
            f"Assets/MyAsset/Core/性能%{colon}, query.cs",
            "class Query {\n"
            "    void Cast() => Physics.RaycastAll(origin, direction);\n"
            "    void Overlap() => Physics2D.OverlapAreaAll(start, end);\n"
            '    void Search() => GameObject.Find("Knight");\n'
            "}\n",
        )
        catalog = self.root / ".claude/rules/lint-patterns.json"
        patterns = json.loads(catalog.read_text(encoding="utf-8"))
        cast = next(item for item in patterns["patterns"] if item["id"] == CAST_RULE)
        cast["message"] = "50%\r\n::error::second line"
        cast["hint"] = "Reuse buffers\nwithout a new array"
        catalog.write_text(json.dumps(patterns), encoding="utf-8")
        self.commit()

        result = self.report_performance(self.base)

        self.assert_status(result, 0)
        file = f"Assets/MyAsset/Core/性能%25{escaped_colon}%2C query.cs"
        warnings = result.stdout.splitlines()
        self.assertEqual(3, len(warnings))
        self.assertEqual(
            f"::warning file={file},line=2,title={CAST_RULE}::"
            "50%25%0D%0A::error::second line Reuse buffers%0Awithout a new array",
            warnings[0],
        )
        self.assertTrue(warnings[1].startswith(f"::warning file={file},line=3,title={OVERLAP_RULE}::"))
        self.assertTrue(warnings[2].startswith(f"::warning file={file},line=4,title={SCENE_SEARCH_RULE}::"))

    def test_pr_performance_report_fails_on_invalid_git_revision(self):
        result = self.report_performance("missing-test-ref")

        self.assert_status(result, 2)
        self.assertEqual("", result.stdout)
        self.assertIn("git diff", result.stderr)


sys.path.insert(0, str(REPO_ROOT / "tools"))
import lint_check  # noqa: E402


class PatternPrecisionTests(unittest.TestCase):
    """2026-12-08 の観察で誤検知が出たパターンの検出範囲（lint-observation-log.md）。"""

    RUNTIME = "Assets/MyAsset/Runtime/Sample.cs"

    @classmethod
    def setUpClass(cls):
        cls.patterns = {pattern["id"]: pattern for pattern in lint_check.load_patterns()}

    def lines(self, rule, code, path=RUNTIME):
        return [finding.line for finding in lint_check.scan_text(code, path, [self.patterns[rule]])]

    def test_generated_character_storage_is_only_used_by_its_owner(self):
        rule = "CS-DATA-002"
        direct = "class Reader { Game.Core.SoACharaDataStorage rows; }"
        self.assertEqual([1], self.lines(rule, direct))
        self.assertEqual([1], self.lines(rule, "using Raw = Game.Core.SoACharaDataStorage;",
                                         "Assets/MyAsset/Core/AI/Query.cs"))
        self.assertEqual([], self.lines(rule, direct, "Assets/MyAsset/Core/DataContainer/SoACharaDataDic.cs"))
        self.assertEqual([], self.lines(rule, "SoACharaDataDic rows; // SoACharaDataStorage"))

    def test_resource_rule_only_reads_the_onenable_and_ondisable_bodies(self):
        rule = "CS-RESOURCE-001"
        released = (
            "class A {\n"
            "    void OnEnable() => Scene.Unloaded += Handle;\n"
            "    void OnDisable()\n    {\n        Scene.Unloaded -= Handle;\n    }\n"
            "    void Bind() { other.Changed += Handle; }\n"
            "}\n"
        )
        self.assertEqual([], self.lines(rule, released))
        self.assertEqual([], self.lines(rule, "class A {\n    void OnEnable() => _next = 0;\n    void Bind() { a.E += H; }\n}\n"))
        leaked = "class A {\n    void OnEnable()\n    {\n        if (ready)\n        {\n            a.E += H;\n        }\n    }\n    void OnDisable() { }\n}\n"
        self.assertEqual([2], self.lines(rule, leaked))

    def test_update_allocation_rule_stays_inside_update(self):
        rule = "CS-PERF-001"
        outside = (
            "class A {\n    void Update()\n    {\n        Vector3 v = new Vector3(1f, 0f, 0f);\n    }\n"
            "    void Build() { items = new List<int>(); }\n}\n"
        )
        self.assertEqual([], self.lines(rule, outside))
        nested = "class A {\n    void Update()\n    {\n        if (a)\n        {\n            items = new List<int>();\n        }\n    }\n}\n"
        self.assertEqual([2], self.lines(rule, nested))
        self.assertEqual([2], self.lines(rule, "class A {\n    void Update() => items = new List<int>();\n}\n"))

    def test_brace_rule_accepts_nested_parentheses_and_preprocessor_lines(self):
        rule = "CS-BRACE-001"
        braced = (
            "#if (UNITY_EDITOR)\n#endif\n"
            "if (string.IsNullOrEmpty(path)) { return; }\n"
            'if (name == ")") { return; }\n'
            "if (ready) // 次の行に中括弧\n{\n}\n"
        )
        self.assertEqual([], self.lines(rule, braced))
        self.assertEqual([1, 2], self.lines(rule, "if (Has(Get(a))) return;\nif (a) b();\n"))

    def test_namespace_rule_checks_the_whole_file(self):
        rule = "CS-NAMESPACE-001"
        scoped = "using UnityEngine;\nnamespace Game\n{\n    class A : MonoBehaviour { }\n}\n"
        self.assertEqual([], self.lines(rule, scoped))
        self.assertEqual([1], self.lines(rule, "using UnityEngine;\nclass A : MonoBehaviour { }\n"))

    def test_interface_rule_ignores_comments(self):
        rule = "CS-NAME-004"
        self.assertEqual([], self.lines(rule, "/// interface 上は object を返す\npublic interface IThing { }\n"))
        self.assertEqual([1], self.lines(rule, "public interface Thing { }\n"))

    def test_editor_only_blocks_are_skipped_but_else_branches_are_checked(self):
        rule = "CS-ASSET-001"
        code = (
            "#if UNITY_EDITOR\n"
            "    string a = AssetDatabase.GetAssetPath(this);\n"
            "#if DEBUG\n"
            "    string b = AssetDatabase.GetAssetPath(this);\n"
            "#endif\n"
            "#else\n"
            "    string c = AssetDatabase.GetAssetPath(this);\n"
            "#endif\n"
            "#if !UNITY_EDITOR\n"
            "    string d = AssetDatabase.GetAssetPath(this);\n"
            "#endif\n"
        )
        self.assertEqual([7, 10], self.lines(rule, code, "Assets/MyAsset/Core/Sample.cs"))

    def test_destroy_immediate_rule_skips_editor_blocks(self):
        rule = "CS-LIFECYCLE-DESTROYIMMEDIATE-001"
        code = "#if UNITY_EDITOR\nDestroyImmediate(a);\n#endif\nDestroyImmediate(b);\n"
        self.assertEqual([4], self.lines(rule, code))


class LintHookPhaseTests(unittest.TestCase):
    """PostToolUse の lint フックが、既定（error）で error の検出を exit 2 で差し戻すこと（#344）。"""

    @staticmethod
    def run_hook(script, payload, phase=None):
        env = {key: value for key, value in os.environ.items() if key != "LINT_PHASE"}
        if phase is not None:
            env["LINT_PHASE"] = phase
        stdin = payload if isinstance(payload, str) else json.dumps(payload)
        return subprocess.run(
            ["bash", script], input=stdin, cwd=REPO_ROOT, env=env,
            capture_output=True, text=True, check=False,
        )

    @staticmethod
    def edit(new_string, file_path="Assets/MyAsset/Core/Sample.cs"):
        return {"tool_name": "Edit", "tool_input": {"file_path": file_path, "new_string": new_string}}

    def test_error_findings_are_returned_to_claude_by_default(self):
        for script in (".claude/hooks/lint-check.sh", ".claude/hooks/post-edit-dispatch.sh"):
            with self.subTest(script=script):
                result = self.run_hook(script, self.edit("var count = 1;\n"))
                self.assertEqual(2, result.returncode, result.stderr)
                self.assertIn("CS-STYLE-001", result.stderr)

    def test_warn_phase_never_blocks(self):
        for script in (".claude/hooks/lint-check.sh", ".claude/hooks/post-edit-dispatch.sh"):
            with self.subTest(script=script):
                result = self.run_hook(script, self.edit("var count = 1;\n"), phase="warn")
                self.assertEqual(0, result.returncode, result.stderr)
                self.assertIn("CS-STYLE-001", result.stderr)

    def test_clean_edits_and_other_files_pass(self):
        cases = (
            self.edit("int count = 1;\n"),
            self.edit("var count = 1;\n", file_path="docs/Sample.md"),
        )
        for payload in cases:
            with self.subTest(payload=payload):
                result = self.run_hook(".claude/hooks/post-edit-dispatch.sh", payload)
                self.assertEqual(0, result.returncode, result.stderr)

    def test_broken_hook_input_is_not_returned_to_claude(self):
        result = self.run_hook(".claude/hooks/lint-check.sh", "{not json")
        self.assertEqual(1, result.returncode, result.stderr)

    def test_dispatcher_shows_lint_failures_without_returning_them_to_claude(self):
        # lint 自体が失敗したときは差し戻さず（exit 2 ではなく）exit 1 で表示し、後続の案内も出す
        payload = {"tool_name": "MultiEdit", "tool_input": {"file_path": "Assets/MyAsset/Core/Sample.cs", "edits": 5}}
        result = self.run_hook(".claude/hooks/post-edit-dispatch.sh", payload)
        self.assertEqual(1, result.returncode, result.stderr)
        self.assertIn("consider running /run-tests", result.stdout)

    def test_unexpected_exceptions_are_not_returned_to_claude(self):
        # 想定外の形の入力で例外が出ても、error の検出（exit 2）として差し戻さない
        for payload in ('{"tool_input": []}', '{"tool_input": {"file_path": 5, "new_string": 3}}'):
            with self.subTest(payload=payload):
                result = self.run_hook(".claude/hooks/lint-check.sh", payload)
                self.assertEqual(1, result.returncode, result.stderr)
                self.assertIn("INTERNAL ERROR", result.stderr)

    def test_write_and_multi_edit_findings_are_returned_to_claude(self):
        path = "Assets/MyAsset/Core/Sample.cs"
        cases = (
            {"tool_name": "Write", "tool_input": {"file_path": path, "content": "var count = 1;\n"}},
            {"tool_name": "MultiEdit", "tool_input": {"file_path": path, "edits": [
                {"old_string": "a", "new_string": "int ok = 1;\n"},
                {"old_string": "b", "new_string": "var count = 1;\n"},
            ]}},
        )
        for payload in cases:
            with self.subTest(tool=payload["tool_name"]):
                result = self.run_hook(".claude/hooks/post-edit-dispatch.sh", payload)
                self.assertEqual(2, result.returncode, result.stderr)
                self.assertIn("CS-STYLE-001", result.stderr)
                self.assertIn("consider running /run-tests", result.stdout, "差し戻しても後続の案内は出す")
