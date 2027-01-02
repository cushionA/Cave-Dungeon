"""武器と術の得意距離・共通距離・迎撃を、同じ標的と入力誤差で測る。"""
from collections import defaultdict
from itertools import combinations
import json
import math
from pathlib import Path
from random import Random
import re
from statistics import mean

import master_data

from . import players, reach

DEFAULT = Path(__file__).with_name("combat_roles.json")


def _catalog():
    return master_data.catalog({master_data.guid(p): p for p in master_data.ROOTS[0].rglob("*.cs")})


def _source(asset, catalog):
    matches = [a for a in catalog.values() if a.kind == "AttackInfo" and asset in (a.path.stem, a.guid)]
    if len(matches) != 1:
        raise ValueError(f"技を一つに特定できません {asset}")
    attack, = matches
    data = attack.values
    motion = catalog[master_data.key(data["motion"], attack.guid)]
    shape = int(data["attack3D.shape"])
    if shape not in (1, 2, 3) or motion.kind != "MotionDefinition" or int(data["movement.usesInput"]):
        raise ValueError(f"標準の近接・地面範囲・飛翔体に対応します {asset}")
    pre, active, recovery = [float(motion.values["info." + k]) for k in
                             ("preMotionDuration", "activeMotionDuration", "recoveryDuration")]
    center, half = [reach.vector(data["attack3D." + k]) for k in ("localCenter", "halfExtents")]
    return dict(path=str(attack.path), guid=attack.guid, motionGuid=motion.guid, shape=shape,
                attackSha=attack.row()["sha256"], motionSha=motion.row()["sha256"],
                pre=pre, active=active, recovery=recovery, prototype=False, evadeSeconds=0,
                front=center[2] + half[2] if shape == 1 else 0,
                step=float(data["movement.speed"]) * float(data["movement.duration"]),
                multiplier=float(data["damageMultiplier"]), flight=float(data["projectileInfo.lifetime"]),
                radius=float(data["attack3D.radius"]))


def _profile(item, catalog):
    profile = _source(item["attack"], catalog)
    if item["actor"] not in ("knight", "sister") or not item["intent"].strip() or not item["label"].strip():
        raise ValueError("使い手、名称、得意な状況と弱点を指定してください")
    low, high = map(reach.number, item["band"])
    if not .75 <= low < high < reach.number(item["outside"]) <= 24:
        raise ValueError("得意距離の下限・上限・射程外の順に指定してください")
    if any(not 0 <= reach.number(item[k]) <= 1 for k in ("hitMin", "overMax")):
        raise ValueError("命中率の目標は 0〜1 です")
    if "prototype" in item:
        spec = item["prototype"]
        if profile["shape"] != 1 or set(spec) != {
                "front", "step", "evadeSeconds", "multiplier", "pre", "active", "recovery"}:
            raise ValueError("仮技は近接技を元にすべての項目を指定してください")
        if spec["step"] and not profile["step"]:
            raise ValueError("移動を加える場合は踏み込み用の時間がある技を選択してください")
        if (min(map(reach.number, spec.values())) < 0 or not spec["active"] or not spec["front"]
                or not spec["multiplier"]
                or spec["evadeSeconds"] > spec["pre"] + spec["active"] + spec["recovery"]):
            raise ValueError("仮技の時間と距離を確認してください")
        profile.update(spec, prototype=True)
    return dict(profile, **{k: item[k] for k in ("id", "actor", "label", "intent", "band", "outside",
                                                "hitMin", "overMax")})


