"""操作感の試験計画、近接攻撃の実測、プレイヤーの仮説モデルと対応比較。"""
import argparse
import json
import os
from pathlib import Path
import subprocess
import sys

from gameplay_evaluation import frames, paired, players, reach, roles, role_report, spacing, traits


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def rows(path):
    return [json.loads(s) for s in path.read_text(encoding="utf-8-sig").splitlines() if s.strip()]


def save_plan(directory, plan):
    directory.mkdir(exist_ok=True, parents=True)
    with (directory / "plan.json").open("x", encoding="utf-8") as out:
        json.dump(plan, out, ensure_ascii=False, indent=2, allow_nan=False)
    return dict(plan=str(directory / "plan.json"), planId=plan["planId"], trials=len(plan["trials"]))


def run(directory, capture, camp):
    directory = directory.resolve()
    plan = read(directory / "plan.json")
    if (directory / "observations.jsonl").exists():
        raise ValueError("実測済みの出力先です。新しい計画ディレクトリを使ってください")
    role_mode = plan.get("mode") == "roles"
    if role_mode:
        if capture or camp:
            raise ValueError("--camp と --capture は剣の単発試験に指定してください")
        current = roles.plan(plan["config"], plan["start"], plan["count"], plan["ability"],
                             plan["split"] == "holdout")
        if current["planId"] != plan["planId"]:
            raise ValueError("設定・マスタ・試験条件が変わっています")
    elif reach.profile(plan["attackGuid"]) != plan["profile"]:
        raise ValueError("計画作成時からマスタが変わっています")
    if reach.identity({k: v for k, v in plan.items() if k != "planId"}) != plan["planId"]:
        raise ValueError("試験計画が変更されています")
    env = dict(os.environ, CAVE_FEEL_DIR=str(directory), UNITY_TEST_FILTER="ActionFeel_",
               UNITY_TEST_RUN_DIR=str(directory / "unity"))
    if role_mode:
        env.pop("CAVE_FEEL_DIR")
        env.update(UNITY_TEST_FILTER="CombatRoles_", CAVE_ROLE_DIR=str(directory))
    if camp:
        env["UNITY_TEST_FILTER"] += ";DawnReach_"
    if capture:
        env["CAVE_FEEL_CAPTURE"] = str(directory / "contact.png")
    else:
        env.pop("CAVE_FEEL_CAPTURE", None)
    subprocess.run(["bash", "scripts/run-unity-tests.sh", "PlayMode", str(Path.cwd())],
                   env=env, check=True, stdout=sys.stderr)
    if role_mode:
        return roles.report(directory)
    result = reach.report(directory)
    expected = {"pad": 2, "dodge": 3}
    if camp:
        expected["camp"] = 4
    if any(len(result["controls"].get(key, [])) != count for key, count in expected.items()):
        raise ValueError("必要な入力対照の記録が揃っていません")
    shots = ("contact.png", "camp.png") if camp else ("contact.png",)
    if capture and any(not (directory / shot).is_file() for shot in shots):
        raise ValueError("撮影に失敗しました")
    return result


PROBES = {"static": "TrainingTrace_FreshRunsHitTheSameTargetWithoutSaving",
          "approach": "TrainingTrace_ApproachFromFourMetres", "guard": "BridgeGuard_IronShield_"}


def probe_report(directory, scenario):
    traces = []
    for name in PROBES if scenario == "all" else [scenario]:
        for index in range(2):
            path = directory / f"{name}-{index}.json"
            if not path.is_file():
                raise ValueError(f"記録が足りません {path}")
            data = read(path)
            if data["scenario"] != name:
                raise ValueError(f"試験が異なります {path}")
            if name == "guard":
                if data["guard"] != "Guarded" or data["projectile"] is not bool(index) or reach.number(data["cost"]) <= 0:
                    raise ValueError(f"防御が成立していません {path}")
                traces.append(dict(path=str(path), **data))
            else:
                rows = data["rows"]
                if (data["dropped"] or [r["request"] for r in rows if r["kind"] == "Input"] != [1] or
                        not any(r["kind"] == "Started" and r["request"] == 1 for r in rows) or
                        not any(r["kind"] == "Marker" and r["reason"] == "detonated" for r in rows)):
                    raise ValueError(f"入力・開始・命中の記録が不完全です {path}")
                traces.append(dict(path=str(path), scenario=name, request=1, result="detonated"))
    return dict(traces=traces)


