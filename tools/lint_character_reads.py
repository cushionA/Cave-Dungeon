"""C# loop context for the character data rules in lint_check.py."""

from __future__ import annotations

import re

ACTOR_TYPE = r"(?:CharacterActor3D|BaseCharacter|ManagedCharacter)"
NAME = r"[A-Za-z_]\w*"
LOOP = re.compile(r"\b(?:(?:for|foreach|while)\s*(?=\()|do\b)")
TOKEN = re.compile(r"\w+|[^\s]")
ACTOR_LOOKUP = re.compile(
    rf"\b(?:TryGetActor|TryGetLiveActor)\s*\(\s*(?P<key>{NAME}(?:\s*\.\s*{NAME})*)\s*,"
    rf"\s*out\s+(?:(?:{ACTOR_TYPE}|var)\s+)?(?P<actor>{NAME})\s*\)"
    rf"|\b(?:{ACTOR_TYPE}|var)\s+(?P<binding>{NAME})\s*=\s*"
    rf"[^;{{}}]*?\bGetManaged\s*\(\s*(?P<binding_key>{NAME}(?:\s*\.\s*{NAME})*)\s*\)"
    rf"(?:\s+as\s+{ACTOR_TYPE})?\s*;"
    rf"|\bGetManaged\s*\(\s*(?P<pattern_key>{NAME}(?:\s*\.\s*{NAME})*)\s*\)"
    rf"\s*is\s+(?:not\s+)?{ACTOR_TYPE}\s+(?P<pattern_actor>{NAME})\b"
)
INDEXED_ACTOR = re.compile(rf"\b{ACTOR_TYPE}\s+({NAME})\s*=\s*{NAME}\s*\[")
FOREACH_ACTOR = re.compile(
    rf"\bforeach\s*\(\s*(?:{ACTOR_TYPE}\s+({NAME})\s+in\b|\(\s*{ACTOR_TYPE}\s+({NAME})\s*,)"
)
COMPONENT_ALIAS = re.compile(
    rf"\b{NAME}\s+(?P<alias>{NAME})\s*=\s*(?P<actor>{NAME})\s*\.\s*"
    r"(?:\s*(?:transform|Body|Motor)\s*;|GetComponents?\w*\s*(?:<[^;{}>]+>)?\s*\([^;{}]*?\)\s*;)"
    rf"|\b(?P<source>{NAME})\s*\.\s*TryGetComponent\s*(?:<[^;{{}}>]+>)?\s*"
    rf"\(\s*out\s+{NAME}\s+(?P<out_alias>{NAME})\b"
)
SELF = re.compile(r"(?i)(?:this\.)?(?:_?(?:self|owner)(?:Ref|Hash)?|_actor|ObjectHash)(?:\.(?:Actor|Hash|ObjectHash))?$")
ASSIGNMENT = re.compile(r"\s*(?:\.\s*\w+\s*)*=\s*(?!=|>)")


def loop_ranges(code: str) -> list[tuple[int, int, int]]:
    """Return the header start and statement span of each C# loop."""
    tokens = list(TOKEN.finditer(code))
    values = [token[0] for token in tokens]
    pairs: dict[int, int] = {}
    openings: list[int] = []
    for index, value in enumerate(values):
        if value in ("(", "{", "["):
            openings.append(index)
        elif openings and value == {"(": ")", "{": "}", "[": "]"}[values[openings[-1]]]:
            pairs[openings.pop()] = index

    def statement_end(start: int) -> int:
        if start >= len(tokens):
            return start
        first = values[start]
        if first == "{" and start in pairs:
            return pairs[start] + 1
        if first in ("if", "for", "foreach", "while", "using", "lock", "fixed") and start + 1 in pairs:
            end = statement_end(pairs[start + 1] + 1)
            if first == "if" and end < len(tokens) and values[end] == "else":
                return statement_end(end + 1)
            return end
        index = start
        while index < len(tokens) and values[index] not in (";", "}"):
            index = pairs.get(index, index) + 1
        return min(index + 1, len(tokens))

    index_by_offset = {token.start(): index for index, token in enumerate(tokens)}
    ranges = []
    for loop in LOOP.finditer(code):
        index = index_by_offset[loop.start()]
        if values[index] == "do":
            start = index + 1
        elif index + 1 in pairs:
            start = pairs[index + 1] + 1
        else:
            continue
        end = statement_end(start)
        if start < end:
            ranges.append((loop.start(), tokens[start].start(), tokens[end - 1].end()))
    return ranges


def other_actor_read(code: str, match: re.Match[str], loops: list[tuple[int, int, int]]) -> bool:
    """Require a value use and a loop candidate with locally visible provenance."""
    if ASSIGNMENT.match(code, match.end()):
        return False
    for header, start, end in loops:
        if not start <= match.start() < end:
            continue
        if match["lookup_key"] is not None:
            return not SELF.fullmatch(re.sub(r"\s+", "", match["lookup_key"]))
        prefix = code[header:match.start()]
        actors = {single or tuple_item for single, tuple_item in FOREACH_ACTOR.findall(prefix)}
        actors.update(INDEXED_ACTOR.findall(prefix))
        for lookup in ACTOR_LOOKUP.finditer(prefix):
            key = lookup["key"] or lookup["binding_key"] or lookup["pattern_key"]
            if not SELF.fullmatch(re.sub(r"\s+", "", key)):
                actors.add(lookup["actor"] or lookup["binding"] or lookup["pattern_actor"])
        if match["actor"] in actors:
            return True
        if match["component"] is not None:
            for alias in COMPONENT_ALIAS.finditer(prefix):
                source = alias["actor"] or alias["source"]
                if source in actors and (alias["alias"] or alias["out_alias"]) == match["component"]:
                    return True
    return False
