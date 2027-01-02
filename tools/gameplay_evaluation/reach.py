"""装備技のマスタを読み、Unity の座標で前端と踏み込みを独立に変える。"""
from collections import defaultdict
from itertools import product
import hashlib
import json
import math
from pathlib import Path
import re

import master_data


def number(value, label="値"):
    if type(value) not in (int, float) or not math.isfinite(value):
        raise ValueError(f"{label} は有限の数値で指定してください")
    return value


def vector(value):
    parts = re.fullmatch(r"\{x: ([^,]+), y: ([^,]+), z: ([^}]+)\}", value)
    if parts is None:
        raise ValueError(f"Vector3 を読み取れません {value}")
    return [number(float(t)) for t in parts.groups()]


def profile(query):
    assets = master_data.catalog({master_data.guid(p): p for p in master_data.ROOTS[0].rglob("*.cs")})
    choices = [a for a in assets.values() if a.kind == "AttackInfo" and
               query in (a.path.stem, str(a.path), a.name, a.guid, f"{a.guid}:{a.file_id}")]
    if len(choices) != 1:
        raise ValueError(f"AttackInfo が {len(choices)} 件です。master list で GUID を特定してください")
    attack = choices[0]
    data = attack.values
    if data["attack3D.shape"] != "1":
        raise ValueError("現在の空間試験は近接技専用です")
    motion = assets[master_data.key(data["motion"], attack.guid)]
    if motion.kind != "MotionDefinition":
        raise ValueError("技のモーション参照が不正です")
    fixed = re.search(r"Fixed Timestep:\s*(\S+)", Path("ProjectSettings/TimeManager.asset").read_text())
    dt = number(float(fixed[1]))
    center, half = (vector(data["attack3D." + k]) for k in ("localCenter", "halfExtents"))
    pre, active, recovery = [number(float(motion.values["info." + k])) for k in
                             ("preMotionDuration", "activeMotionDuration", "recoveryDuration")]

    def field(name, default=0):
        return number(float(data.get(name, default)), name)

    start, duration = field("movement.startTime"), field("movement.duration")
    cp, after = field("cancelPoint", -1), field("cancelAfter", -1)
    cancel = pre + active + recovery * cp if cp >= 0 else after if after >= 0 else None
    boundaries = dict(activeStart=pre, recoveryStart=pre + active, motionEnd=pre + active + recovery,
                      stepStart=start, stepEnd=start + duration, comboExpiry=field("inputWindow"), cancel=cancel)
    window = field("dodgeBufferBeforeRecovery")
    if window > 0 and active > 0 and recovery > 0:
        boundaries["dodgeBufferStart"] = pre + max(0, active - window)
    ticks = {}
    for name, seconds in boundaries.items():
        if seconds is not None:
            boundary = math.ceil(seconds / dt - 1e-6)
            ticks[name] = list(range(max(0, boundary - 1), boundary + 2))
    return dict(source="reference", attackGuid=attack.guid, motionGuid=motion.guid, name=attack.name,
                attack=str(attack.path), motion=str(motion.path), attackSha=attack.row()["sha256"],
                motionSha=motion.row()["sha256"], fixedDeltaTime=dt, center=center, halfExtents=half,
                front=center[2] + half[2], step=field("movement.speed") * duration,
                usesInput=bool(field("movement.usesInput")), aiRange=field("aiEvaluation.effectiveRangeMax"),
                forwardExtra=field("forwardLightExtraTime"), sprintExtra=field("sprintLightExtraTime"),
                cancelAt=cancel, dodgeBuffer=window, knockback=bool(field("knockbackInfo.hasKnockback")),
                seconds=boundaries, boundaryTicks=ticks)


def brackets(pairs):
    cases = sorted(pairs)
    return [(x, y) for (x, a), (y, b) in zip(cases, cases[1:]) if a != b]


def identity(data):
    encoded = json.dumps(data, sort_keys=True, ensure_ascii=False, allow_nan=False).encode()
    return hashlib.sha256(encoded).hexdigest()


