"""手動の調整前後にも残せる、役割別試験の表。"""


def markdown(report):
    def fmt(x):
        return "—" if x is None else f"{x:.2f}"

    def label(p):
        return p["label"].replace("|", "｜").replace("\n", " ") + ("（仮技）" if p["prototype"] else "")

    def hit(cell):
        return f"{cell['landed']}/{cell['n']}"

    def table(header):
        lines.extend(("", "| " + " | ".join(header) + " |", "|" + "---|" * len(header)))

    def row(*cells):
        lines.append("| " + " | ".join(str(c) for c in cells) + " |")

    profiles = report["profiles"]
    labels = {p["id"]: label(p) for p in profiles}
    errors = report["errors"]
    lines = ["# 間合いと役割の比較", "",
             f"Unity {report['unity']} で {report['trials']} 条件。{report['split']}、"
             f"{report['ability']}、開始 seed {report['firstSeed']}、各 {report['samples']} 組。",
             f"距離・角度・迎撃時刻の標準偏差は {errors['distance']} m、{errors['angle']} 度、"
             f"{errors['jitter']} ms。目標と誤差は仮説。結果は平地・単体の自動計測。",
             "敵の技に試験用のスーパーアーマーを追加。" if report["threatSuperArmor"] else "敵の技は既存の設定を使用。", "",
             "## 技ごとに守る条件", "",
             "踏み込みは技に指定した前進量。無敵は試験用に追加した時間。目標は各点での命中率。"]
    table(["技", "狙い", "踏み込み m", "追加無敵 秒", "動作 秒", "得意距離の下限", "射程外の上限"])
    for p in profiles:
        row(label(p), p["intent"].replace("|", "｜").replace("\n", " "), fmt(p["step"]), fmt(p["evadeSeconds"]),
            fmt(p["cycleSeconds"]), f"{p['hitMin']:.0%}", f"{p['overMax']:.0%}")
    lines.extend(("", "## 希望する間合いでの単発命中", "",
                  "各列は命中数と試行数。近端・中央・遠端は得意距離の三点。射程外は別に指定した反例。"))
    table(["使い手", "技", "得意距離 m", "近端", "中央", "遠端", "射程外 m", "射程外命中", "要確認"])
    for p in profiles:
        zones = {"near": "近端", "center": "中央", "edge": "遠端"}
        flags = [zones[k] for k in p["bandBelowTarget"]]
        if p["outsideOverTarget"]:
            flags.append("届きすぎ")
        row("騎士" if p["actor"] == "knight" else "シスター", label(p), "〜".join(map(str, p["band"])),
            *(hit(p["single"][key]) for key in zones), p["outside"], hit(p["single"]["outside"]),
            "・".join(flags) or "—")
    angles = profiles[0]["angleProbe"]
    if angles:
        lines.extend(("", "## 左右の角度による命中の差", "",
                      f"{angles[0]['aim']} m を狙って単発を出す。正面は 0 度、左は負、右は正。"
                      "技の向き直りや追尾も含む。振り方はモーションと照合する。"))
        table(["技", *(f"{cell['angle']}°" for cell in angles)])
        for p in profiles:
            row(label(p), *(hit(a) for a in p["angleProbe"]))
    lines.extend(("", "## 得意距離の中央からの継戦", "",
                  f"理論目安は得意距離内で当たった一振りの平均 HP 損失を公称動作秒で割った値。"
                  f"実効 DPS は {report['encounterSeconds']} 秒の総 HP 損失を予定秒数で割る。"
                  "被弾率は敵からのダメージ通知があった試行の割合。コストゼロの効率は未定義。"))
    table(["技", "理論目安", "実効 DPS", "被弾率", "受けた HP 損失", "発動数", "消費 ST", "消費 MP", "損失/ST", "損失/MP"])
    for p in profiles:
        a = p["favored"]
        row(label(p), fmt(p["idealDps"]), fmt(a["dps"]), f"{a['damagedRate']:.0%}",
            *(fmt(a[k]) for k in ("taken", "actions", "stamina", "mana", "damagePerStamina", "damagePerMana")))
    lines.extend(("", "## 同じ開始位置からの比較", "",
                  "連打では技に含まれる移動だけを許可。接近では得意距離の中央まで歩く時間も含む。向き直りは連打の 2 発目以降に標的の実座標から向きを直す上限対照。"
                  "接近時間は移動入力を出した時間。初命中は当たった試行だけの平均。"))
    table(["開始 m", "方策", "技", "実効 DPS", "被弾率", "消費 ST", "消費 MP", "接近秒", "初命中秒", "無被弾で与ダメージ"])
    for i, cell in enumerate(profiles[0]["common"]):
        for p in profiles:
            a = p["common"][i]
            row(cell["aim"], {"stand": "連打", "approach": "接近", "turn": "向き直り"}[cell["policy"]], label(p),
                fmt(a["dps"]), f"{a['damagedRate']:.0%}", fmt(a["stamina"]), fmt(a["mana"]),
                fmt(a["approachSeconds"]), fmt(a["firstHitSeconds"]), f"{a['cleanHits']}/{a['n']}")
    lines.extend(("", "## 敵の一撃に合わせた技", "",
                  f"{report['counterDistance']} m を狙い、無操作で被弾した組だけを比較。"
                  "敵の技が有効になった時に無敵で、その後も被弾せずダメージを返した件数を示す。"
                  "相手の技を先につぶした場合は回避に含めない。"))
    table(["技", "早めの反撃", "直前の無敵回避", "直前の回避後に反撃", "遅めの反撃", "直前の被弾", "対照で被弾せず除外"])
    for p in profiles:
        c = p["counter"]

        def ratio(key, metric="countered"):
            return f"{c[key][metric]}/{c[key]['n']}" if c[key]["n"] else "—"

        row(label(p), ratio("early"), ratio("timed", "evaded"), ratio("timed"), ratio("late"),
            ratio("timed", "incoming"), c["timed"]["excluded"])
    if "rush" in profiles[0]["counter"]:
        lines.extend(("", "## 一撃に合わせる場合と先に攻める場合", "",
                      "敵の攻撃要求は 1 回。同じ時間だけ観測し、直前狙いの単発と開幕からの連打を比べる。"
                      "無傷での攻撃には敵の技を先に止めた場合も含む。"))
        table(["技", "直前の被弾", "連打の被弾", "直前に無傷で攻撃", "連打で無傷で攻撃", "連打で敵の技が有効にならず"])
        for p in profiles:
            timed, rush = p["counter"]["timed"], p["counter"]["rush"]
            row(label(p), *(f"{a[k]}/{a['n']}" if a["n"] else "—"
                            for k in ("incoming", "cleanHits") for a in (timed, rush)), rush["interruptedOrMissing"])
    lines.extend(("", "## 共通条件での偏り", "",
                  "与ダメージ、受けた HP 損失、消費 ST・MP の各平均で、全条件において劣る項目がなく、"
                  "各条件で一つ以上が優れた組を示す。回避や範囲攻撃の価値は個別に確認する。", ""))
    better = [f"- {labels[m['dominatesAll']]} が {labels[m['right'] if m['dominatesAll'] == m['left'] else m['left']]} に優位"
              for m in report["matchups"] if m["dominatesAll"]]
    lines.extend(better or ["該当する組はなかった。"])
    return "\n".join(lines)