def plan(config, start, count, ability, holdout):
    if type(start) is not int or type(count) is not int or start < 0 or count <= 0:
        raise ValueError("非負の seed と正の組数が必要です")
    if ability not in ("precise", *players.HYPOTHESES) or (ability == "precise" and count != 1):
        raise ValueError("誤差なしは一組だけ指定してください")
    if config["source"] != "hypothesis":
        raise ValueError("間合いと採否条件は仮説として定義します")
    catalog = _catalog()
    enemy = _source(config["threat"], catalog)
    profiles = [_profile(p, catalog) for p in config["profiles"]]
    ids = [p["id"] for p in profiles]
    common = config["common"]
    if not ids or len(set(ids)) != len(ids) or any(not re.fullmatch("[a-z][a-z0-9_-]*", i) for i in ids):
        raise ValueError("重複のないプロフィール ID が必要です")
    if not common or len(set(common)) != len(common) or any(not .75 <= reach.number(x) <= 24 for x in common):
        raise ValueError("異なる共通距離を指定してください")
    dt = float(re.search(r"Fixed Timestep:\s*(\S+)", Path("ProjectSettings/TimeManager.asset").read_text())[1])
    seconds = reach.number(config["encounterSeconds"])
    period = reach.number(config["threatEvery"])
    if enemy["shape"] != 1 or not dt <= period <= seconds or seconds > 30:
        raise ValueError("敵の標準近接技と試験時間を確認してください")
    for key in ("reaim", "counterRush", "threatSuperArmor"):
        if type(config.get(key, False)) is not bool:
            raise ValueError(f"{key} は真偽値で指定してください")
    if config.get("threatSuperArmor"):
        enemy["superArmor"] = True
    angles = []
    if "angleProbe" in config:
        probe = config["angleProbe"]
        angles = probe["angles"]
        if (not angles or len(set(angles)) != len(angles)
                or any(not -180 <= reach.number(value) < 180 for value in angles)):
            raise ValueError("横方向の試験角度は重複を避け、−180 度以上 180 度未満にしてください")
    policies = ("stand", "approach", "turn") if config.get("reaim") else ("stand", "approach")
    trials = []
    for seed in range(start, start + count):
        error, angle = (0, 0) if ability == "precise" else players.aim_error(ability, seed)
        # 予告を読んで狙う時刻のずれ。距離誤差とは独立にし、同じ seed では全技で共有する。
        jitter = 0 if ability == "precise" else Random(f"counter/{seed}").gauss(
            0, players.HYPOTHESES[ability]["jitter"] / 1000)
        for p in profiles if seed % 2 else reversed(profiles):
            low, high = p["band"]
            mid = (low + high) / 2
            duration = p["pre"] + p["active"] + p["recovery"]

            def add(kind, zone, aim, policy, length, delay=0):
                if not .75 <= reach.number(aim) <= 24:
                    raise ValueError("狙う距離は 0.75〜24 m です")
                requested = round(aim - error, 5)
                distance = max(.75, requested)
                if distance > 25:
                    raise ValueError("誤差を含む開始距離が試験範囲外です")
                trials.append(dict(id=str(len(trials)), profile=p["id"], kind=kind, zone=zone, seed=seed,
                                   policy=policy, aim=round(aim, 5), distance=distance, requested=requested,
                                   angle=round(-angle, 5),
                                   stop=mid, planned=max(0, round(delay / dt)), ticks=math.ceil(length / dt),
                                   threatEvery=round(period / dt) if kind == "exchange" else math.ceil(length / dt) + 1))

            for zone, aim in (("near", low), ("center", mid), ("edge", high), ("outside", p["outside"])):
                add("single", zone, aim, "stand", duration + p["flight"] + .3)
            for offset in angles:
                add("single", "angle", probe["distance"], "stand", duration + p["flight"] + .3)
                trials[-1].update(aimAngle=offset, angle=round(offset - angle, 5))
            add("exchange", "favored", mid, "stand", seconds)
            for distance in common:
                for policy in policies:
                    add("exchange", "common", distance, policy, seconds)
            counter_seconds = max(1.8, enemy["pre"] + duration + .1)
            for policy, lead in (("wait", 0), ("early", .35), ("timed", .07), ("late", -.05)):
                add("counter", "counter", config["counterDistance"], policy, counter_seconds,
                    enemy["pre"] - lead + (jitter if policy != "wait" else 0))
            if config.get("counterRush"):
                add("counter", "counter", config["counterDistance"], "rush", counter_seconds)
    constraints = players.HYPOTHESES.get(ability, {})
    errors = {k: constraints.get(k, 0) for k in ("distance", "angle", "jitter")}
    data = dict(errors=errors, mode="roles", split="holdout" if holdout else "search", ability=ability, config=config,
                start=start, count=count, fixedDeltaTime=dt, profiles=profiles, enemy=enemy, trials=trials)
    return dict(planId=reach.identity(data), **data)