def plan(attack, deltas, scales, *, holdout=False, extra=()):
    if Path(attack["attack"]).stem != "PLACEHOLDER_ExpeditionSwordLight1":
        raise ValueError("現在の計画は模擬戦の騎士が装備する剣の弱初段に対応します")
    if attack["usesInput"]:
        raise ValueError("入力方向を使う技には別の移動試験が必要です")
    variants = sorted(set(product(deltas, scales)))
    if (0, 1) not in variants:
        raise ValueError("現行条件の前端差 0、速度倍率 1 を含めてください")
    # 同じ開始位置で全案を試す。体半径を足した値は探索の目印で、命中の正解ではない。
    anchors = set()
    for delta, scale in variants:
        if number(delta) <= -2 * attack["halfExtents"][2] or not 0 <= number(scale) <= 3:
            raise ValueError("奥行きは正、試験用の踏み込み速度倍率は 0〜3 です")
        anchors.add(attack["front"] + delta + scale * attack["step"] + .30)
    distances = {2.0, 2.5, 3.0, 3.5, 4.25, *extra}
    for x in anchors:
        distances.update(round(x + dx, 3) for dx in (-.05, .05))
    if holdout:
        distances = {round(d + .027, 3) for d in distances}
    wall_distance = 2.6 if holdout else 2.4
    distances.add(wall_distance)
    if any(not .8 <= number(d) <= 6 for d in distances):
        raise ValueError("模擬戦の試験範囲は 0.8〜6 m です")
    sites = [(d, 0, 0, False) for d in sorted(distances)]
    offset = 2.18 if holdout else 2
    sites += [(offset, a, 0, False) for a in ([-43, -23, 23, 43] if holdout else [-60, -30, 30, 60])]
    sites += [(offset, 0, h, False) for h in ([-1.6, -.35, .35, 1.6] if holdout else [-1.75, -.6, .6, 1.75])]
    sites.append((wall_distance, 0, 0, True))
    trials = []
    for i, (distance, angle, height, wall) in enumerate(sites):
        # 先に試す案を入れ替える。剣の軌跡の採取は現行条件に限る。
        for delta, scale in (variants if i % 2 == 0 else reversed(variants)):
            trials.append(dict(id=str(len(trials)), distance=distance, angle=angle, height=height,
                               wall=wall, reachDelta=delta, stepScale=scale,
                               visual=not wall and delta == 0 and scale == 1))
    out = dict(attackGuid=attack["attackGuid"], fixedDeltaTime=attack["fixedDeltaTime"],
               split="holdout" if holdout else "search", profile=attack, trials=trials)
    return dict(planId=identity(out), **out)


def read_run(directory, *, with_samples=False):
    meta = json.loads((directory / "plan.json").read_text())
    key = meta.pop("planId")
    if identity(meta) != key:
        raise ValueError("計画の指紋が一致しません")
    wanted = {t["id"]: t for t in meta["trials"]}
    if len(wanted) != len(meta["trials"]):
        raise ValueError("試験 ID が重複しています")
    results = []
    for line in (directory / "observations.jsonl").read_text(encoding="utf-8-sig").splitlines():
        row = json.loads(line)
        case = wanted.pop(row["id"], None)
        if case is None or row.get("planId") != key or row.get("attackGuid") != meta["attackGuid"]:
            raise ValueError("重複、別の計画、または別の装備の結果です")
        if not math.isclose(row["fixedDeltaTime"], meta["fixedDeltaTime"], abs_tol=1e-6):
            raise ValueError("固定刻みが異なります")
        if not math.isclose(row["front"], meta["profile"]["front"] + case["reachDelta"], abs_tol=1e-5):
            raise ValueError("計画と実測した判定の前端が異なります")
        if not 0 < row["activeTick"] < row["recoveryTick"] < row["endTick"]:
            raise ValueError("行動の観測が不完全です")
        if row["contactTick"] != -1 and not row["activeTick"] <= row["contactTick"] < row["recoveryTick"]:
            raise ValueError("有効時間外の接触です。イベント順序を確認してください")
        for field in ("damage", "advance", "contactAdvance", "targetRadius", "targetHeight"):
            number(row[field])
        if row["damage"] < 0 or row["damage"] > 0 and row["contactTick"] < 0:
            raise ValueError("接触と HP 変化が一致しません")
        if not math.isclose(row["targetRadius"], .3, abs_tol=1e-5) or not math.isclose(
                row["targetHeight"], 1.6, abs_tol=1e-5):
            raise ValueError("標的の寸法が計画と異なります")
        samples = row["blade"]
        if case["visual"] and [b["tick"] for b in samples] != list(range(1, row["recoveryTick"])):
            raise ValueError("剣の標本が不足しています")
        active = [b for b in samples if b["phase"] == "Active"]
        if case["visual"] and [b["tick"] for b in active] != list(range(row["activeTick"], row["recoveryTick"])):
            raise ValueError("剣の有効時間が一致しません")
        gap = min((number(b["gap"]) for b in samples), default=None)
        edge = max((number(b["forwardEdge"]) for b in samples), default=None)
        active_edge = max((b["forwardEdge"] for b in active), default=None)
        # 真正面で前端すらカプセル手前に届かないケースを抽出。角度付きでは奥行きの差を使わない。
        separation = None
        if active_edge is not None and not (case["angle"] or case["height"] or case["wall"]):
            separation = case["distance"] - row["targetRadius"] - active_edge
        results.append(dict(**case, **{k: row[k] for k in ("advance", "damage", "activeTick", "recoveryTick",
                            "endTick", "contactTick", "contactAdvance", "front", "unity", "targetRadius", "targetHeight")},
                            contact=row["contactTick"] >= 0, bladeGap=gap, forwardEdge=edge,
                            activeEdge=active_edge, activeSeparation=separation))
        if with_samples:
            results[-1].update(blade=samples, visualRevision=row.get("visualRevision"))
    if wanted or not results:
        raise ValueError(f"未計測の試験が {len(wanted)} 件あります")
    if len({(r["unity"], r["targetRadius"], r["targetHeight"]) for r in results}) != 1:
        raise ValueError("Unity 版か標的の形状が異なります")
    return dict(planId=key, **meta), results


