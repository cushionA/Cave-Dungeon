"""可視の合図から入力候補を作る。人間の成功率を出すモデルではない。"""
from random import Random

from .reach import number

# 単位は ms、m、度。実測前に差を探すための仮定。個々の人の強さを表さない。
HYPOTHESES = {
    "human": dict(delay=275, jitter=50, distance=.16, angle=5, miss=.08, reacquire=95,
                  hold=105, interval=170, memory=450),
    "novice": dict(delay=390, jitter=95, distance=.28, angle=10, miss=.2, reacquire=150,
                   hold=160, interval=240, memory=300),
}
ABILITIES = ("oracle", "precise", *HYPOTHESES, "calibrated")
POLICIES = ("attack", "guard", "dodge", "spam", "space", "predict")


def calibrate(rows):
    """同じ人・機器の実際の合図と押下を突き合わせた標本を、その相関を保って再標本化する。"""
    samples, groups, sessions = [], set(), set()
    for row in rows:
        if row.get("series") != "human" or row.get("split") != "calibration":
            raise ValueError("校正専用の人の試遊記録が必要です")
        if not all(isinstance(row[k], str) and row[k].strip() for k in ("participant", "device", "session")):
            raise ValueError("匿名の参加者・機器・セッション識別子が必要です")
        groups.add((row["participant"], row["device"]))
        sessions.add(row["session"])
        if type(row["missed"]) is not bool:
            raise ValueError("見落としを明示してください")
        sample = dict(missed=row["missed"])
        if not sample["missed"]:
            for k in ("delayMs", "distanceError", "angleError", "holdMs", "reacquireMs", "intervalMs"):
                sample[k] = number(row[k], k)
            if min(sample[k] for k in ("delayMs", "holdMs", "reacquireMs", "intervalMs")) < 0:
                raise ValueError("先読み入力は反応時間と別にしてください")
        samples.append(sample)
    if len(groups) != 1 or not any(not s["missed"] for s in samples):
        raise ValueError("参加者と機器を一つに絞り、応答例を含めてください")
    return dict(source="calibrated", sessions=sorted(sessions), samples=samples)


def _errors(ability, model, rng, crowded):
    if ability == "calibrated":
        if not model or model.get("source") != "calibrated" or not model.get("samples"):
            raise ValueError("校正済み標本がありません")
        return rng.choice(model["samples"])
    if ability not in HYPOTHESES:
        return dict(missed=False, delayMs=0, distanceError=0, angleError=0, holdMs=20,
                    reacquireMs=0, intervalMs=0)
    p = HYPOTHESES[ability]
    return dict(missed=rng.random() < p["miss"] * (2 if crowded else 1),
                delayMs=max(0, rng.gauss(p["delay"], p["jitter"])),
                holdMs=max(10, rng.gauss(p["hold"], p["hold"] / 3)),
                distanceError=rng.gauss(0, p["distance"]), angleError=rng.gauss(0, p["angle"]),
                intervalMs=p["interval"], reacquireMs=p["reacquire"])


def aim_error(ability, seed):
    """静止・単体に対する一振りに条件付けた距離と角度の誤差。見落としや反応時間は含めない。"""
    if ability not in HYPOTHESES:
        raise ValueError("仮説モデルを指定してください")
    rng = Random(seed)
    sample = _errors(ability, None, rng, False)
    return sample["distanceError"], sample["angleError"]


def replay(events, ability, policy, seed, *, model=None, preferred=2.5):
    """1イベントは1回の観測機会。時刻はシーン開始からの ms。可視性は記録側で投影・遮蔽を確認する。"""
    if ability not in ABILITIES or policy not in POLICIES or number(preferred) <= 0:
        raise ValueError("能力、戦法、間合いを確認してください")
    if ability == "calibrated" and (not model or not model.get("sessions")):
        raise ValueError("校正済みモデルと校正元セッションが必要です")
    if model and ability != "calibrated":
        raise ValueError("個人モデルを使う能力は calibrated です")
    rng = Random(seed)
    memory = HYPOTHESES.get(ability, {}).get("memory", 450)
    last, ready, seen, commands = -1, 0, {}, []
    for event in events:
        if model and (not event.get("session") or event["session"] in model["sessions"]):
            raise ValueError("校正に使った記録は検証に使えません")
        now = number(event["timeMs"])
        if now < last or now < 0 or type(event["visible"]) is not bool:
            raise ValueError("時刻順の可視観測が必要です")
        last = now
        if not event["visible"] and ability != "oracle":
            continue
        # 内部の命中予定や敵座標、不可視時の状態は上限確認以外では読まない。
        view = event.get("internal", event) if ability == "oracle" else event
        target = view.get("mark", "focus")
        switched = view.get("switched", False) or target in seen and now - seen[target] > memory
        noise = _errors(ability, model, rng, view.get("visibleCount", 1) > 1)
        if noise["missed"]:
            continue
        seen[target] = now
        distance = max(0, number(view["distance"]) + noise["distanceError"])
        angle = number(view["angle"]) + noise["angleError"]
        cue = view["cue"]
        if policy == "predict" and cue != "windup":
            continue
        if policy in ("dodge", "guard") and cue != "swing":
            continue
        if policy in ("guard", "spam", "dodge", "predict"):
            action = "guard" if policy == "guard" else "dodge"
        elif policy == "space" and distance < preferred - .35:
            action = "retreat"
        else:
            action = "attack" if distance <= preferred else "approach"
        delay = noise["delayMs"] + (noise["reacquireMs"] if switched else 0)
        press = round(now + delay)
        if press < ready:
            continue
        hold = round(noise["holdMs"])
        ready = press + max(hold, noise["intervalMs"])
        commands.append(dict(observedMs=now, pressMs=press, releaseMs=press + hold, action=action,
                             aimDegrees=round(angle, 3), estimatedDistance=round(distance, 3)))
    return commands
