"""3D 制作の共通入口。個別コマンドの --help と終了値をそのまま使える。"""
import argparse
import json
from pathlib import Path
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[1]
# キーは単独実行時にも使える。追加引数は一括検査時のみ。
COMMANDS = {
    "assets": ("asset_impact.py", "--check"),
    "manifest": ("feature-db.py", "check-asset-manifest"),
    "inventory": ("asset_inventory.py",),
    "combat": ("check_combat_assets.py",),
    "layout": ("check_authoring.py",),
    "master": ("master_data.py", "check"),
    "world": ("world.py", "--check"),
    "flags": ("check_flags.py",),
    "scenes": ("check_expedition_scenes.py",),
    "ui": ("check_ui.py",),
}


STANDALONE = {"promote": "asset_promote.py", "rehearse": "rehearse_assets.py", "regression": "asset_regression.py",
              "trace": "combat_trace.py", "feel": "action_feel.py"}


def main(argv):
    if argv and argv[0] in STANDALONE:
        return subprocess.run([sys.executable, "-B", "tools/" + STANDALONE[argv[0]], *argv[1:]], cwd=ROOT).returncode
    if argv and argv[0] in COMMANDS:
        tool, *defaults = COMMANDS[argv[0]]
        args = defaults if argv[0] == "manifest" else []
        return subprocess.run([sys.executable, "-B", f"tools/{tool}", *args, *argv[1:]], cwd=ROOT).returncode
    parser = argparse.ArgumentParser(description=__doc__, epilog=(
        "assets 素材検索・影響範囲 / regression 素材の回帰試験候補 / trace 戦闘診断の集計 / feel 操作感・間合いの計測 / promote 登録素材の交換 / rehearse 試験交換と復元 / combat 戦闘 Addressables / manifest 仮素材台帳 / inventory 通常素材の収録 / layout 配置・参照 / master マスタ・AI・CSV / "
        "world 区画とイベント / flags フラグ / scenes 読込先 / ui 画面と取得欄。例: cave.py assets --help"))
    parser.add_argument("command", choices=["check", *STANDALONE, *COMMANDS])
    parser.add_argument("checks", nargs="*", help="検査名を列挙。省略時は全件")
    parser.add_argument("--json", action="store_true")
    args = parser.parse_intermixed_args(argv)
    results = {}
    checks = args.checks or COMMANDS
    if unknown := set(checks).difference(COMMANDS):
        parser.error(f"不明な検査: {sorted(unknown)}")
    for name in checks:
        tool, *options = COMMANDS[name]
        command = [sys.executable, "-B", f"tools/{tool}", *options]
        if not args.json:
            print(f"\n[{name}] python3 -B {' '.join(command[2:])}", flush=True)
        result = subprocess.run(command, cwd=ROOT, capture_output=True, encoding="utf-8", errors="replace")
        output = (result.stdout + result.stderr).strip()
        results[name] = {"code": result.returncode, "output": output}
        if not args.json:
            print(output, flush=True)
    if args.json:
        print(json.dumps(results, ensure_ascii=False, indent=2))
    return int(any(result["code"] for result in results.values()))


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
