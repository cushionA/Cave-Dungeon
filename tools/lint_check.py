#!/usr/bin/env python3
"""
SisterGame Unity C# 静的分析ツール。
source of truth: .claude/rules/lint-patterns.json

Usage:
    python tools/lint_check.py --hook-stdin --phase warn|error
    python tools/lint_check.py --file <path>
    python tools/lint_check.py --diff <base>..<head>
    python tools/lint_check.py --diff origin/main...HEAD --rule 'CS-DATA-*' --fail-on-warning

Exit codes:
    0 - ok / warning only / phase=warn は常に 0
    1 - error 検出（phase=error）または新規warning/error（--fail-on-warning）
    2 - 実行エラー（patterns 読み込み失敗等）
    3 - 対象外ファイル（.cs 以外）でスキップ
"""

from __future__ import annotations

import argparse
import fnmatch
import json
import re
import subprocess
import sys
import traceback
from collections import Counter
from dataclasses import dataclass
from pathlib import Path

from lint_character_reads import loop_ranges, other_actor_read

# Windows UTF-8 対策
if sys.platform == "win32" and hasattr(sys.stdout, "reconfigure"):
    try:
        sys.stdout.reconfigure(encoding="utf-8", errors="replace")
        sys.stderr.reconfigure(encoding="utf-8", errors="replace")
    except (AttributeError, OSError):
        pass

REPO_ROOT = Path(__file__).resolve().parent.parent
PATTERNS_FILE = REPO_ROOT / ".claude" / "rules" / "lint-patterns.json"
PATTERN_ID = re.compile(r"^[A-Z]+(?:-[A-Z]+)+-\d{3}$")
CSHARP_NON_CODE = re.compile(
    r'//[^\n]*|/\*[\s\S]*?(?:\*/|\Z)'
    r'|(?P<quotes>"{3,})[\s\S]*?(?P=quotes)(?!")'
    r'|@"(?:""|[^"])*"'
    r'|"(?:\\[^\n]|[^"\\\n])*"'
    r"|'(?:\\[^\n]|[^'\\\n])*'"
)

# 言語 → 拡張子マッピング
LANG_EXT_MAP: dict[str, list[str]] = {
    "cs": [".cs"],
    "md": [".md"],
    "json": [".json"],
    "commit-msg": [],  # 特殊: ファイル拡張子で判定しない
}


@dataclass
class Finding:
    pattern_id: str
    severity: str
    file: str
    line: int
    matched: str
    message: str
    hint: str = ""
    source: str = ""
    end_line: int = 0

    def to_dict(self) -> dict:
        d: dict = {
            "pattern_id": self.pattern_id,
            "severity": self.severity,
            "file": self.file,
            "line": self.line,
            "matched": self.matched,
            "message": self.message,
        }
        if self.hint:
            d["hint"] = self.hint
        if self.source:
            d["source"] = self.source
        return d


def load_patterns() -> list[dict]:
    """lint-patterns.json を読み込む。"""
    if not PATTERNS_FILE.exists():
        print(
            f"ERROR: patterns file not found: {PATTERNS_FILE}",
            file=sys.stderr,
        )
        sys.exit(2)
    try:
        data = json.loads(PATTERNS_FILE.read_text(encoding="utf-8"))
    except json.JSONDecodeError as e:
        print(f"ERROR: failed to parse patterns JSON: {e}", file=sys.stderr)
        sys.exit(2)
    return data.get("patterns", [])


def validate_patterns_schema(patterns: list[dict]) -> None:
    """
    jsonschema 非依存の最低限スキーマ検証。
    必須フィールド: id, severity, pattern, message
    id 形式: 大文字の区分を2つ以上と末尾の3桁の番号
    severity: error | warning | info
    """
    valid_severities = {"error", "warning", "info"}
    errors: list[str] = []
    for i, pat in enumerate(patterns):
        for req in ("id", "severity", "pattern", "message"):
            if req not in pat:
                errors.append(f"patterns[{i}]: missing required field '{req}'")
        pid = pat.get("id", "")
        if not isinstance(pid, str) or not PATTERN_ID.fullmatch(pid):
            errors.append(f"patterns[{i}] id={pid!r}: does not match {PATTERN_ID.pattern}")
        sev = pat.get("severity", "")
        if sev and sev not in valid_severities:
            errors.append(f"patterns[{i}] id={pid!r}: invalid severity {sev!r}")
        if pat.get("context") == "other_actor_loop":
            if not pat.get("code_only") or not pat.get("multiline"):
                errors.append(f"{pid}: loop context requires code_only and multiline")
            reasons = pat.get("exclude_reasons", {})
            if set(reasons) != set(pat.get("exclude", [])) or not all(reasons.values()):
                errors.append(f"{pid}: each excluded path requires a reason")
    if errors:
        for e in errors:
            print(f"SCHEMA ERROR: {e}", file=sys.stderr)
        sys.exit(2)


