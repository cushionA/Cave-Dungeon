"""時刻の出所を保ち、入力・開始・有効化・接触・復帰を要求 ID で追う。"""
from collections import defaultdict
from itertools import product, zip_longest

from combat_trace import summarize


def dodge_window(cancel, buffer, impact, startup, invulnerable):
    """整数 ms の簡略モデル。無敵終了の瞬間は被弾する。バッファは解禁と同時に消費。"""
    if any(type(t) is not int or t < 0 for t in (cancel, buffer, impact, startup, invulnerable)):
        raise ValueError("時間は 0 以上の整数 ms で指定してください")
    latest = impact - startup
    earliest_start = latest - invulnerable + 1
    first = max(0, cancel - buffer) if earliest_start <= cancel else earliest_start
    return [first, latest] if cancel <= latest and first <= latest else None


def boundaries(attack):
    # 一行はテストの入力候補。Unity が既に実行した観測とは分ける。
    return [dict(event=event, tick=tick, seconds=round(tick * attack["fixedDeltaTime"], 6),
                 source="hypothesis", condition=condition)
            for event, ticks in attack["boundaryTicks"].items()
            for tick, condition in product(ticks, ("normal", "hitstop", "interrupted", "empty-stamina",
                                                   "attack+dodge", "turn+lock", "frame-spike", "wall", "slope"))]


def timeline(record):
    summary = summarize(record)
    events = defaultdict(list)
    for row in record["rows"]:
        if row["kind"] != "Marker":
            events[row["request"]].append(row)
    complete = not (summary["dropped"] or summary["missingInputs"] or summary["unresolved"])
    timelines = []
    for request, rows in events.items():
        first = next((r for r in rows if r["kind"] == "Input"), None)
        if not first:
            continue
        item = dict(request=request, input=first["reason"], firstMs={}, tick={})
        start = next((r for r in rows if r["kind"] == "Started"), None)
        for row in rows:
            kind = row["kind"]
            labels = [kind]
            if kind in ("Started", "PhaseChanged"):
                labels.append(row.get("phase"))
            if kind == "Damage" and row.get("hpLost", 0) > 0:
                labels.append("HpLost")
            if kind in ("Completed", "Interrupted") and start and row.get("instance") != start.get("instance"):
                continue
            for label in filter(None, labels):
                # realtime は入力系から記録された実時間。simulationTime と混ぜない。
                if "realtime" in row and "realtime" in first:
                    delay = row["realtime"] - first["realtime"]
                    if delay < 0:
                        raise ValueError(f"要求 {request} の観測時刻が逆転しています")
                    item["firstMs"].setdefault(label, round(delay * 1000, 3))
                if "tick" in row:
                    item["tick"].setdefault(label, row["tick"])
        timelines.append(item)
    if not complete:
        for name in ("started", "contact", "activeContact", "hpLoss", "latencyMs"):
            summary[name] = None
    return dict(source="measured", complete=complete, summary=summary, requests=timelines)


def first_divergence(before, after):
    """リプレイの最初の相違を特定。実時間、セッション内だけ有効な ID は一致条件にしない。"""
    fields = ("scenario", "series", "unity", "fixedDeltaTime", "timeScale")
    if any(before.get(k) != after.get(k) for k in fields):
        raise ValueError("同じシナリオ・実行条件の再生記録を指定してください")
    if not before.get("fixedDeltaTime") or not before.get("series"):
        raise ValueError("固定刻み・記録の種類が不明です")
    for trace in (before, after):
        if trace["dropped"] or not trace["rows"]:
            raise ValueError("欠落または空の記録では最初の相違を決められません")
        summarize(trace)

    def sequence(trace):
        ids = {}
        first = trace["rows"][0]["tick"]
        for entry in trace["rows"]:
            item = {k: entry.get(k) for k in ("kind", "reason", "phase", "scheme", "grip", "guard",
                                              "hpLost", "mpLost")}
            item["relativeTick"] = entry["tick"] - first
            if item["kind"] != "Marker":
                item["inputOrder"] = ids.setdefault(entry["request"], len(ids) + 1)
            yield item

    for index, (a, b) in enumerate(zip_longest(sequence(before), sequence(after))):
        if a != b:
            return dict(matches=False, eventIndex=index, baseline=a, replay=b)
    if not all(timeline(x)["complete"] for x in (before, after)):
        raise ValueError("未解決の要求があるため再生一致は確認できません")
    return dict(matches=True, events=len(before["rows"]))