def pose_diff(before, after):
    """同じ試行・同じ行動時計で、描画とゲーム上の接触の変化を分ける。"""
    plan_a, a = read_run(before, with_samples=True)
    plan_b, b = read_run(after, with_samples=True)
    if plan_a != plan_b or a[0]["unity"] != b[0]["unity"]:
        raise ValueError("同じ計画と Unity 版で再計測してください")
    revisions = []
    for runs in (a, b):
        version = runs[0]["visualRevision"]
        if not isinstance(version, str) or not version.strip() or any(r["visualRevision"] != version for r in runs):
            raise ValueError("表示素材の版が不明か、計測中に変化しました")
        revisions.append(version)
    targets = {r["id"]: r for r in b}
    changes = []
    count = 0
    for old in a:
        if not old["visual"]:
            continue
        count += 1
        new = targets[old["id"]]
        if any(old[k] != new[k] for k in ("activeTick", "recoveryTick", "endTick")):
            raise ValueError(f'{old["id"]} の行動時計が異なります')
        shifts = []
        for x, y in zip(old["blade"], new["blade"], strict=True):
            if x["phase"] != y["phase"]:
                raise ValueError("行動相が異なります")
            tips = [[number(s["tip"][k]) for k in "xyz"] for s in (x, y)]
            shifts.append((math.dist(*tips), abs(x["gap"] - y["gap"]), x["tick"], x["phase"]))
        shift, _, tick, phase = max(shifts, key=lambda t: t[0])
        gap = max(t[1] for t in shifts)
        if max(shift, gap) > 1e-5 or old["contactTick"] != new["contactTick"] or old["damage"] != new["damage"]:
            changes.append(dict(id=old["id"], distance=old["distance"], angle=old["angle"], height=old["height"],
                                tick=tick, phase=phase, maxTipShift=shift, maxGapChange=gap,
                                contactTicks=[old["contactTick"], new["contactTick"]],
                                damage=[old["damage"], new["damage"]]))
    if not count:
        raise ValueError("剣先を採取した試行がありません")
    return dict(planId=plan_a["planId"], unity=a[0]["unity"], visualRevisions=revisions,
                compared=count, changes=changes)


def groups(rows):
    result = defaultdict(list)
    for item in rows:
        result[item["reachDelta"], item["stepScale"]].append(item)
    return result


def front_cases(rows):
    return [r for r in rows if not (r["angle"] or r["height"] or r["wall"])]