def normalize_repo_relative(file_path: str) -> str:
    """
    Windows / POSIX absolute path をリポジトリルート相対の posix 形式に正規化する。

    - `C:\\Users\\...\\SisterGame\\Assets\\MyAsset\\Foo.cs` → `Assets/MyAsset/Foo.cs`
    - `C:/Users/.../SisterGame/Assets/MyAsset/Foo.cs` → `Assets/MyAsset/Foo.cs`
    - `Assets/MyAsset/Foo.cs`（既に相対）→ そのまま
    - repo root 外の absolute path → backslash → slash 統一のみ

    PostToolUse hook 経由で Claude Code が渡す `tool_input.file_path` は
    通常 absolute path のため、scope/exclude glob (`Assets/MyAsset/**/*.cs`) と
    マッチさせる前にリポジトリルート相対へ落とす必要がある。
    """
    if not file_path:
        return file_path
    fp = file_path.replace("\\", "/")
    repo_str = str(REPO_ROOT).replace("\\", "/")
    fp_lower = fp.lower()
    repo_lower = repo_str.lower()
    if fp_lower.startswith(repo_lower + "/"):
        return fp[len(repo_str) + 1:]
    if fp_lower == repo_lower:
        return ""
    return fp


def path_matches_globs(file_path: str, globs: list[str]) -> bool:
    def matches(parts: list[str], pattern: list[str]) -> bool:
        if not pattern:
            return not parts
        first, *remaining = pattern
        if first == "**":
            return any(matches(parts[index:], remaining) for index in range(len(parts) + 1))
        return bool(parts) and fnmatch.fnmatchcase(parts[0], first) and matches(parts[1:], remaining)

    parts = file_path.replace("\\", "/").split("/")
    return not globs or any(matches(parts, glob.replace("\\", "/").split("/")) for glob in globs)


def get_lang_for_file(file_path: str) -> str:
    """ファイルパスから language 文字列を返す。"""
    ext = Path(file_path).suffix.lower()
    for lang, exts in LANG_EXT_MAP.items():
        if ext in exts:
            return lang
    return ""


PREPROCESSOR = re.compile(r"^\s*#\s*(if|elif|else|endif)\b(.*)$")


def blank_editor_only(text: str) -> str:
    """`#if UNITY_EDITOR` の分岐の中を空白にする（行数は保つ）。

    条件が `UNITY_EDITOR` だけの `#if` を対象にし、`#elif` / `#else` の側は残す。
    """
    stack: list[bool] = []
    result: list[str] = []
    for line in text.split("\n"):
        directive = PREPROCESSOR.match(line)
        if directive:
            keyword, condition = directive.groups()
            if keyword == "if":
                stack.append(condition.split("//")[0].strip() == "UNITY_EDITOR")
            elif keyword in ("elif", "else") and stack:
                stack[-1] = False
            elif keyword == "endif" and stack:
                stack.pop()
            result.append(line)
            continue
        result.append(" " * len(line) if any(stack) else line)
    return "\n".join(result)


def is_lint_ignore_line(line: str, pattern_id: str) -> bool:
    """
    行末コメントに // lint:ignore-line:<ID> または // lint:ignore:<ID> がある場合 skip。
    """
    return (
        f"// lint:ignore-line:{pattern_id}" in line
        or f"// lint:ignore:{pattern_id}" in line
    )


