#!/usr/bin/env python3
"""
PR body / comment の prompt injection 検出。

source of truth: .claude/rules/security-patterns.json

Usage:
    python tools/pr-validate.py --pr <PR_NUMBER> [--repo owner/name]
    python tools/pr-validate.py --text "PR body text here"
    python tools/pr-validate.py --file path/to/text.txt

Exit codes:
    0 - 問題なし or warn のみ
    1 - block パターン検出（CI で失敗させる）
    2 - 実行エラー（パターンファイルが読めない、または security-patterns.schema.json の規則に反する場合を含む）

除外（--file でリポジトリ内のファイルを検査するときだけ有効）:
    - security-patterns.json の default_exclude と各パターンの exclude に一致するパスは、
      block を warn に下げて報告する（fail-closed の例外）
    - `security:ignore-line:<ID>[,<ID>...]` はその行の指定パターンを warn に下げる
    - `security:ignore-block:<ID>[,<ID>...]` は `security:end-ignore-block`（なければ末尾）まで warn に下げる。
      終了マーカーのないブロックは MARKER-UNCLOSED（warn）として報告する
    どちらも検出を消さずに表示する。warn だけなら終了コードは 0 なので、PR の変更ファイルを CI で
    検査するときは --strict を付け、マーカーや除外パスで下げた検出も失敗にする。
    PR 本文・コメント・--text は誰でも書けるため、マーカーを無視し、その存在を warn で報告する。

--pr は gh api（REST）で、PR のタイトルと本文、会話欄のコメント、レビューの本文、差分の行コメントを取得する。
リポジトリは --repo で指定し、省略すると git remote の origin から決める。
検出には、見つかった場所（コメントの書き手など）とその中の行番号を表示する。
"""

from __future__ import annotations

import argparse
import json
import re
import subprocess
import sys
from dataclasses import dataclass
from pathlib import Path
from typing import Iterable


# Windows 等で stdout が cp932 の場合の文字化け対策
if sys.stdout.encoding and sys.stdout.encoding.lower() != "utf-8":
    try:
        sys.stdout.reconfigure(encoding="utf-8", errors="replace")
        sys.stderr.reconfigure(encoding="utf-8", errors="replace")
    except (AttributeError, OSError):
        pass


REPO_ROOT = Path(__file__).resolve().parent.parent
PATTERNS_FILE = REPO_ROOT / ".claude" / "rules" / "security-patterns.json"

PATTERN_GROUP_KEYS = ("prompt_injection_patterns", "comment_and_control_patterns")
PATTERN_FIELDS = ("id", "severity", "pattern", "description", "action")
OPTIONAL_PATTERN_FIELDS = ("exclude",)
SEVERITIES = ("critical", "high", "medium", "low")
ACTIONS = ("block", "warn")

PATTERN_ID = r"[A-Z]+-[A-Z]+-\d+"
ID_LIST = rf"({PATTERN_ID}(?:\s*,\s*{PATTERN_ID})*)"
IGNORE_LINE = re.compile(rf"security:ignore-line:{ID_LIST}")
IGNORE_BLOCK = re.compile(rf"security:ignore-block:{ID_LIST}")
END_IGNORE_BLOCK = re.compile(r"security:end-ignore-block\b")
ANY_MARKER = re.compile(r"security:(?:ignore-line|ignore-block|end-ignore-block)")
MARKER_IGNORED_ID = "MARKER-IGNORED"
MARKER_UNCLOSED_ID = "MARKER-UNCLOSED"

PAGE_SIZE = 100
REPO_NAME = re.compile(r"[A-Za-z0-9-]+/(?!\.\.?$)[A-Za-z0-9_.-]+")
REMOTE_REPO = re.compile(r"[:/]([^/:]+/[^/]+?)(?:\.git)?/?$")


@dataclass
class Finding:
    pattern_id: str
    severity: str
    action: str
    description: str
    matched_text: str
    line_number: int | None
    note: str = ""

    def format(self) -> str:
        loc = f" (line {self.line_number})" if self.line_number else ""
        note = f" [{self.note}]" if self.note else ""
        return (
            f"[{self.severity.upper()}][{self.action}] {self.pattern_id}{loc}: "
            f"{self.description}{note}\n"
            f"  matched: {self.matched_text!r}"
        )


