import argparse
import hashlib
import json
import re
import sys
from collections.abc import Iterator
from dataclasses import asdict, dataclass
from pathlib import Path
from urllib.parse import unquote, urlsplit


API_TABLES = {
    Path("docs/wiki/API早見表.md"): ("SaveManager", "Assets/MyAsset/Core/Save/SaveManager.cs"),
    Path("docs/wiki/戦闘システム.md"): ("AttackMotionData", "Assets/MyAsset/Core/Combat/AttackMotionData.cs"),
}
GUIDES = (
    Path("AGENTS.md"), Path("CLAUDE.md"), Path("CLAUDE-WORKFLOWS.md"), Path("README.md"),
    Path(".claude/skills/README.md"), Path("docs/SKILL_LIFECYCLE.md"), Path("docs/compound/README.md"),
    Path(".claude/skills/bind-assets/SKILL.md"), Path("designs/stage-design-notes.md"),
    *(Path(".claude/rules") / f"{name}.md" for name in
      ("game-ui", "asset-workflow", "template-usage", "architecture", "sdd-workflow", "unity-hooks",
       "agent-separation", "effective-harnesses", "README")),
    *(Path("docs/wiki") / f"{name}.md" for name in
      ("アセット管理", "3D制作", "演出制作", "UI制作", "区画とフラグ", "配置検査", "マスタデータ管理",
       "開発ワークフロー", "ツール一覧", "探索と成長", "テスト戦略")),
    *API_TABLES,
    Path("designs/game-design.md"), Path("designs/dependency-graph.md"),
    *(Path("designs/sprints") / f"section-{i}.md" for i in range(1, 5)),
    Path("Architect/00_アーキテクチャ概要.md"), Path("Architect/02_ベースキャラクターとアクションシステム.md"),
    *(Path("designs/systems") / f"{name}.md" for name in
      ("AICore", "AIRuleBuilder", "AdvancedAITemplates", "AssetBinding", "BacktrackReward", "BossSystem",
       "Common_Section1", "Common_Section2", "Common_Section3", "Common_Section4", "CooldownReward",
       "CoopAction", "ElementalGate", "EnemySystem", "GameManager", "GateSystem", "LevelStreaming",
       "MapSystem", "PlayerMovement", "SaveSystem", "SummonSystem", "UISystem_Basic", "WeaponSystem")),
)
FENCE = re.compile(r"^ {0,3}(`{3,}|~{3,})(.*)$")
INLINE_CODE = re.compile(r"(?<!`)(`+)(?!`).*?(?<!`)\1(?!`)")
LINK = re.compile(
    r"(?<!\\)\[(?P<label>[^\]]*)\]\(\s*"
    r"(?P<destination><[^>]*>|(?:[^\s()]|\([^()]*\))+)"
    r"""(?:\s+(?:"[^"]*"|'[^']*'|\([^()]*\)))?\s*\)"""
)
HEADING = re.compile(r"^ {0,3}(#{1,6})[ \t]+(.*)$")
EXTERNAL = re.compile(r"^(?:[A-Za-z][A-Za-z0-9+.-]*:|/)")
LIST_ITEM = re.compile(r"^( *)(?:[-+*]|\d{1,9}[.)])[ \t]+")


def prose_lines(text: str) -> Iterator[tuple[int, str]]:
    fence = ""
    in_list = False
    for number, line in enumerate(text.splitlines(), 1):
        marker = FENCE.match(line)
        if marker:
            if not fence:
                fence = marker[1]
            elif marker[1].startswith(fence) and not marker[2].strip():
                fence = ""
            continue
        if fence:
            continue
        item = LIST_ITEM.match(line)
        if item and (in_list or len(item[1]) < 4):
            in_list = True
            yield number, line
        elif not line.startswith(("    ", "\t")):
            if line.strip():
                in_list = False
            yield number, line


def heading_anchors(text: str) -> set[str]:
    anchors: set[str] = set()
    for _, line in prose_lines(text):
        heading = HEADING.match(line)
        if not heading:
            continue
        title = re.sub(r"[ \t]+#+[ \t]*$", "", heading[2]).strip()
        title = LINK.sub(r"\g<label>", title)
        slug = re.sub(r"[^\w -]", "", title.lower()).replace(" ", "-")
        anchor = slug
        suffix = 1
        while anchor in anchors:
            anchor = f"{slug}-{suffix}"
            suffix += 1
        anchors.add(anchor)
    return anchors


@dataclass(frozen=True)
class Diagnostic:
    rule: str
    severity: str
    file: str
    line: int
    section: str
    target: str
    observed: str
    action: str

    def __str__(self):
        return (f"{self.file}:{self.line}: [{self.severity} {self.rule}] {self.section} "
                f"{self.observed} → {self.target}。{self.action}")


