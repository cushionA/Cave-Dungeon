"""複数素材の交換を試す。--run の場合だけ一時適用し、静的検査と PlayMode の後に逆順で復元する。"""

import argparse
import json
import os
from pathlib import Path
import subprocess
import sys

import asset_promote as promote
from asset_impact import fingerprint

ROOT = Path(__file__).resolve().parents[1]


def verify_active(root, plans):
    """Unity や別の作業による変更があれば、次の段階に進まない。"""
    promote.verify_editor(root)
    expected = {promote.MANIFEST: plans[-1]["updated"]}
    watched = {}
    for data in plans:
        source = data["summary"]["source"]
        dest = data["summary"]["destination"]
        expected.update({source: None, source + ".meta": None, dest: data["after"], dest + ".meta": data["meta"]})
        watched.update(data["watch"])
    for name, value in expected.items():
        path = promote.file_at(root, name)
        current = path.read_bytes() if path.exists() else None
        if current != (None if value is None else value.encode()):
            raise ValueError(f"一時適用後に変更があります。{name}")
    for name, value in watched.items():
        if fingerprint(promote.file_at(root, name)) != value:
            raise ValueError(f"候補・参照元・登録内容に変更があります。{name}")


def rehearse(root, swaps, test_filter, run):
    result = dict(swaps=[], testFilter=test_filter, run=run, applied=[], restored=[], checks=[], errors=[], recovery=[])
    try:
        if not test_filter.strip() or test_filter.startswith("-") or "\0" in test_filter:
            raise ValueError("実行する PlayMode テストのフィルターを指定してください。")
        if len({key for key, _ in swaps}) != len(swaps):
            raise ValueError("同一の台帳 ID は一度だけ指定してください。")
        if run:
            promote.verify_editor(root)
        plans = [promote.prepare(root, key, candidate) for key, candidate in swaps]
        result["swaps"] = [data["summary"] for data in plans]
        if any(data["manifest"] != plans[0]["manifest"] for data in plans):
            raise ValueError("事前検査の途中で台帳が変更されました。")
        if len({row["destination"].casefold() for row in result["swaps"]}) != len(swaps):
            raise ValueError("複数の素材の移動先が重複しています。")
        if not run:
            return result

        active = []
        for (key, candidate), initial in zip(swaps, plans):
            # 直前の交換で台帳と復旧番号だけが変わる。候補や参照先の差分まで承認しない。
            current = promote.prepare(root, key, candidate) if active else initial
            manifest = active[-1]["updated"] if active else plans[0]["manifest"]
            if current["manifest"] != manifest or current != dict(initial, manifest=manifest, updated=current["updated"]):
                raise ValueError(f"{key} の事前検査後に変更があります。")
            ticket = promote.digest(promote.encode(current))
            try:
                promote.execute(root, key, candidate, ticket)
                result["applied"].append(ticket)
            except (KeyboardInterrupt, promote.IncompleteRollback):
                # 中断やロールバック競合時は、最後の変更を先に復旧しないと台帳の履歴が途切れる。
                archive = root / promote.JOURNAL / (ticket + ".json")
                if archive.is_file() and ticket not in result["applied"]:
                    result["applied"].append(ticket)
                raise
            active.append(current)
            verify_active(root, active)

        environment = dict(os.environ, UNITY_TEST_FILTER=test_filter, UNITY_PROJECT_PATH=str(root))
        for step, command in (("check", [sys.executable, "-B", "tools/cave.py", "check"]),
                              ("PlayMode", ["bash", "scripts/run-unity-tests.sh", "PlayMode"])):
            proc = subprocess.run(command, cwd=root, env=environment, capture_output=True, encoding="utf-8", errors="replace")
            result["checks"].append(dict(step=step, code=proc.returncode, output=(proc.stdout + proc.stderr).strip()))
            if proc.returncode:
                raise ValueError(f"{step} に失敗しました。終了値 {proc.returncode}")
            verify_active(root, active)
    except (Exception, KeyboardInterrupt) as exc:
        result["errors"].append(str(exc) or type(exc).__name__)
    finally:
        # 復元にも同じ台帳を使う。途中で衝突したら、その前の版も手動復旧用に残す。
        result["recovery"] = result["applied"][::-1]
        while result["recovery"]:
            ticket = result["recovery"][0]
            try:
                promote.restore(root, ticket)
            except (Exception, KeyboardInterrupt) as exc:
                result["errors"].append(f"自動復元を停止しました。{exc or type(exc).__name__}")
                break
            result["restored"].append(result["recovery"].pop(0))
    return result


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__, allow_abbrev=False)
    parser.add_argument("--swap", nargs=2, action="append", required=True, metavar=("ID", "CANDIDATE"))
    parser.add_argument("--test-filter", required=True, help="PlayMode のテスト名・フィルター")
    parser.add_argument("--run", action="store_true", help="Unity を閉じて一時適用・検査・復元する")
    parser.add_argument("--json", action="store_true")
    args = parser.parse_args(argv)
    result = rehearse(ROOT, args.swap, args.test_filter, args.run)
    if args.json:
        print(json.dumps(result, ensure_ascii=False, indent=2))
    else:
        print("一時交換" if args.run else "予定（変更なし）", "PlayMode", args.test_filter)
        for row in result["swaps"]:
            print(row["id"], row["source"], "←", row["candidate"], "→", row["destination"])
        for check in result["checks"]:
            print(check["step"], check["code"], check["output"], sep="\n")
        print(f"一時適用 {len(result['applied'])} 件、復元 {len(result['restored'])} 件")
        for error in result["errors"]:
            print(error, file=sys.stderr)
        if result["recovery"]:
            print("外部変更を保護し、Unity を閉じて次の順に復元してください。", file=sys.stderr)
            for ticket in result["recovery"]:
                print("python3 -B tools/cave.py promote --restore", ticket, file=sys.stderr)
    return int(bool(result["errors"]))


if __name__ == "__main__":
    raise SystemExit(main())
