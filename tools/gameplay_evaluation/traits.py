"""武器・技・キャラクターの素の設定を抽出する。入力・装備を経た実効値は PlayMode で確かめる。"""
from collections import defaultdict

import master_data

from . import reach, roles


def _fields(asset, prefix):
    return {k[len(prefix):]: reach.number(float(v), k) for k, v in asset.values.items() if k.startswith(prefix)}


def _optional(asset, key):
    return reach.number(float(asset.values[key]), key) if key in asset.values else None


def _effects(asset):
    # Game.Core.ActionEffectType の順。feature ビットとは別の時間付き効果。
    kinds = ("Armor", "SuperArmor", "Invincible", "DamageReduction", "GuardPoint", "GuardAttack", "KnockbackImmunity")
    effects = []
    for item in master_data.array_entries(asset.body, "actionEffects"):
        values = dict(line.strip().split(": ", 1) for line in item.splitlines())
        index = int(values["type"])
        if not 0 <= index < len(kinds):
            raise ValueError(f"{asset.path} に未知の行動効果があります")
        start, duration = (reach.number(float(values[k])) for k in ("startTime", "duration"))
        effects.append(dict(type=kinds[index], start=start, end=round(start + duration, 8),
                            value=reach.number(float(values["value"]))))
    return effects


def _base(asset):
    return dict(id=asset.path.stem, name=asset.name, guid=asset.guid, fileID=asset.file_id,
                path=str(asset.path), sha256=asset.row()["sha256"])


def _bindings(asset, catalog):
    """EquipmentDefinition に明記された割り当て。暗黙の派生、コアの継承と優先順は実行時に照合する。"""
    owner = asset.path.stem
    source, two_hands, slot, stage = owner, False, None, 0
    for line in asset.body.splitlines():
        field = line.strip()
        if field.startswith(("- core:", "_weaponActions:", "_twoHandedActions:", "actions:", "twoHandedActions:")):
            slot = None
            two_hands = field.startswith(("_twoHandedActions:", "twoHandedActions:"))
            if field.startswith("- core:"):
                source = master_data.require_reference(catalog, field.split(": ", 1)[1],
                                                       "EquipmentDefinition", asset.path, asset.guid).path.stem
            elif field.startswith("_"):
                source = owner
        if field == "lightCombo:":
            slot, stage = "lightCombo", 0
        match = master_data.REF.search(field)
        if not match or match[1] == "0":
            continue
        attack = catalog.get(master_data.key(match[0], asset.guid))
        if not attack or attack.kind != "AttackInfo":
            continue
        if field.startswith("- ") and slot == "lightCombo":
            stage += 1
        else:
            slot, stage = field.split(":", 1)[0], 0
        yield attack.guid, dict(equipment=owner, source=source, twoHands=two_hands, slot=slot, stage=stage)


def _attack(asset, catalog, bindings):
    v = asset.values
    motion = master_data.require_reference(catalog, v["motion"], "MotionDefinition", asset.path, asset.guid)
    pre, active, recovery = (float(motion.values["info." + key]) for key in
                             ("preMotionDuration", "activeMotionDuration", "recoveryDuration"))
    shape = int(v["attack3D.shape"])
    bounds = dict(type=shape)
    if shape == 1:
        counter = v.get("counterStrike")
        if counter and master_data.ref(counter)[0] != "0":
            strike = master_data.require_reference(catalog, counter, "AttackInfo", asset.path, asset.guid)
            bounds["counterStrike"] = strike.path.stem
        if v.get("heldSweep") == "1":
            bounds["heldSweep"] = True
        center, half = [reach.vector(v["attack3D." + part]) for part in ("localCenter", "halfExtents")]
        bounds.update(center=center, half=half, width=2 * half[0], height=2 * half[1], front=center[2] + half[2])
    elif shape == 2:
        bounds["radius"] = float(v["attack3D.radius"])
    elif shape == 3:
        bounds.update(speed=float(v["projectileInfo.speed"]), lifetime=float(v["projectileInfo.lifetime"]),
                      spread=_optional(asset, "projectileInfo.spreadAngle"))
    # GameActionRuntime.IsMovementBlocked の地上攻撃単体での条件。
    blocked = bool(int(v["resources"]) & 1) and not (int(v["movement.usesInput"]) and int(v["endMode"]) == 1)
    return dict(**_base(asset), motion=motion.path.stem, motionGuid=motion.guid, bindings=bindings,
                equipmentSource=("なし", "武器", "盾")[int(v["equipmentSource"])],
                shape=bounds, pre=pre, active=active, recovery=recovery,
                step=float(v["movement.speed"]) * float(v["movement.duration"]),
                stepStart=float(v["movement.startTime"]), movementBlocked=blocked,
                chargeMin=float(v["chargeTimeMin"]), chargeMax=float(v["chargeTimeMax"]),
                chargeMultiplier=float(v["chargeDamageMultiplier"]), multiplier=float(v["damageMultiplier"]),
                damage=_fields(asset, "baseDamage."), stamina=float(v["staminaCost"]), mana=float(v["mpCost"]),
                guardDamage=float(v["guardDamage"]), armorBreak=float(v["armorBreakValue"]),
                feature=int(v["feature"]), effects=_effects(asset),
                aiMin=_optional(asset, "aiEvaluation.effectiveRangeMin"), aiMax=float(v["aiEvaluation.effectiveRangeMax"]),
                aiWindup=_optional(asset, "aiEvaluation.totalWindupTime"), aiThreat=_optional(asset, "aiEvaluation.threatLevel"),
                cancelPoint=float(v["cancelPoint"]), cancelAfter=float(v["cancelAfter"]))