def current_lines(text):
    """履歴・提案の配下は、同じ深さ以上の見出しに戻るまで対象外。"""
    section = ""
    skipped_depth = 0
    for number, line in prose_lines(text):
        heading = HEADING.match(line)
        if heading:
            depth = len(heading[1])
            if skipped_depth and depth <= skipped_depth:
                skipped_depth = 0
            section = heading[2].strip()
            if not skipped_depth and section.startswith(("履歴｜", "提案｜")):
                skipped_depth = depth
        if not skipped_depth:
            yield number, section, line


IGNORE = re.compile(r"<!-- ref:ignore (LINK_PATH|LINK_ANCHOR) ([^<>\s]+) ([^<>\s][^<>]*?) -->")


def project_skill_guides(root):
    # The official Unity skills are local installs. CI checks only the project-owned originals.
    for entry in sorted((root / ".claude/skills").glob("*/SKILL.md")):
        if entry.parent.name.startswith("_") or entry.parent.is_symlink():
            continue
        yield entry.relative_to(root)
        for guide in sorted((entry.parent / "references").rglob("*.md")):
            yield guide.relative_to(root)


def link_diagnostics(root):
    headings = {}
    for guide in dict.fromkeys((*GUIDES, *project_skill_guides(root))):
        source = root / guide
        if not source.is_file():
            yield Diagnostic("GUIDE", "error", guide.as_posix(), 1, "", guide.as_posix(),
                             "案内文書がありません", "移動先と検査対象を照合してください")
            continue
        for number, section, line in current_lines(source.read_text(encoding="utf-8")):
            where = (guide.as_posix(), number, section)
            prose = INLINE_CODE.sub("", line)
            exception = IGNORE.search(prose)
            if "<!-- ref:ignore" in IGNORE.sub("", prose) or len(IGNORE.findall(prose)) > 1:
                yield Diagnostic("IGNORE_FORMAT", "error", *where, "ref:ignore",
                                 "例外の書式が不正です", "同じ行に規則ID・リンク先・理由を一組だけ指定してください")
                exception = None
            for match in LINK.finditer(IGNORE.sub("", prose)):
                destination = match["destination"].removeprefix("<").removesuffix(">")
                if EXTERNAL.match(destination):
                    continue
                url = urlsplit(destination)
                target = (source.parent / unquote(url.path)).resolve() if url.path else source
                if not target.is_relative_to(root) or not target.exists():
                    rule, problem = "LINK_PATH", "プロジェクト内にリンク先がありません"
                elif url.fragment and target.suffix.lower() == ".md" and target.is_file():
                    if target not in headings:
                        headings[target] = heading_anchors(target.read_text(encoding="utf-8"))
                    if unquote(url.fragment) in headings[target]:
                        continue
                    rule, problem = "LINK_ANCHOR", "見出しがありません"
                else:
                    continue
                if exception and (rule, destination) == exception.group(1, 2):
                    yield Diagnostic(rule, "review", *where, destination, f"限定例外（{exception[3]}）",
                                     "移行後に例外を外してください")
                    exception = None
                else:
                    yield Diagnostic(rule, "error", *where, destination, problem,
                                     "相対パスと見出しをリンク先に合わせてください")
            if exception:
                yield Diagnostic("IGNORE_UNUSED", "review", *where, exception[2],
                                 "対象のエラーはありません", "例外を削除してください")


def check_links(root: Path) -> list[str]:
    return [str(item) for item in link_diagnostics(root.resolve()) if item.severity == "error"]


# この2型の単純な公開宣言だけを読む。別の型・メソッド内・コメントの同名語は根拠にしない。
CS_LITERAL = re.compile(r'''//[^\n]*|/\*.*?\*/|@"(?:""|[^"])*"|"(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*' ''',
                        re.DOTALL | re.VERBOSE)
SIGNATURE = re.compile(r"SaveManager\.(\w+)\((\w+)\s+\w+\)")


def public_members(text, owner):
    code = CS_LITERAL.sub(" ", text)
    declaration = re.search(rf"\bpublic\s+(?:sealed\s+)?(?:class|struct)\s+{owner}\b[^{{;]*{{", code)
    if not declaration or re.search(r"(?m)^\s*#(?:if|else|elif)\b", code):
        return None
    start = declaration.end()
    depth = 1
    members = []
    for delimiter in re.finditer(r"[{};]", code[start:]):
        pos = declaration.end() + delimiter.start()
        if depth == 1:
            members.append(code[start:pos + 1].strip())
        if delimiter[0] == "{":
            depth += 1
        elif delimiter[0] == "}":
            depth -= 1
        if depth == 0:
            return members
        start = pos + 1
    return None