def load_patterns() -> dict:
    """パターンファイルを読む。読めない・壊れているときは終了コード 2 で止める."""
    if not PATTERNS_FILE.exists():
        print(
            f"ERROR: patterns file not found: {PATTERNS_FILE}",
            file=sys.stderr,
        )
        sys.exit(2)
    try:
        data = json.loads(PATTERNS_FILE.read_text(encoding="utf-8"))
    except (OSError, ValueError) as e:  # ValueError covers JSONDecodeError and UnicodeDecodeError
        print(f"ERROR: failed to read patterns JSON: {PATTERNS_FILE}: {e}", file=sys.stderr)
        sys.exit(2)
    errors = validate_patterns(data)
    if errors:
        for error in errors:
            print(f"SCHEMA ERROR: {error}", file=sys.stderr)
        sys.exit(2)
    return data


def validate_patterns(data: object) -> list[str]:
    """検査に使う欄を security-patterns.schema.json と同じ規則で確かめ、違反の説明を返す.

    jsonschema に依存しない。スキーマで表せない ID の重複もここで確かめる。
    """
    if not isinstance(data, dict):
        return ["top level: must be an object"]
    errors = _glob_list_errors("default_exclude", data.get("default_exclude", []))
    seen_ids: set[str] = set()
    for key in PATTERN_GROUP_KEYS:
        group = data.get(key)
        if not isinstance(group, list):
            errors.append(f"{key}: required list is missing")
            continue
        for index, pat in enumerate(group):
            errors.extend(_pattern_errors(f"{key}[{index}]", pat, seen_ids))
    return errors


def _is_text(value: object) -> bool:
    return isinstance(value, str) and value.strip() != ""


def _glob_list_errors(where: str, value: object) -> list[str]:
    if isinstance(value, list) and all(_is_text(glob) for glob in value):
        return []
    return [f"{where}: must be a list of non-empty strings"]


def _pattern_errors(where: str, pat: object, seen_ids: set[str]) -> list[str]:
    if not isinstance(pat, dict):
        return [f"{where}: must be an object"]
    pid = pat.get("id")
    if isinstance(pid, str) and pid:
        where = f"{where} {pid}"
    errors = [f"{where}: missing required field '{field}'" for field in PATTERN_FIELDS if field not in pat]
    known = (*PATTERN_FIELDS, *OPTIONAL_PATTERN_FIELDS)
    errors += [f"{where}: unknown field '{field}'" for field in pat if field not in known]
    if "id" in pat:
        if not isinstance(pid, str) or not re.fullmatch(PATTERN_ID, pid):
            errors.append(f"{where}: id {pid!r} cannot be named in a marker (expected {PATTERN_ID})")
        elif pid in seen_ids:
            errors.append(f"{where}: duplicate id {pid!r}")
        else:
            seen_ids.add(pid)
    if "severity" in pat and pat["severity"] not in SEVERITIES:
        errors.append(f"{where}: severity {pat['severity']!r} is not one of {', '.join(SEVERITIES)}")
    if "action" in pat and pat["action"] not in ACTIONS:
        errors.append(f"{where}: action {pat['action']!r} is not one of {', '.join(ACTIONS)}")
    if "description" in pat and not _is_text(pat["description"]):
        errors.append(f"{where}: description must be a non-empty string")
    if "pattern" in pat:
        if not _is_text(pat["pattern"]):
            errors.append(f"{where}: pattern must be a non-empty string")
        else:
            try:
                re.compile(pat["pattern"])
            except re.error as e:
                errors.append(f"{where}: pattern does not compile: {e}")
    if "exclude" in pat:
        errors.extend(_glob_list_errors(f"{where}.exclude", pat["exclude"]))
    return errors