def _gear(asset):
    v = asset.values
    overrides = v.get("_statModifiers.overridesGuard") == "1"
    return dict(**_base(asset), slot=("武器", "盾", "コア")[int(v["_slot"])], weight=float(v["_weight"]),
                preferWeaponTechnique=v["_slot"] == "1" and v.get("_preferWeaponTechnique", "0") == "1",
                armorBonus=_optional(asset, "_statModifiers.bonusArmor"),
                attackBonus=_fields(asset, "_statModifiers.attackBonus."),
                defenseBonus=_fields(asset, "_statModifiers.defenseBonus."),
                guard=_fields(asset, "_statModifiers.guardStats.") if overrides else None)


def _character(asset):
    v = asset.values
    return dict(**_base(asset), team={1: "味方", 2: "敵", 4: "中立"}.get(int(v["belong"]), v["belong"]),
                feature=int(v["feature"]), hp=float(v["maxHp"]), mp=float(v["maxMp"]),
                stamina=float(v["maxStamina"]), staminaRecovery=float(v["staminaRecoveryRate"]),
                speed=float(v["moveSpeed"]), walk=float(v["walkSpeed"]), dash=float(v["dashSpeed"]),
                armor=_optional(asset, "maxArmor"), armorRecovery=_optional(asset, "armorRecoveryRate"),
                shieldRecovery=_optional(asset, "shieldGuardStaminaRecoveryMultiplier"),
                dodgeCost=_optional(asset, "dodgeStaminaCost"), dodgeDuration=_optional(asset, "dodgeDuration"),
                attack=_fields(asset, "baseAttack."), defense=_fields(asset, "baseDefense."))


def report():
    catalog = roles._catalog()
    gear = [a for a in catalog.values() if a.kind == "EquipmentDefinition"]
    bindings = defaultdict(list)
    for asset in gear:
        for guid, row in _bindings(asset, catalog):
            bindings[guid].append(row)
    return dict(source="reference", equipment=[_gear(a) for a in gear],
                characters=[_character(a) for a in catalog.values() if a.kind == "CharacterInfo"],
                attacks=[_attack(a, catalog, bindings[a.guid]) for a in catalog.values() if a.kind == "AttackInfo"])