def scan_text(
    text: str,
    file_path: str,
    patterns: list[dict],
    start_line: int = 1,
) -> list[Finding]:
    """
    text 内で patterns を検索し Finding リストを返す。
    start_line: 行番号オフセット（差分検査用）
    """
    findings: list[Finding] = []
    file_lang = get_lang_for_file(file_path)
    lines = text.split("\n")
    code = None
    character_loops = None

    for pat in patterns:
        # language フィルタ
        pat_langs: list[str] = pat.get("language", [])
        if pat_langs and file_lang not in pat_langs:
            continue

        # scope フィルタ
        scope: list[str] = pat.get("scope", [])
        if scope and not path_matches_globs(file_path, scope):
            continue

        # exclude フィルタ
        exclude: list[str] = pat.get("exclude", [])
        if exclude and path_matches_globs(file_path, exclude):
            continue

        flags = re.MULTILINE
        if pat.get("multiline", False):
            flags |= re.DOTALL

        try:
            regex = re.compile(pat["pattern"], flags)
        except re.error as e:
            print(
                f"WARN: invalid regex in pattern {pat.get('id', '?')}: {e}",
                file=sys.stderr,
            )
            continue

        scan_source = text
        if pat.get("code_only", False):
            if code is None:
                code = CSHARP_NON_CODE.sub(lambda match: re.sub(r"[^\n]", " ", match[0]), text)
            scan_source = code
        if pat.get("skip_editor_only", False):
            scan_source = blank_editor_only(scan_source)

        contextual = pat.get("context") == "other_actor_loop"
        if contextual and character_loops is None:
            character_loops = loop_ranges(scan_source)

        if pat.get("multiline", False):
            # マルチライン: 全体テキストに対してマッチ、行番号は match.start() から計算
            for m in regex.finditer(scan_source):
                if contextual and not other_actor_read(scan_source, m, character_loops):
                    continue
                # マッチ開始位置の行番号を計算
                lineno = text[: m.start()].count("\n") + start_line
                matched_line = lines[lineno - start_line]
                pid = pat["id"]
                if is_lint_ignore_line(matched_line, pid):
                    continue
                findings.append(
                    Finding(
                        pattern_id=pid,
                        severity=pat["severity"],
                        file=file_path,
                        line=lineno,
                        matched=text[m.start():min(m.end(), m.start() + 120)],
                        message=pat["message"],
                        hint=pat.get("hint", ""),
                        source=pat.get("source", ""),
                        end_line=lineno + m[0].count("\n"),
                    )
                )
        else:
            # 行単位マッチ
            for lineno, line in enumerate(scan_source.split("\n"), start=start_line):
                original_line = lines[lineno - start_line]
                pid = pat["id"]
                if is_lint_ignore_line(original_line, pid):
                    continue
                for m in regex.finditer(line):
                    findings.append(
                        Finding(
                            pattern_id=pid,
                            severity=pat["severity"],
                            file=file_path,
                            line=lineno,
                            matched=original_line[m.start():min(m.end(), m.start() + 120)],
                            message=pat["message"],
                            hint=pat.get("hint", ""),
                            source=pat.get("source", ""),
                            end_line=lineno,
                        )
                    )

    return findings


def build_result(findings: list[Finding], phase: str) -> dict:
    """Finding リストから出力 dict を構築。"""
    summary = {"error": 0, "warning": 0, "info": 0}
    for f in findings:
        if f.severity in summary:
            summary[f.severity] += 1

    if summary["error"] > 0:
        status = "error"
    elif summary["warning"] > 0:
        status = "warning"
    else:
        status = "ok"

    return {
        "status": status,
        "findings": [f.to_dict() for f in findings],
        "summary": summary,
    }


def handle_hook_stdin(phase: str, patterns: list[dict]) -> int:
    """
    PostToolUse hook モード。
    stdin から Claude Code hook JSON を受け取り検査する。
    """
    try:
        raw = sys.stdin.read()
        if not raw.strip():
            return 0
        data = json.loads(raw)
    except json.JSONDecodeError as e:
        print(f"ERROR: failed to parse hook stdin JSON: {e}", file=sys.stderr)
        return 2

    tool_name: str = data.get("tool_name", "")
    tool_input: dict = data.get("tool_input", {})
    raw_file_path: str = tool_input.get("file_path", "")
    # Windows absolute path / POSIX absolute path → repo root 相対へ
    file_path: str = normalize_repo_relative(raw_file_path)

    # .cs ファイル以外はスキップ
    if not file_path.endswith(".cs"):
        return 3

    # ツール種別ごとに検査対象テキストを決定
    texts_to_scan: list[tuple[str, int]] = []  # (text, start_line)

    if tool_name == "Write":
        content: str = tool_input.get("content", "")
        texts_to_scan.append((content, 1))

    elif tool_name == "Edit":
        new_string: str = tool_input.get("new_string", "")
        texts_to_scan.append((new_string, 1))

    elif tool_name == "MultiEdit":
        edits = tool_input.get("edits", [])
        for edit in edits:
            ns: str = edit.get("new_string", "")
            if ns:
                texts_to_scan.append((ns, 1))

    all_findings: list[Finding] = []
    for text, start_line in texts_to_scan:
        all_findings.extend(scan_text(text, file_path, patterns, start_line=start_line))

    result = build_result(all_findings, phase)
    print(json.dumps(result, ensure_ascii=False, indent=2))

    if all_findings:
        print(
            f"\n[LINT] {file_path}: {result['summary']['error']} errors, "
            f"{result['summary']['warning']} warnings, "
            f"{result['summary']['info']} infos",
            file=sys.stderr,
        )
        for f in all_findings:
            sev_label = f.severity.upper()
            hint_str = f"  hint: {f.hint}" if f.hint else ""
            print(
                f"  [{sev_label}] {f.pattern_id} line {f.line}: {f.message}\n"
                f"    matched: {f.matched!r}{hint_str}",
                file=sys.stderr,
            )

    if phase == "error" and result["status"] == "error":
        return 1
    return 0