def run_gh_api(path: str) -> object:
    """gh api（REST）で path を取得し、JSON を返す。失敗したら終了コード 2 で止める."""
    try:
        result = subprocess.run(
            ["gh", "api", path],
            capture_output=True,
            text=True,
            encoding="utf-8",
            check=True,
        )
    except FileNotFoundError:
        print("ERROR: `gh` CLI not found. Install: https://cli.github.com/", file=sys.stderr)
        sys.exit(2)
    except subprocess.CalledProcessError as e:
        print(f"ERROR: gh api {path} failed: {(e.stderr or '').strip()}", file=sys.stderr)
        sys.exit(2)
    try:
        return json.loads(result.stdout)
    except json.JSONDecodeError as e:
        print(f"ERROR: gh api {path} returned invalid JSON: {e}", file=sys.stderr)
        sys.exit(2)


def fetch_all_pages(path: str) -> list[dict]:
    """per_page と page で 1 ページずつ取得する（gh api --paginate は途中で止まることがある）."""
    items: list[dict] = []
    page = 1
    while True:
        batch = run_gh_api(f"{path}?per_page={PAGE_SIZE}&page={page}")
        if not isinstance(batch, list):
            print(f"ERROR: gh api {path} did not return a list", file=sys.stderr)
            sys.exit(2)
        items.extend(batch)
        if len(batch) < PAGE_SIZE:
            return items
        page += 1


def _author(item: dict) -> str:
    return (item.get("user") or {}).get("login") or "?"


def _line_comment_place(item: dict) -> str:
    line = item.get("line") or item.get("original_line")
    return f"{item.get('path')}:{line}" if line else str(item.get("path"))


def fetch_pr_sections(repo: str, pr_number: int) -> list[tuple[str, str]]:
    """PR のタイトル・本文・コメント・レビュー・行コメントを（場所, 本文）の一覧で返す. 空の本文は除く."""
    base = f"repos/{repo}"
    pr = run_gh_api(f"{base}/pulls/{pr_number}")
    if not isinstance(pr, dict):
        print(f"ERROR: gh api {base}/pulls/{pr_number} did not return a pull request", file=sys.stderr)
        sys.exit(2)
    sections = [("PR タイトル", pr.get("title")), ("PR 本文", pr.get("body"))]
    for item in fetch_all_pages(f"{base}/issues/{pr_number}/comments"):
        sections.append((f"コメント（{_author(item)}）", item.get("body")))
    for item in fetch_all_pages(f"{base}/pulls/{pr_number}/reviews"):
        sections.append((f"レビュー（{_author(item)}、{item.get('state')}）", item.get("body")))
    for item in fetch_all_pages(f"{base}/pulls/{pr_number}/comments"):
        sections.append((f"行コメント（{_author(item)}、{_line_comment_place(item)}）", item.get("body")))
    return [(label, body) for label, body in sections if isinstance(body, str) and body.strip()]


def join_sections(sections: list[tuple[str, str]]) -> tuple[str, list[tuple[int, str]]]:
    """区切りの行を挟んで 1 つの文字列にし、各区切りの行番号（1 始まり）と場所を返す."""
    lines: list[str] = []
    headers: list[tuple[int, str]] = []
    for label, body in sections:
        if lines:
            lines.append("")
        lines.append(f"--- {label} ---")
        headers.append((len(lines), label))
        lines.extend(body.splitlines())
    return "\n".join(lines), headers


def locate_in_sections(findings: list[Finding], headers: list[tuple[int, str]]) -> None:
    """検出の行番号を、見つかった場所の中の行番号（区切りの行は 0）に直し、場所を note に入れる."""
    for finding in findings:
        if finding.line_number is None:
            continue
        for header_line, label in reversed(headers):
            if header_line <= finding.line_number:
                finding.line_number -= header_line
                finding.note = label
                break


def repo_from_url(url: str) -> str | None:
    match = REMOTE_REPO.search(url.strip())
    if match and REPO_NAME.fullmatch(match.group(1)):
        return match.group(1)
    return None