def refine(directory):
    meta, rows = read_run(directory)
    if "spacing" in meta:
        raise ValueError("誤差試験は境界探索に使えません")
    if meta["split"] != "search":
        raise ValueError("独立検証の結果を追加探索に使えません")
    variants = groups(rows)
    distances = {r["distance"] for r in front_cases(rows)}
    for tests in variants.values():
        for a, b in brackets([(r["distance"], r["contact"]) for r in front_cases(tests)]):
            distances.add(round((a + b) / 2, 5))
    old = meta["profile"]
    if profile(old["attackGuid"]) != old:
        raise ValueError("計測後にマスタが変わっています")
    return plan(old, {d for d, _ in variants}, {s for _, s in variants}, extra=distances)


def controls(directory, meta, unity):
    """パッド入力の対照は初段の空間走査と別に保持する。contactTick は最初に HP が減った観測。"""
    result = {}
    for name in ("pad", "camp"):
        probes = []
        for path in sorted(directory.glob(f"{name}-*.json")):
            trial = json.loads(path.read_text(encoding="utf-8-sig"))
            if trial["attackGuid"] != meta["attackGuid"] or trial["unity"] != unity or not math.isclose(
                    trial["fixedDeltaTime"], meta["fixedDeltaTime"], abs_tol=1e-6):
                raise ValueError(f"{name} の装備・Unity 版・固定刻みが異なります")
            active = [number(b["forwardEdge"]) for b in trial["blade"] if b["phase"] == "Active"]
            if not active or trial["activeTick"] <= 0:
                raise ValueError(f"{name} の有効中の標本がありません")
            separation = trial["distance"] - trial["targetRadius"] - max(active)
            probes.append(dict(distance=trial["distance"], advance=trial["advance"], damage=trial["damage"],
                               activeTick=trial["activeTick"], hpLossTick=trial["contactTick"],
                               activeEdge=max(active), activeSeparation=separation))
        if probes:
            result[name] = probes
    dodge = [json.loads(path.read_text(encoding="utf-8-sig")) for path in directory.glob("dodge-*.json")]
    if dodge:
        result["dodge"] = sorted(dodge, key=lambda t: t["inputTick"])
    return result


def report(directory, hit_through=None, miss_from=None):
    meta, rows = read_run(directory)
    observations = controls(directory, meta, rows[0]["unity"])
    if "spacing" in meta:
        if hit_through is not None or miss_from is not None:
            raise ValueError("誤差試験の比較には spacing を使ってください")
        return dict(source="measured", split=meta["split"], planId=meta["planId"], profile=meta["profile"],
                    spacing=meta["spacing"], controls=observations, trials=rows)
    decide = hit_through is not None or miss_from is not None
    if decide and (hit_through is None or miss_from is None or not 0 < hit_through < miss_from):
        raise ValueError("届いてほしい距離と届かせない距離を順に指定してください")
    result = []
    for (delta, scale), tests in sorted(groups(rows).items()):
        front = front_cases(tests)
        contact_at = {r["distance"]: r["contact"] for r in front}
        wall = [r for r in tests if r["wall"]]
        summary = dict(reachDelta=delta, stepScale=scale, n=len(tests),
                       transitions=brackets(contact_at.items()),
                       blockedHits=sum(r["contact"] for r in wall),
                       wallControlsInReach=sum(contact_at[r["distance"]] for r in wall),
                       contacts=sum(r["contact"] for r in tests), hpLosses=sum(r["damage"] > 0 for r in tests))
        if decide:
            near = [r for r in front if r["distance"] <= hit_through]
            far = [r for r in front if r["distance"] >= miss_from]
            if not near or not far:
                raise ValueError("採否の距離を挟む実測が不足しています")
            summary.update(short=sum(not r["contact"] for r in near), nearCount=len(near),
                           over=sum(r["contact"] for r in far), farCount=len(far))
            summary["eligible"] = not (summary["short"] or summary["over"] or summary["blockedHits"])
        result.append(summary)
    limits = dict(source="hypothesis", hitThrough=hit_through, missFrom=miss_from) if decide else None
    return dict(source="measured", split=meta["split"], planId=meta["planId"], profile=meta["profile"],
                criteria=limits, variants=result, controls=observations, trials=rows)
