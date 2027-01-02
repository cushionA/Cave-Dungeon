---
name: create-equipment
description: 新しい武器、盾、防具やコアを制作し、入手から装備、持ち替え、攻撃の選択、取り外しと再開までを接続するときに使う。
---

# 装備を追加して持ち替える

1. 入手先と使い手、既存の比較相手を一つ選ぶ。重量、間合い、手数、ガード、移動、固有技のうち何を得て何を失うかを決める。[組み合わせの原文](references/sources.md) を使い、同系統を重ねる場合と採用しない場合も用意する。
2. [既存の参照](../edit-master-data/SKILL.md) と [EquipmentDefinition](../../../Assets/MyAsset/Core/ScriptableObjects/EquipmentDefinition.cs) を読み、同じ登録経路で未使用 ID の候補を作る。Unity Editor で新規アセットを作り、共有先を上書きせず、表示・アイコン、[外見と装着点](../bind-assets/SKILL.md)、入手先、保存時の識別子を接続する。
3. 武器は片手・両手とコアごとに弱、強、構え、[固有技](../create-combat-action/SKILL.md) を列挙し、[実入力の選択](../../../Assets/MyAsset/Runtime/Character/PlayerCombatLoadout3D.cs) と比べる。盾ガード中の弱攻撃、盾の武器スキル、右手技の優先を別々に確認する。防具では不要な武器の分岐を省く。
4. [着脱と補正](../../../Assets/Tests/EditMode/EquipmentDerivedStatsTests.cs)、[持ち方](../../../Assets/Tests/EditMode/WeaponGripActionTests.cs) を参照。入手 → 装備 → 変更 → 再開 → 解除を実行し、重複補正がなく同じ条件なら元の値に戻ることを記録する。問題が出たら試験用セーブと今回の登録を復元し、共有元に変更がないか調べる。