def compare_api(owner, ref, members):
    method = owner == "SaveManager"
    parsed = SIGNATURE.fullmatch(ref) if method else re.fullmatch(r"(\w+)", ref)
    if not parsed or members is None:
        return "API_SYNTAX", "undetermined", f"{ref} を静的に判定できません"
    name = parsed[1]
    candidates = [m for m in members if re.search(r"\bpublic\b", m) and re.search(rf"\b{name}\b", m)]
    if method:
        types = []
        for member in candidates:
            signature = re.search(rf"\bpublic\s+\w+\s+{name}\s*\(\s*(\w+)\s+\w+\s*\)", member)
            if signature:
                types.append(signature[1])
        if parsed[2] in types:
            return None
        if len(types) == len(candidates):
            actual = ", ".join(types) or "公開メソッドなし"
            return "API_SIGNATURE", "error", f"文書は {ref}、宣言は {actual}"
    else:
        if any(re.search(rf"\bpublic\s+\w+\s+{name}\s*;$", m) for m in candidates):
            return None
        if not candidates:
            return "API_FIELD", "error", f"{owner}.{name} の公開フィールドがありません"
    return "API_SYNTAX", "undetermined", f"{ref} に対応する宣言が検査範囲外です"


def api_diagnostics(root, guide, owner, target, paths):
    document, source = root / guide, root / target
    if not document.is_file():
        return
    lines = [(n, line) for n, section, line in current_lines(document.read_text(encoding="utf-8"))
             if section == owner]
    where = (guide.as_posix(), lines[0][0] if lines else 1, owner, target)
    if not source.is_file():
        yield Diagnostic("API_SOURCE", "error", *where, "宣言ファイルがありません", "型の移動先を確認してください")
        return
    data = source.read_bytes()
    members = public_members(data.decode("utf-8-sig"), owner)
    rows = 0
    for number, line in lines:
        cell = re.match(r"^\s*\|?([^|]+)\|", line)
        if not cell:
            continue
        ref = cell[1].strip().strip("`")
        if ref in ("API", "フィールド") or re.fullmatch(r":?-+:?", ref):
            continue
        rows += 1
        mismatch = compare_api(owner, ref, members)
        if mismatch:
            rule, severity, observed = mismatch
            yield Diagnostic(rule, severity, guide.as_posix(), number, owner, target, observed,
                             "宣言・利用テストと設計を照合し、表か実装の修正を判断してください")
    if not rows:
        yield Diagnostic("API_TABLE", "error", *where, "API表を特定できません",
                         "型名の見出しと表の第1列を確認してください")
    digest = hashlib.sha256(data).hexdigest()
    stale = [entry["path"]["key"] for entry in paths
             if entry["path"]["verification"] != "unverified"
             and entry["path"].get("verification_hashes", {}).get(target, digest).lower() != digest]
    if stale:
        yield Diagnostic("SOURCE_CHANGED", "review", *where,
                         f"検証時と内容が異なる経路が{len(stale)}件あります（例 {stale[0]}）",
                         "call-paths --changed-only で差分を調べ、該当テストを再実行してください")


def check_references(root: Path) -> list[Diagnostic]:
    root = root.resolve()
    issues = list(link_diagnostics(root))
    manifest = root / "designs/call-paths.json"
    try:
        paths = json.loads(manifest.read_text(encoding="utf-8-sig"))
        for guide, (owner, target) in API_TABLES.items():
            issues.extend(api_diagnostics(root, guide, owner, target, paths))
    except (OSError, ValueError, TypeError, KeyError, AttributeError) as error:
        issues.append(Diagnostic("CALL_PATHS", "error", "designs/call-paths.json", 1, "", "verification_hashes",
                                 str(error), "feature-db.py check-call-path-references で形式を確認してください"))
    return issues


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description="開発ガイドのリンク・明示API参照を検査する")
    parser.add_argument("--json", action="store_true", help="診断と件数をJSONで出力する")
    args = parser.parse_args()
    issues = check_references(Path(__file__).resolve().parent.parent)
    counts = {level: sum(item.severity == level for item in issues)
              for level in ("error", "review", "undetermined")}
    if args.json:
        print(json.dumps({"counts": counts, "diagnostics": [asdict(item) for item in issues]},
                         ensure_ascii=False, indent=2))
    else:
        for item in issues:
            print(item, file=sys.stderr)
        print("参照検査  確定エラー {error}件 / 要確認 {review}件 / 未判定 {undetermined}件".format(**counts))
    sys.exit(1 if counts["error"] else 0)