def probe(directory, scenario):
    directory = directory.resolve()
    directory.mkdir(parents=True, exist_ok=False)
    filters = list(PROBES.values()) if scenario == "all" else [PROBES[scenario]]
    env = dict(os.environ, CAVE_PROBE_DIR=str(directory), UNITY_TEST_FILTER=";".join(filters),
               UNITY_TEST_RUN_DIR=str(directory / "unity"))
    subprocess.run(["bash", "scripts/run-unity-tests.sh", "PlayMode", str(Path.cwd())],
                   env=env, check=True, stdout=sys.stderr)
    return probe_report(directory, scenario)


def main():
    p = argparse.ArgumentParser(description=__doc__)
    commands = p.add_subparsers(dest="cmd", required=True)
    cmd = commands.add_parser("traits", help="技の威力・時間・防御効果、装備・敵味方の基礎値を比較")
    cmd.add_argument("--markdown", action="store_true", help="比較表に整形")
    for name, help_text in [("profile", "近接技の実データと時間境界を抽出"), ("plan", "前端と踏み込みの直積を生成")]:
        cmd = commands.add_parser(name, help=help_text)
        cmd.add_argument("--attack", default="PLACEHOLDER_ExpeditionSwordLight1")
        if name == "plan":
            cmd.add_argument("directory", type=Path)
            cmd.add_argument("--reach", type=float, nargs="+", default=[-.5, 0], help="前端の増減 m")
            cmd.add_argument("--step", type=float, nargs="+", default=[.75, 1], help="踏み込み速度倍率")
            cmd.add_argument("--distances", type=float, nargs="*", default=[], help="追加する正面距離 m")
            cmd.add_argument("--holdout", action="store_true", help="別の距離、角度、高低差で検証")
            cmd.add_argument("--aim", type=float, nargs="+", help="静止単体で狙う距離 m。指定すると誤差試験に切替")
            cmd.add_argument("--seeds", type=int, nargs=2, metavar=("START", "COUNT"))
            cmd.add_argument("--ability", choices=players.HYPOTHESES)
    cmd = commands.add_parser("roles", help="得意距離・共通距離・技での回避反撃を比較する計画")
    cmd.add_argument("directory", type=Path)
    cmd.add_argument("--config", type=Path, default=roles.DEFAULT)
    cmd.add_argument("--ability", choices=("precise", *players.HYPOTHESES), default="precise")
    cmd.add_argument("--seeds", type=int, nargs=2, default=(0, 1), metavar=("START", "COUNT"))
    cmd.add_argument("--holdout", action="store_true")
    cmd = commands.add_parser("spacing", help="同じ誤差で狙った距離別の命中を現行と比較")
    cmd.add_argument("directory", type=Path)
    cmd.add_argument("--intervals", action="store_true")
    cmd = commands.add_parser("run", help="Unity PlayMode で計画を計測")
    cmd.add_argument("directory", type=Path)
    cmd.add_argument("--camp", action="store_true", help="暁鐘遠征の野営地でも静止パッド対照を実行")
    cmd.add_argument("--capture", action="store_true", help="パッド入力の命中時に側面の診断画像も出力")
    cmd = commands.add_parser("report", help="実測した境界と射程の過不足を集計")
    cmd.add_argument("directory", type=Path)
    cmd.add_argument("--hit-through", type=float)
    cmd.add_argument("--miss-from", type=float)
    cmd.add_argument("--markdown", action="store_true", help="役割比較を Markdown の表で出力")
    cmd = commands.add_parser("refine", help="命中と空振りの全切替区間に中点を追加")
    cmd.add_argument("directory", type=Path)
    cmd.add_argument("output", type=Path)
    cmd = commands.add_parser("trace", help="既存の戦闘診断から要求ごとに時間経過を集計")
    cmd.add_argument("recording", type=Path)
    cmd = commands.add_parser("probe", help="訓練場の静止・接近と東橋の防御を再現して記録")
    cmd.add_argument("directory", type=Path)
    cmd.add_argument("--scenario", choices=["all", *PROBES], default="all")
    cmd = commands.add_parser("pose-diff", help="同一計画の剣先・標的との隙間・命中を固定 tick ごとに比較")
    cmd.add_argument("before", type=Path)
    cmd.add_argument("after", type=Path)
    cmd = commands.add_parser("diff", help="戦闘診断の再生で最初に異なるイベントを特定")
    cmd.add_argument("baseline", type=Path)
    cmd.add_argument("replay", type=Path)
    cmd = commands.add_parser("dodge", help="解禁、先行受付、着弾、発生、無敵持続から仮の回避入力境界を計算")
    for field in ("cancel", "buffer", "impact", "startup", "invulnerable"):
        cmd.add_argument("--" + field, required=True, type=int, metavar="MS")
    cmd = commands.add_parser("compare", help="独立した seed の対応比較と両側 McNemar 検定")
    cmd.add_argument("observations", type=Path)
    cmd.add_argument("baseline")
    cmd.add_argument("candidate")
    cmd.add_argument("--intervals", action="store_true", help="Statsmodels による照合と差の保守的な区間")
    cmd = commands.add_parser("budget", help="不一致の仮定から十分な試行数の候補を求める")
    cmd.add_argument("--gain", type=float, required=True)
    cmd.add_argument("--loss", type=float, required=True)
    cmd = commands.add_parser("calibrate", help="人の合図・入力の対から個人の誤差を再標本化する準備")
    cmd.add_argument("events", type=Path)
    cmd = commands.add_parser("replay", help="可視の合図から操作能力と戦法別の入力候補を作る")
    cmd.add_argument("events", type=Path)
    cmd.add_argument("--ability", required=True, choices=players.ABILITIES)
    cmd.add_argument("--policy", required=True, choices=players.POLICIES)
    cmd.add_argument("--seed", required=True, type=int)
    cmd.add_argument("--model", type=Path)
    cmd.add_argument("--preferred", type=float, default=2.5, help="狙う間合い m")
    a = p.parse_args()
    try:
        if a.cmd == "traits":
            out = traits.report()
            if a.markdown:
                print(traits.markdown(out))
                return
        elif a.cmd == "profile":
            att = reach.profile(a.attack)
            out = dict(attack=att, probes=frames.boundaries(att))
        elif a.cmd == "plan":
            plan = reach.plan(reach.profile(a.attack), a.reach, a.step, holdout=a.holdout, extra=a.distances)
            if a.aim or a.seeds or a.ability:
                if a.distances or not a.ability:
                    p.error("誤差試験は --distances を外して --aim, --seeds, --ability を指定してください")
                plan = spacing.plan(plan, a.aim, a.seeds, a.ability)
            out = save_plan(a.directory, plan)
        elif a.cmd == "roles":
            out = save_plan(a.directory, roles.plan(read(a.config), *a.seeds, a.ability, a.holdout))
        elif a.cmd == "spacing":
            out = spacing.compare(a.directory, intervals=a.intervals)
        elif a.cmd == "run":
            out = run(a.directory, a.capture, a.camp)
        elif a.cmd == "probe":
            out = probe(a.directory, a.scenario)
        elif a.cmd == "pose-diff":
            out = reach.pose_diff(a.before, a.after)
        elif a.cmd == "refine":
            out = save_plan(a.output, reach.refine(a.directory))
        elif a.cmd == "report":
            if read(a.directory / "plan.json").get("mode") == "roles":
                if a.hit_through is not None or a.miss_from is not None:
                    p.error("roles の採否にはプロフィールごとの目標範囲を使います")
                out = roles.report(a.directory)
                if a.markdown:
                    print(role_report.markdown(out))
                    return
            else:
                if a.markdown:
                    p.error("--markdown は roles の計測結果に指定してください")
                out = reach.report(a.directory, a.hit_through, a.miss_from)
        elif a.cmd == "trace":
            out = frames.timeline(read(a.recording))
        elif a.cmd == "diff":
            out = frames.first_divergence(read(a.baseline), read(a.replay))
        elif a.cmd == "dodge":
            out = dict(source="hypothesis", windowMs=frames.dodge_window(
                a.cancel, a.buffer, a.impact, a.startup, a.invulnerable))
        elif a.cmd == "compare":
            out = paired.compare(rows(a.observations), a.baseline, a.candidate, intervals=a.intervals)
        elif a.cmd == "budget":
            out = paired.budget(a.gain, a.loss)
        elif a.cmd == "calibrate":
            out = players.calibrate(rows(a.events))
        else:
            model = read(a.model) if a.model else None
            out = dict(source="calibrated" if a.ability == "calibrated" else "hypothesis",
                       ability=a.ability, policy=a.policy, seed=a.seed, commands=players.replay(
                           rows(a.events), a.ability, a.policy, a.seed, model=model, preferred=a.preferred))
        print(json.dumps(out, ensure_ascii=False, indent=2, allow_nan=False))
    except ImportError as error:
        p.error(f"統計オプションには tools/gameplay_evaluation/requirements.txt を導入してください。{error}")
    except (OSError, ValueError, TypeError, AttributeError, KeyError, subprocess.CalledProcessError) as error:
        p.error(str(error))


if __name__ == "__main__":
    main()
