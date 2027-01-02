---
name: edit-master-data
description: 3Dの技・装備・個体AIの設定を調べるとき、参照元や同名マスタを特定するとき、CSVから数値の変更予定を確認・反映するときに使う。
argument-hint: "対象の敵・技・装備・ID、調べたい値または変更内容"
---

# 設定の出所と影響を調べる

新規の [技](../create-combat-action/SKILL.md)、[装備](../create-equipment/SKILL.md)、[キャラクター](../create-character/SKILL.md)、[戦術](../create-tactics/SKILL.md) は各制作手順を使う。ここでは参照調査と既存数値の更新を扱う。

[マスタデータ管理](../../../docs/wiki/マスタデータ管理.md)の手順を使う。調査依頼では参照元と予定の提示まで。遊びや攻略への影響は [evaluate-gameplay](../evaluate-gameplay/SKILL.md)、素材の交換は [bind-assets](../bind-assets/SKILL.md) を参照する。

1. `python3 -B tools/cave.py master ai --query 追尾弾` のように配置と技を探す。次に `python3 -B tools/cave.py master list --type AttackInfo --query 追尾弾` で同名の候補を比較する。型、パス、GUID、fileID、登場シーン、Prefab の上書きを確認する。
2. `python3 -B tools/cave.py master refs PLACEHOLDER_Bolt3D` などで直接の参照元と参照先を確認する。曖昧なときは `GUID:fileID` を使う。敵1体の変更なら、共有先も変わる案をそのまま適用しない。複雑な上書きや実行時の割当は別途確認する。
3. 数値を試すときは `master list` に `--format csv` を加えて作業用ファイルへ出す。対象行だけを残し、ID、fileID、sha256 は文字列のまま保持する。[対応項目](../../../tools/master_patch.py)の既存の数値だけを変え、`python3 -B tools/cave.py master patch 比較.csv` で変更先、行、変更前後の値を確認する。戦術の優先順、配列、参照、Prefab 上書きはこの方法では書き換えられない。
4. 反映を依頼された場合だけ、Editor が閉じていることと対象の最新差分を確認し、対象ファイルを退避する。同じコマンドに `--apply` を加える。元の値が変わっていたら再出力する。失敗時は今回の差分と退避を照合し、他の変更を巻き戻さない。
5. 変更後は `git diff -- Assets/MyAsset Assets/Animations`、`python3 -B tools/cave.py check master combat` と[対象テスト](../run-tests/SKILL.md)で、実際の技・発射点・射程、共有先の挙動を確認する。