def markdown(data):
    def fmt(v):
        return "不明" if v is None else f"{v:g}" if isinstance(v, (int, float)) else str(v)

    def table(*cells):
        row(*cells)
        lines.append("|" + "---|" * len(cells))

    def row(*cells):
        lines.append("| " + " | ".join(fmt(v).replace("|", "｜").replace("\n", " ") for v in cells) + " |")

    def short(name):
        return name.removeprefix("PLACEHOLDER_")

    effect_names = dict(Armor="行動アーマー", SuperArmor="ひるみ無効", Invincible="無敵",
                        DamageReduction="被ダメージ軽減", GuardPoint="ガード判定", GuardAttack="ガード攻撃",
                        KnockbackImmunity="吹き飛び耐性")

    def effect_text(e):
        value = f" {e['value']:g}" if e["type"] in ("Armor", "DamageReduction") else ""
        return f"{effect_names[e['type']]}{value}（{e['start']:g}〜{e['end']:g} 秒）"

    def shape_text(s):
        if s.get("counterStrike"):
            return f"当身 → {short(s['counterStrike'])}"
        if s.get("heldSweep"):
            return f"通過区間・幅 {s['width']:g}・高さ {s['height']:g}"
        if s["type"] == 1:
            return f"幅 {s['width']:g}・高さ {s['height']:g}・前端 {s['front']:g}"
        if s["type"] == 2:
            return f"地面半径 {s['radius']:g}"
        if s["type"] == 3:
            return f"弾速 {s['speed']:g}・寿命 {s['lifetime']:g} 秒"
        return "判定なし"

    lines = ["# 技・装備・敵と味方の基礎値", "",
             "マスタの設定値。不明は保存値がない項目。装備・補正を適用した最終値は実際の個体で確かめる。",
             "横振り、縦振り、突きはモーションと軌跡で確認する。判定の幅・高さだけから決めない。",
             "技の威力倍率と実効 DPS、後隙とキャンセル可能時刻、AI の想定距離と実際の命中距離を分ける。", "",
             "## 技とモーション", "",
             "秒と m で表記。踏み込みは設定速度と持続の積。溜めは最短・最大と追加倍率。", ""]
    table("技", "ID", "発生", "持続", "後隙", "威力倍率", "ST", "MP", "踏み込み", "形状", "溜め", "溜め中の自由移動", "モーション")
    for a in data["attacks"]:
        charge = a["chargeMin"] > 0
        row(a["name"], short(a["id"]), a["pre"], a["active"], a["recovery"], a["multiplier"],
            a["stamina"], a["mana"], round(a["step"], 5), shape_text(a["shape"]),
            f"{a['chargeMin']:g}〜{a['chargeMax']:g} ×{a['chargeMultiplier']:g}" if charge else "—",
            ("制限" if a["movementBlocked"] else "要実測") if charge else "—", short(a["motion"]))
    lines.extend(("", "## 防御を崩す能力と発動中の保護", "",
                  "技の削り値と、自分を守る時間付き効果は別。AI の技評価に残っているのは最大距離のみ。個体の攻撃開始条件は配置も確認する。", ""))
    table("技 ID", "ガード削り", "アーマー削り", "行動中の効果", "AI 想定最大距離 m")
    for a in data["attacks"]:
        row(short(a["id"]), a["guardDamage"], a["armorBreak"],
            "、".join(map(effect_text, a["effects"])) or "—", a["aiMax"])
    lines.extend(("", "## 装備の重量とガード", "",
                  "— はガード値の上書きなし。受け値・斬撃カットは上書きがある場合だけ表示。", ""))
    table("装備", "種別", "重量", "アーマー補正", "受け値", "斬撃カット", "片手時のスキル優先先")
    for e in data["equipment"]:
        g = e["guard"]
        row(short(e["id"]), e["slot"], e["weight"], e["armorBonus"],
            g.get("guardStrength") if g else "—", g.get("slashCut") if g else "—",
            ("武器" if e["preferWeaponTechnique"] else "盾") if e["slot"] == "盾" else "—")
    lines.extend(("", "## 装備に明記された技", "",
                  "ガード攻撃は盾でガード中の弱攻撃。右手武器側の割り当てを使う。試作盾の盾打撃は別の武器スキル入力で出す。"
                  "両手とコアの上書き、構えと実際の入力先は実行時に照合する。", ""))
    table("装備", "コア", "両手限定の上書き", "割り当て", "技", "技 ID")
    for a in data["attacks"]:
        for b in a["bindings"]:
            row(short(b["equipment"]), short(b["source"]) if b["equipment"] != b["source"] else "—",
                "あり" if b["twoHands"] else "—", b["slot"] + str(b["stage"] or ""), a["name"], short(a["id"]))
    lines.extend(("", "## 盾を使う技の候補", "",
                  "装備参照先が盾の技。実際の盾のスキル割り当てはシーンの ShieldOption と突き合わせる。", ""))
    table("技", "技 ID", "モーション")
    for a in data["attacks"]:
        if a["equipmentSource"] == "盾":
            row(a["name"], short(a["id"]), short(a["motion"]))
    lines.extend(("", "## 敵と味方の基礎値", "",
                  "盾ガード中の ST 回復倍率は受け値と別。防御は斬撃のみ抜粋。防御属性全体と移動詳細は JSON を参照。", ""))
    table("個体定義", "所属", "HP", "ST", "MP", "移動", "歩行", "ダッシュ", "斬撃防御", "アーマー", "盾 ST 回復倍率")
    for c in data["characters"]:
        row(short(c["id"]), c["team"], c["hp"], c["stamina"], c["mp"], c["speed"], c["walk"], c["dash"],
            c["defense"].get("slash"), c["armor"], c["shieldRecovery"])
    return "\n".join(lines)
