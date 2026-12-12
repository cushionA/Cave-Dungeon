import re
import sys
from collections.abc import Iterator
from pathlib import Path
from urllib.parse import unquote, urlsplit


GUIDES = (
    Path("AGENTS.md"),
    Path("CLAUDE.md"),
    Path("CLAUDE-WORKFLOWS.md"),
    Path(".claude/rules/game-ui.md"),
)
FENCE = re.compile(r"^ {0,3}(`{3,}|~{3,})(.*)$")
INLINE_CODE = re.compile(r"(?<!`)(`+)(?!`).*?(?<!`)\1(?!`)")
LINK = re.compile(
    r"(?<!\\)\[(?P<label>[^\]]*)\]\(\s*"
    r"(?P<destination><[^>]*>|(?:[^\s()]|\([^()]*\))+)"
    r"""(?:\s+(?:"[^"]*"|'[^']*'|\([^()]*\)))?\s*\)"""
)
HEADING = re.compile(r"^ {0,3}#{1,6}[ \t]+(.*)$")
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
        title = re.sub(r"[ \t]+#+[ \t]*$", "", heading[1]).strip()
        title = LINK.sub(r"\g<label>", title)
        slug = re.sub(r"[^\w -]", "", title.lower()).replace(" ", "-")
        anchor = slug
        suffix = 1
        while anchor in anchors:
            anchor = f"{slug}-{suffix}"
            suffix += 1
        anchors.add(anchor)
    return anchors


def check_links(root: Path) -> list[str]:
    problems: list[str] = []
    headings: dict[Path, set[str]] = {}
    for guide in GUIDES:
        source = root / guide
        if not source.is_file():
            problems.append(f"{guide}: 案内文書がありません")
            continue

        for number, line in prose_lines(source.read_text(encoding="utf-8")):
            for match in LINK.finditer(INLINE_CODE.sub("", line)):
                destination = match["destination"].removeprefix("<").removesuffix(">")
                if EXTERNAL.match(destination):
                    continue
                url = urlsplit(destination)
                target = (source.parent / unquote(url.path)).resolve() if url.path else source
                if not target.exists():
                    problems.append(f"{guide}:{number}: リンク先がありません {destination}")
                elif url.fragment and target.suffix.lower() == ".md" and target.is_file():
                    if target not in headings:
                        headings[target] = heading_anchors(target.read_text(encoding="utf-8"))
                    if unquote(url.fragment) not in headings[target]:
                        problems.append(f"{guide}:{number}: 見出しがありません {destination}")
    return problems


if __name__ == "__main__":
    issues = check_links(Path(__file__).resolve().parent.parent)
    if issues:
        print("\n".join(issues), file=sys.stderr)
        sys.exit(1)
    print("開発ガイドの参照リンクを検証しました")