def read_run(directory):
    meta = json.loads((directory / "plan.json").read_text(encoding="utf-8"))
    key = meta.pop("planId")
    if reach.identity(meta) != key or meta["mode"] != "roles":
        raise ValueError("別の計画または改変された計画です")
    profiles = {p["id"]: p for p in meta["profiles"]}
    pending = {t["id"]: t for t in meta["trials"]}
    if len(pending) != len(meta["trials"]):
        raise ValueError("試験 ID が重複しています")
    rows = []
    for line in (directory / "observations.jsonl").read_text(encoding="utf-8-sig").splitlines():
        row = json.loads(line)
        t = pending.pop(row["id"], None)
        if not t or row["planId"] != key:
            raise ValueError("計画違い、または試験 ID の重複です")
        if set(row).intersection(t) != {"id"}:
            raise ValueError("観測に計画条件の上書きがあります")
        p = profiles[t["profile"]]
        if row["actor"] != p["actor"] or row["guid"] != p["guid"]:
            raise ValueError("使い手または技が異なります")
        if not math.isclose(row["fixedDeltaTime"], meta["fixedDeltaTime"], abs_tol=1e-6):
            raise ValueError("固定刻みが異なります")
        if not math.isclose(row["startDistance"], t["distance"], abs_tol=.015):
            raise ValueError("実際の開始距離が計画と異なります")
        for field in ("opportunities", "attacks", "hits", "damage", "incoming", "taken",
                      "threats", "approaches", "rejected", "elapsed"):
            if type(row[field]) is not int or row[field] < 0:
                raise ValueError(f"不正な {field}")
        for field in ("advance", "stamina", "mana"):
            reach.number(row[field])
        if (row["opportunities"] != row["attacks"] + row["rejected"]
                or not 0 < row["elapsed"] <= t["ticks"]
                or (row["hits"] == 0 and row["damage"]) or (not row["incoming"] and row["taken"])
                or row["hits"] > 0 and not row["attacks"]
                or type(row["invulnerable"]) is not bool or type(row["returnedHit"]) is not bool):
            raise ValueError("試行の行動・命中・損失が整合しません")
        for field, count in (("firstTick", "attacks"), ("firstHit", "hits"), ("firstThreat", None)):
            tick = row[field]
            if type(tick) is not int or not -1 <= tick < row["elapsed"] or (
                    count and (tick >= 0) != bool(row[count])):
                raise ValueError(f"不正な {field}")
        if row["returnedHit"] and (row["firstThreat"] < 0 or not row["damage"]):
            raise ValueError("反撃の記録が成立しません")
        if t["kind"] == "single" and row["attacks"] != 1:
            raise ValueError(f"{t['profile']} の単発攻撃が起動しません。射程による空振りと分けてください")
        rows.append(dict(t, **row))
    if pending or not rows or len({r["unity"] for r in rows}) != 1:
        raise ValueError("計測不足または複数の Unity 版が混ざっています")
    rows.sort(key=lambda x: int(x["id"]))
    return dict(meta, planId=key), rows


def _rate(values):
    return sum(values) / len(values) if values else None


def _summary(trials, dt):
    # 攻撃機会は各行動が終わってから再度操作できた回数。戦闘終了後も予定秒数で割る。
    def avg(name):
        return mean(r[name] for r in trials)

    def ratio(resource):
        cost = sum(r[resource] for r in trials)
        return sum(r["damage"] for r in trials) / cost if cost > 0 else None

    duration = trials[0]["ticks"] * dt
    first = [(r["firstHit"] + 1) * dt for r in trials if r["firstHit"] >= 0]
    return dict(n=len(trials), firstHitSeconds=mean(first) if first else None,
                cleanHits=sum(r["damage"] > 0 and not r["incoming"] for r in trials),
                landed=sum(r["hits"] > 0 for r in trials),
                hitRate=_rate([r["hits"] > 0 for r in trials]),
                damagedRate=_rate([r["incoming"] > 0 for r in trials]),
                damage=avg("damage"), taken=avg("taken"), attempts=avg("opportunities"), actions=avg("attacks"),
                actionsPerSecond=avg("attacks") / duration if trials[0]["kind"] == "exchange" else None,
                incoming=avg("incoming"), enemyActions=avg("threats"), rejected=avg("rejected"),
                advance=avg("advance"), approachSeconds=avg("approaches") * dt,
                mana=avg("mana"), stamina=avg("stamina"), damagePerMana=ratio("mana"),
                damagePerStamina=ratio("stamina"),
                dps=avg("damage") / duration if trials[0]["kind"] == "exchange" else None,
                limited=sum(r["requested"] != r["distance"] for r in trials))