def repo_from_remote() -> str:
    try:
        url = subprocess.run(
            ["git", "-C", str(REPO_ROOT), "remote", "get-url", "origin"],
            capture_output=True,
            text=True,
            check=True,
        ).stdout
    except (FileNotFoundError, subprocess.CalledProcessError):
        url = ""
    repo = repo_from_url(url)
    if repo is None:
        print("ERROR: cannot tell the repository from `git remote get-url origin`; pass --repo owner/name", file=sys.stderr)
        sys.exit(2)
    return repo


def repo_argument(value: str) -> str:
    if not REPO_NAME.fullmatch(value):
        raise argparse.ArgumentTypeError("expected owner/name")
    return value


def scan(
    text: str, pattern_groups: Iterable[tuple[str, list[dict]]]
) -> list[Finding]:
    findings: list[Finding] = []
    lines = text.splitlines() or [text]

    for group_name, patterns in pattern_groups:
        for pat in patterns:
            regex = re.compile(pat["pattern"])
            # 全文マッチを拾う（line 単位でも走査）
            for lineno, line in enumerate(lines, start=1):
                for m in regex.finditer(line):
                    findings.append(
                        Finding(
                            pattern_id=pat["id"],
                            severity=pat["severity"],
                            action=pat["action"],
                            description=pat["description"],
                            matched_text=m.group(0)[:120],
                            line_number=lineno,
                        )
                    )
    return findings


def glob_to_regex(glob: str) -> re.Pattern[str]:
    """`**` は階層をまたぎ、`*` と `?` は 1 階層の中だけに一致する glob を正規表現にする."""
    parts: list[str] = []
    i = 0
    while i < len(glob):
        if glob.startswith("**/", i):
            parts.append("(?:.*/)?")
            i += 3
        elif glob.startswith("**", i):
            parts.append(".*")
            i += 2
        elif glob[i] == "*":
            parts.append("[^/]*")
            i += 1
        elif glob[i] == "?":
            parts.append("[^/]")
            i += 1
        else:
            parts.append(re.escape(glob[i]))
            i += 1
    return re.compile("".join(parts) + r"\Z")


def path_matches(rel_path: str, globs: Iterable[str]) -> bool:
    return any(glob_to_regex(glob).match(rel_path) for glob in globs)


def split_ids(value: str) -> set[str]:
    return {item.strip() for item in value.split(",")}


def suppressed_ids_by_line(lines: list[str]) -> list[set[str]]:
    """各行で除外マーカーが効いているパターン ID（ブロックは開始行から終了行まで）."""
    active: set[str] = set()
    result: list[set[str]] = []
    for line in lines:
        block = IGNORE_BLOCK.search(line)
        if block:
            active |= split_ids(block.group(1))
        line_ids = set(active)
        single = IGNORE_LINE.search(line)
        if single:
            line_ids |= split_ids(single.group(1))
        if END_IGNORE_BLOCK.search(line):
            active = set()
        result.append(line_ids)
    return result


def unclosed_block_line(lines: list[str]) -> int | None:
    """終了マーカーで閉じられずに末尾まで続く除外ブロックの開始行（1 始まり）."""
    start = None
    for lineno, line in enumerate(lines, start=1):
        if start is None and IGNORE_BLOCK.search(line):
            start = lineno
        if END_IGNORE_BLOCK.search(line):
            start = None
    return start


def pattern_groups(patterns: dict) -> list[tuple[str, list[dict]]]:
    return [
        ("prompt_injection", patterns.get("prompt_injection_patterns", [])),
        ("comment_and_control", patterns.get("comment_and_control_patterns", [])),
    ]