def handle_file(file_path_str: str, phase: str, patterns: list[dict]) -> int:
    """単一ファイル検査モード。"""
    file_path = Path(file_path_str)
    if not file_path.exists():
        print(f"ERROR: file not found: {file_path}", file=sys.stderr)
        return 2

    ext = file_path.suffix.lower()
    if ext not in (".cs", ".md", ".json"):
        return 3  # 対象外

    text = file_path.read_text(encoding="utf-8", errors="replace")
    # scope/exclude 判定用に absolute path を repo root 相対へ正規化
    scan_path = normalize_repo_relative(str(file_path.resolve()))
    findings = scan_text(text, scan_path, patterns)
    result = build_result(findings, phase)
    print(json.dumps(result, ensure_ascii=False, indent=2))

    if phase == "error" and result["status"] == "error":
        return 1
    return 0


def git_output(*args: str) -> str:
    return subprocess.run(
        ["git", *args],
        check=True,
        capture_output=True,
        encoding="utf-8",
        errors="replace",
        cwd=REPO_ROOT,
    ).stdout


def scan_code_diff(
    text: str, file_path: str, patterns: list[dict], base: str, hunks: list[tuple[range, range]],
) -> list[Finding]:
    findings = scan_text(text, file_path, patterns)
    changed_lines = {line for _, after in hunks for line in after}
    reported = []
    baseline = None
    for finding in findings:
        if not changed_lines.isdisjoint(range(finding.line, finding.end_line + 1)):
            reported.append(finding)
            continue
        if baseline is None:
            old_text = git_output("show", "--end-of-options", f"{base}:{file_path}")
            baseline = {(item.pattern_id, item.line, item.matched)
                        for item in scan_text(old_text, file_path, patterns)}
        offset = 0
        for before, after in hunks:
            if after.stop > finding.line:
                break
            offset = before.stop - after.stop
        if (finding.pattern_id, finding.line + offset, finding.matched) not in baseline:
            reported.append(finding)
    return reported


def scan_contextual_diff(
    text: str, old_text: str, file_path: str, patterns: list[dict], hunks: list[tuple[range, range]],
) -> list[Finding]:
    def key(finding: Finding) -> tuple[str, str]:
        return finding.pattern_id, re.sub(r"\s+", "", finding.matched)

    baseline = Counter(key(finding) for finding in scan_text(old_text, file_path, patterns))
    changed = {line for _, after in hunks for line in after}
    findings = scan_text(text, file_path, patterns)
    # 同じ読み取りが残っている場合は、変更行より先に変更のない箇所を照合する。
    findings.sort(key=lambda finding: not changed.isdisjoint(range(finding.line, finding.end_line + 1)))
    added = []
    for finding in findings:
        existing = key(finding)
        if baseline[existing] > 0:
            baseline[existing] -= 1
        else:
            added.append(finding)
    return sorted(added, key=lambda finding: finding.line)