def _counter(rows):
    controls = {r["seed"]: r for r in rows if r["policy"] == "wait"}
    results = {}
    for policy in ("early", "timed", "late", "rush"):
        selected = [r for r in rows if r["policy"] == policy]
        if not selected:
            continue
        valid = [r for r in selected if controls[r["seed"]]["incoming"] > 0]
        avoided = [r for r in valid if r["firstThreat"] >= 0 and r["invulnerable"] and not r["incoming"]]
        results[policy] = dict(n=len(valid), excluded=len(selected) - len(valid),
                               incoming=sum(r["incoming"] > 0 for r in valid),
                               cleanHits=sum(r["damage"] > 0 and not r["incoming"] for r in valid),
                               interruptedOrMissing=sum(r["firstThreat"] < 0 for r in valid),
                               evaded=len(avoided), countered=sum(r["returnedHit"] for r in avoided))
    return results


def _profile_result(p, rows, dt):
    by_zone = defaultdict(list)
    by_angle = defaultdict(list)
    for r in rows:
        if r["zone"] == "angle":
            by_angle[r["aimAngle"]].append(r)
        else:
            by_zone[r["zone"], r["policy"], r["aim"]].append(r)

    def zone(name):
        return next(v for (z, _, _), v in by_zone.items() if z == name)

    singles = {z: _summary(zone(z), dt) for z in ("near", "center", "edge", "outside")}
    in_band = [r for r in rows if r["zone"] in ("near", "center", "edge")]
    hits = [r["damage"] for r in in_band if r["hits"]]
    ideal = mean(hits) / (p["pre"] + p["active"] + p["recovery"]) if hits else None
    common = [dict(aim=aim, policy=policy, **_summary(group, dt))
              for (z, policy, aim), group in by_zone.items() if z == "common"]
    return dict(id=p["id"], label=p["label"], actor=p["actor"], prototype=p["prototype"], intent=p["intent"],
                band=p["band"], outside=p["outside"], hitMin=p["hitMin"], overMax=p["overMax"],
                single=singles, idealDps=ideal, step=p["step"], cycleSeconds=p["pre"] + p["active"] + p["recovery"],
                evadeSeconds=p["evadeSeconds"], shape=p["shape"], favored=_summary(zone("favored"), dt), common=common,
                angleProbe=[dict(angle=k, aim=v[0]["aim"], **_summary(v, dt)) for k, v in by_angle.items()],
                counter=_counter([r for r in rows if r["kind"] == "counter"]),
                bandBelowTarget=[z for z in ("near", "center", "edge") if singles[z]["hitRate"] < p["hitMin"]],
                outsideOverTarget=singles["outside"]["hitRate"] > p["overMax"])


def _matchups(profiles):
    # 全案を同じ初期位置で比較。得意距離が異なる試行同士には優劣を付けない。
    def dominates(a, b):
        return (a["dps"] >= b["dps"] and a["taken"] <= b["taken"] and a["mana"] <= b["mana"]
                and a["stamina"] <= b["stamina"] and any(a[k] != b[k] for k in ("dps", "taken", "mana", "stamina")))

    results = []
    for a, b in combinations(profiles, 2):
        cells = []
        for left, right in zip(a["common"], b["common"], strict=True):
            if (left["aim"], left["policy"]) != (right["aim"], right["policy"]):
                raise ValueError("開始距離か戦法が異なります")
            winner = a if dominates(left, right) else b if dominates(right, left) else None
            cells.append(dict(aim=left["aim"], policy=left["policy"], dpsDelta=left["dps"] - right["dps"],
                              takenDelta=left["taken"] - right["taken"],
                              dominates=winner["id"] if winner else None))
        ids = {c["dominates"] for c in cells}
        results.append(dict(left=a["id"], right=b["id"], cells=cells, dominatesAll=cells[0]["dominates"]
                            if len(ids) == 1 else None))
    return results


def report(directory):
    meta, rows = read_run(directory)
    results = [_profile_result(p, [r for r in rows if r["profile"] == p["id"]], meta["fixedDeltaTime"])
               for p in meta["profiles"]]
    return dict(planId=meta["planId"], source="measured", goals=meta["config"]["source"],
                split=meta["split"], ability=meta["ability"], samples=meta["count"], unity=rows[0]["unity"],
                errors=meta["errors"], firstSeed=meta["start"], encounterSeconds=meta["config"]["encounterSeconds"],
                counterDistance=meta["config"]["counterDistance"], threatSuperArmor=meta["enemy"].get("superArmor", False),
                trials=len(rows), profiles=results, matchups=_matchups(results))
