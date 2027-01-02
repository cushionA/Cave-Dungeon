"""戦闘診断の1セッションを集計する。ほかの人・シナリオ・実行とは合算しない。"""
import argparse
from collections import defaultdict
import json
from pathlib import Path
from statistics import median


def trace_request(rows, marker, request):
    end = len(rows)
    if marker is not None:
        if not 0 <= marker < end or rows[marker]["kind"] != "Marker":
            raise ValueError("記録中の Marker の index を指定してください")
        end = marker
    # 直前に通知された命中が直前の入力に対応するとは限らない。
    start = next((i for i in range(end - 1, -1, -1) if rows[i]["kind"] == "Input"
                  and (request is None or rows[i]["request"] == request)), None)
    if start is None:
        raise ValueError("指定範囲に入力行がありません。欠落した操作や拒否理由は推定できません")
    chosen = rows[start]["request"]
    return dict(request=chosen, marker=marker, rows=[
        {**rows[i], "index": i} for i in range(start, end)
        if rows[i]["kind"] != "Marker" and rows[i]["request"] == chosen])


def summarize(data, *, marker=None, request=None):
    rows = data["rows"]
    inputs = {}
    starts, active, interrupted, damage = {}, set(), set(), set()
    guarded, hp, mp, observed = set(), set(), set(), set()
    rejected, discarded, markers = defaultdict(set), defaultdict(set), []
    times = [row["simulationTime"] for row in rows if "simulationTime" in row]
    for number, row in enumerate(rows):
        kind = row["kind"]
        if kind == "Marker":
            markers.append(dict(index=number, tick=row.get("tick"), reason=row.get("reason")))
            continue
        request_id = row["request"]
        if not isinstance(request_id, int) or request_id <= 0:
            raise ValueError("入力要求 ID が不正です")
        observed.add(request_id)
        if kind == "Input":
            if request_id in inputs:
                raise ValueError("同じ入力要求 ID に複数の入力があります")
            inputs[request_id] = row
        elif kind == "Started":
            starts.setdefault(request_id, row)
        elif kind == "Rejected":
            rejected[row["reason"]].add(request_id)
        elif kind == "Discarded":
            discarded[row["reason"]].add(request_id)
        elif kind == "Interrupted":
            interrupted.add(request_id)
        elif kind == "Damage" and row.get("target") and row.get("targetGeneration"):
            damage.add(request_id)
            if row.get("guard") in ("Guarded", "JustGuard", "GuardBreak"):
                guarded.add(request_id)
            if row.get("hpLost", 0) > 0:
                hp.add(request_id)
            if row.get("mpLost", 0) > 0:
                mp.add(request_id)
        if kind in ("PhaseChanged", "Started") and row.get("phase") == "Active":
            active.add(request_id)

    missing = observed - inputs.keys()
    complete = data["dropped"] == 0 and not missing
    started = inputs.keys() & starts.keys()
    attacks = {i for i in started if inputs[i]["reason"] == "Attack"}
    unresolved = inputs.keys() - started
    for ids in [*rejected.values(), *discarded.values()]:
        unresolved -= ids
    elapsed = []
    for i in started:
        if "realtime" in inputs[i] and "realtime" in starts[i]:
            delay = starts[i]["realtime"] - inputs[i]["realtime"]
            if delay >= 0:
                elapsed.append(delay * 1000)

    def rate(success, total):
        return f"{len(total & success)}/{len(total)}" if total and complete else None

    result = dict(session=data["session"], scenario=data["scenario"], series=data.get("series", "unknown"),
                unity=data.get("unity"), fixedDeltaTime=data.get("fixedDeltaTime"),
                period=[times[0], times[-1]] if times else None, dropped=data["dropped"],
                missingInputs=sorted(missing), unresolved=sorted(unresolved), markers=markers,
                started=rate(started, inputs.keys()), contact=rate(damage, attacks),
                hpLoss=rate(hp, attacks), activeContact=rate(damage, attacks & active),
                interruptedBeforeActive=sorted(attacks & (interrupted - active)),
                guarded=sorted(attacks & guarded), mpOnly=sorted(attacks & (mp - hp)),
                rejected={k: sorted(v) for k, v in rejected.items()},
                discarded={k: sorted(v) for k, v in discarded.items()},
                startedIds=sorted(started), attackIds=sorted(attacks), activeIds=sorted(attacks & active),
                contactIds=sorted(attacks & damage), hpLossIds=sorted(attacks & hp),
                latencyMs=dict(n=len(elapsed), median=round(median(elapsed), 3), maximum=round(max(elapsed), 3))
                if complete and elapsed else None)
    if marker is not None or request is not None:
        result["detail"] = trace_request(rows, marker, request)
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("recording", type=Path)
    parser.add_argument("--marker", type=int, help="Marker の index より前の最後の入力を追跡")
    parser.add_argument("--request", type=int, help="入力要求 ID を指定して追跡（マーカーとの併用可）")
    parser.add_argument("--json", action="store_true")
    args = parser.parse_args()
    try:
        result = summarize(json.loads(args.recording.read_text(encoding="utf-8-sig")),
                           marker=args.marker, request=args.request)
    except (OSError, KeyError, AttributeError, TypeError, ValueError) as error:
        parser.error(f"記録を確認してください。{error}")
    if args.json:
        print(json.dumps(result, ensure_ascii=False, indent=2))
        return
    for key in ("session", "scenario", "series", "period", "unity", "fixedDeltaTime", "dropped",
                "missingInputs", "unresolved", "started", "contact", "hpLoss", "activeContact",
                "rejected", "discarded", "interruptedBeforeActive", "guarded", "mpOnly", "latencyMs", "markers"):
        print(key, result[key] if result[key] is not None else "集計対象外")
    if "detail" in result:
        print("対象入力", result["detail"]["request"])
        for row in result["detail"]["rows"]:
            print(json.dumps(row, ensure_ascii=False))


if __name__ == "__main__":
    main()
