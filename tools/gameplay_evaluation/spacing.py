"""狙った間合いと実際の距離・角度がずれる場合を、同一の操作誤差で比較する。"""
from . import paired, players, reach


def plan(base, aims, seeds, ability):
    if not aims or not seeds or len(aims) != len(set(aims)):
        raise ValueError("異なる狙い距離と seed の開始・個数を指定してください")
    start, count = seeds
    if start < 0 or count <= 0:
        raise ValueError("seed の開始は非負、個数は正です")
    cases = []
    variants = sorted(reach.groups(base["trials"]))
    for seed in range(start, start + count):
        offset, angle = players.aim_error(ability, seed)
        for aim in aims:
            # 一定の間合いを狙って入力した場合の感度。知覚誤差は推定値から実値を引いた値。
            distance = round(reach.number(aim) - offset, 5)
            if not .8 <= aim <= 6 or not .8 <= distance <= 6:
                raise ValueError("操作誤差を含む距離が模擬戦の試験範囲から外れます")
            for delta, scale in (variants if seed % 2 else reversed(variants)):
                cases.append(dict(id=str(len(cases)), seed=seed, aim=aim, distance=distance,
                                  angle=round(-angle, 5), height=0, wall=False, visual=False,
                                  reachDelta=delta, stepScale=scale))
    data = dict(base, trials=cases, spacing=dict(source="hypothesis", ability=ability,
                aims=aims, seeds=seeds, policy="attack", errors=players.HYPOTHESES[ability]))
    del data["planId"]
    return dict(planId=reach.identity(data), **data)


def compare(directory, *, intervals=False):
    meta, results = reach.read_run(directory)
    if "spacing" not in meta:
        raise ValueError("誤差付きの計画で計測したディレクトリが必要です")
    experiment = meta["spacing"]
    summary = []
    for aim in experiment["aims"]:
        by_variant = reach.groups([r for r in results if r["aim"] == aim])

        def records(key, name):
            return [dict(scenario=f"aim-{aim}m", enemy="capsule", terrain="flat", ability=experiment["ability"],
                         policy="attack", split=meta["split"], variant=name, seed=r["seed"], success=r["contact"])
                    for r in by_variant[key]]

        control = records((0, 1), "current")
        for delta, scale in sorted(by_variant):
            if (delta, scale) == (0, 1):
                continue
            variant = f"front{delta:+g}/step{scale:g}"
            pairs = paired.compare(control + records((delta, scale), variant), "current", variant,
                                   intervals=intervals)
            summary.append(dict(aim=aim, reachDelta=delta, stepScale=scale, **pairs))
    return dict(planId=meta["planId"], source="measured", spacing=experiment, metric="contact", comparisons=summary)