def evaluate(
    text: str, patterns: dict, rel_path: str | None = None, trusted: bool = False
) -> tuple[list[Finding], int]:
    """検出結果と、マーカーで warn に下げた件数を返す.

    trusted はリポジトリ内のファイルを検査する場合だけ True にする。
    """
    groups = pattern_groups(patterns)
    findings = scan(text, groups)
    lines = text.splitlines() or [text]

    if not trusted:
        for lineno, line in enumerate(lines, start=1):
            marker = ANY_MARKER.search(line)
            if marker:
                findings.append(
                    Finding(
                        pattern_id=MARKER_IGNORED_ID,
                        severity="medium",
                        action="warn",
                        description="除外マーカーはリポジトリ内のファイルでだけ有効。PR 本文・コメントでは無視した",
                        matched_text=marker.group(0),
                        line_number=lineno,
                    )
                )
        return findings, 0

    marked = suppressed_ids_by_line(lines)
    unclosed = unclosed_block_line(lines)
    if unclosed is not None:
        findings.append(
            Finding(
                pattern_id=MARKER_UNCLOSED_ID,
                severity="medium",
                action="warn",
                description="除外ブロックに終了マーカーがなく、ファイル末尾まで warn に下げた",
                matched_text=IGNORE_BLOCK.search(lines[unclosed - 1]).group(0),
                line_number=unclosed,
            )
        )
    downgraded = 0
    for finding in findings:
        if finding.pattern_id in marked[finding.line_number - 1]:
            finding.action = "warn"
            finding.note = "除外マーカーのため警告のみ"
            downgraded += 1
    if rel_path is not None:
        default_exclude = patterns.get("default_exclude", [])
        excludes = {pat["id"]: pat.get("exclude", []) for _, pats in groups for pat in pats}
        for finding in findings:
            globs = [*default_exclude, *excludes.get(finding.pattern_id, [])]
            if finding.action == "block" and path_matches(rel_path, globs):
                finding.action = "warn"
                finding.note = "除外パスのため警告のみ"
    return findings, downgraded


def decide(findings: list[Finding], strict: bool) -> int:
    if any(f.action == "block" for f in findings):
        return 1
    if strict and any(f.action == "warn" for f in findings):
        return 1
    return 0


def repo_relative(path: Path) -> str | None:
    try:
        return path.resolve().relative_to(REPO_ROOT).as_posix()
    except ValueError:
        return None


def main() -> int:
    parser = argparse.ArgumentParser(description="PR/text prompt injection validator")
    source = parser.add_mutually_exclusive_group(required=True)
    source.add_argument("--pr", type=int, help="GitHub PR number (uses gh api)")
    source.add_argument("--text", type=str, help="Raw text to scan")
    source.add_argument("--file", type=Path, help="File path to scan")
    parser.add_argument(
        "--repo",
        type=repo_argument,
        help="owner/name for --pr (default: from git remote origin)",
    )
    parser.add_argument(
        "--strict",
        action="store_true",
        help="Treat warn findings as errors (exit 1)",
    )
    args = parser.parse_args()
    if args.repo is not None and args.pr is None:
        parser.error("--repo is only used with --pr")

    patterns = load_patterns()
    rel_path = None
    trusted = False
    headers: list[tuple[int, str]] = []

    if args.pr is not None:
        repo = args.repo or repo_from_remote()
        text, headers = join_sections(fetch_pr_sections(repo, args.pr))
        source_desc = f"{repo}#{args.pr}"
    elif args.text is not None:
        text = args.text
        source_desc = "--text argument"
    else:
        if not args.file.exists():
            print(f"ERROR: file not found: {args.file}", file=sys.stderr)
            return 2
        try:
            text = args.file.read_text(encoding="utf-8")
        except UnicodeDecodeError:
            print(f"ERROR: not UTF-8 text, cannot scan: {args.file}", file=sys.stderr)
            return 2
        source_desc = str(args.file)
        rel_path = repo_relative(args.file)
        trusted = True

    findings, downgraded = evaluate(text, patterns, rel_path=rel_path, trusted=trusted)
    locate_in_sections(findings, headers)
    marker_note = f" ({downgraded} downgraded by markers)" if downgraded else ""

    if not findings:
        print(f"[OK] No security findings in {source_desc}.")
        return 0

    print(f"[FOUND] {len(findings)} finding(s) in {source_desc}{marker_note}:\n")
    for f in findings:
        print(f.format())

    print()
    result = decide(findings, args.strict)
    if any(f.action == "block" for f in findings):
        print("=> BLOCK: at least one critical finding. PR must be reviewed manually.")
    elif result:
        print("=> STRICT: warn findings treated as errors.")
    else:
        print("=> WARN only: review recommended but not blocking.")
    return result


if __name__ == "__main__":
    sys.exit(main())