def handle_diff(diff_spec: str, phase: str, patterns: list[dict], fail_on_warning: bool = False) -> int:
    all_findings: list[Finding] = []
    contextual_patterns = [pattern for pattern in patterns if pattern.get("context")]
    code_patterns = [pattern for pattern in patterns if pattern.get("code_only") and not pattern.get("context")]
    fragment_patterns = [pattern for pattern in patterns if not pattern.get("code_only")]
    try:
        patch = git_output(
            "-c", "core.quotePath=false", "diff", "--unified=0", "--no-color",
            "--inter-hunk-context=0", "--no-ext-diff", "--no-textconv", "--no-renames",
            "--src-prefix=a/", "--dst-prefix=b/",
            "--end-of-options", diff_spec, "--", "*.cs",
        )
        changed: dict[str, list[tuple[range, range]]] = {}
        new_files: set[str] = set()
        file_path = None
        is_new_file = False
        for line in patch.split("\n"):
            if line.startswith("diff --git "):
                file_path = None
                is_new_file = False
            elif line == "--- /dev/null" and file_path is None:
                is_new_file = True
            elif line.startswith("+++ b/") and file_path is None:
                file_path = line[6:].removesuffix("\t")
                if is_new_file:
                    new_files.add(file_path)
            elif file_path and (hunk := re.match(r"^@@ -(\d+)(?:,(\d+))? \+(\d+)(?:,(\d+))? @@", line)):
                old_count = int(hunk[2] or 1)
                new_count = int(hunk[4] or 1)
                # 0 行の hunk は、範囲の直前の行を指す。
                old_start = int(hunk[1]) + (old_count == 0)
                new_start = int(hunk[3]) + (new_count == 0)
                before = range(old_start, old_start + old_count)
                after = range(new_start, new_start + new_count)
                changed.setdefault(file_path, []).append((before, after))

        base, separator, head = diff_spec.partition("...")
        if not separator:
            base, separator, head = diff_spec.partition("..")
        if separator == "..." and (code_patterns or contextual_patterns) and changed:
            base = git_output("merge-base", base or "HEAD", head or "HEAD").strip()
        for file_path, hunks in changed.items():
            text = (
                git_output("show", "--end-of-options", f"{head or 'HEAD'}:{file_path}")
                if separator
                else (REPO_ROOT / file_path).read_text(encoding="utf-8", errors="replace")
            )
            if code_patterns:
                all_findings.extend(scan_code_diff(text, file_path, code_patterns, base or "HEAD", hunks))
            if contextual_patterns:
                old_text = "" if file_path in new_files else git_output(
                    "show", "--end-of-options", f"{base or 'HEAD'}:{file_path}",
                )
                all_findings.extend(scan_contextual_diff(text, old_text, file_path, contextual_patterns, hunks))
            if fragment_patterns:
                lines = text.split("\n")
                for _, after in hunks:
                    if after:
                        fragment = "\n".join(lines[after.start - 1:after.stop - 1])
                        all_findings.extend(scan_text(fragment, file_path, fragment_patterns, start_line=after.start))
    except subprocess.CalledProcessError as e:
        print(f"ERROR: git diff failed: {e.stderr.strip()}", file=sys.stderr)
        return 2
    except OSError as e:
        print(f"ERROR: cannot read diff: {e}", file=sys.stderr)
        return 2

    res = build_result(all_findings, phase)
    print(json.dumps(res, ensure_ascii=False, indent=2))

    if phase == "error" and res["status"] == "error":
        return 1
    if fail_on_warning and res["status"] in ("warning", "error"):
        return 1
    return 0


def main() -> int:
    parser = argparse.ArgumentParser(description="SisterGame Unity C# 静的分析ツール")
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument(
        "--hook-stdin",
        action="store_true",
        help="PostToolUse hook モード（stdin から Claude Code hook JSON を受信）",
    )
    mode.add_argument("--file", type=str, help="単一ファイル検査")
    mode.add_argument("--diff", type=str, help="git diff 検査（例: main..HEAD）")
    parser.add_argument("--rule", help="指定したIDまたはglobに一致するルールだけを検査")
    parser.add_argument("--fail-on-warning", action="store_true", help="差分のwarningまたはerrorでexit 1")
    parser.add_argument(
        "--phase",
        choices=["warn", "error"],
        default="warn",
        help="warn=常に exit 0 / error=error 検出で exit 1",
    )
    args = parser.parse_args()
    if args.fail_on_warning and not args.diff:
        parser.error("--fail-on-warning requires --diff")

    patterns = load_patterns()
    validate_patterns_schema(patterns)
    if args.rule:
        patterns = [pattern for pattern in patterns if fnmatch.fnmatchcase(pattern["id"], args.rule)]
        if not patterns:
            parser.error(f"rule did not match a pattern: {args.rule}")
        for pattern in patterns:
            try:
                re.compile(pattern["pattern"])
            except re.error as e:
                parser.error(f"invalid regex for {pattern['id']}: {e}")

    if args.hook_stdin:
        return handle_hook_stdin(args.phase, patterns)
    elif args.file:
        return handle_file(args.file, args.phase, patterns)
    else:
        return handle_diff(args.diff, args.phase, patterns, args.fail_on_warning)


def run() -> int:
    """想定外の例外は終了コード 2（設定や入力の誤り）にする。

    Python の既定の異常終了（1）は error の検出と同じ値なので、フックが差し戻してしまう。
    """
    try:
        return main()
    except SystemExit:
        raise
    except Exception:
        traceback.print_exc()
        print("INTERNAL ERROR: lint_check.py が想定外の例外で終了した", file=sys.stderr)
        return 2


if __name__ == "__main__":
    sys.exit(run())
