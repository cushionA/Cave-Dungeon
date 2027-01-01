"""戦闘診断の1セッションを集計する。ほかの人・シナリオ・実行とは合算しない。"""
import argparse
from collections import defaultdict
import json
from pathlib import Path
from statistics import median


def summarize(data):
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
        request = row["request"]
        if not isinstance(request, int) or request <= 0:
            raise ValueError("入力要求 ID が不正です")
        observed.add(request)
        if kind == "Input":
            if request in inputs:
                raise ValueError("同じ入力要求 ID に複数の入力があります")
            inputs[request] = row
        elif kind == "Started":
            starts.setdefault(request, row)
        elif kind == "Rejected":
            rejected[row["reason"]].add(request)
        elif kind == "Discarded":
            discarded[row["reason"]].add(request)
        elif kind == "Interrupted":
            interrupted.add(request)
        elif kind == "Damage" and row.get("target") and row.get("targetGeneration"):
            damage.add(request)
            if row.get("guard") in ("Guarded", "JustGuard", "GuardBreak"):
                guarded.add(request)
            if row.get("hpLost", 0) > 0:
                hp.add(request)
            if row.get("mpLost", 0) > 0:
                mp.add(request)
        if kind in ("PhaseChanged", "Started") and row.get("phase") == "Active":
            active.add(request)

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

    return dict(session=data["session"], scenario=data["scenario"], series=data.get("series", "unknown"),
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


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("recording", type=Path)
    parser.add_argument("--json", action="store_true")
    args = parser.parse_args()
    try:
        result = summarize(json.loads(args.recording.read_text(encoding="utf-8-sig")))
    except (OSError, KeyError, AttributeError, TypeError, ValueError) as error:
        parser.error(f"記録を確認してください。{error}")
    if args.json:
        print(json.dumps(result, ensure_ascii=False, indent=2))
        return
    for key in ("session", "scenario", "series", "period", "unity", "fixedDeltaTime", "dropped",
                "missingInputs", "unresolved", "started", "contact", "hpLoss", "activeContact",
                "rejected", "discarded", "interruptedBeforeActive", "guarded", "mpOnly", "latencyMs", "markers"):
        print(key, result[key] if result[key] is not None else "集計対象外")


if __name__ == "__main__":
    main()
