---
name: create-vfx
description: 斬撃、魔法、着弾、被弾、攻撃予告の見た目や効果音を新しく作り、発生位置や判定の時刻と同期し、解除と描画負荷を検証するときに使う。
---

# 予告と命中を見分けられる演出を作る

1. プレイヤーに伝える行動を一つ決める。[演出の発火と比較の例](references/sources.md) を使い、予告開始、狙いが確定する時点、発射、接触、ダメージ確定を区別する。空振り、ガード、被弾で中断したときに何を出さないかも決める。
2. 既存の [予告と再利用](../../../Assets/MyAsset/Runtime/Combat/AttackWarningPresentation.cs)、[床予告](../../../Assets/MyAsset/Runtime/Combat/GroundAttackWarning3D.cs)、[飛翔体](../../../Assets/MyAsset/Runtime/Combat/Projectile/ProjectileManager3D.cs) から最も近い経路を選ぶ。武器の軌跡は刃や手、着弾は接触点、危険範囲は実際の支持床を使う。フレームごとに演出を複製せず、開始と解除の責任を一か所に置く。
3. 候補の Prefab・材質・クリップを分け、同じカメラと入力で演出の有無を比較。無音、遮蔽、別の階、複数同時、発動中断と区画解放を試す。[投影](../../../Assets/Tests/PlayMode/GroundAttack3DPlayTests.WarningProjection.cs) と [解放](../../../Assets/Tests/PlayMode/SpatialCombat3DPlayTests.GroundWarningUnload.cs) を確認する。
4. [混戦の視認性](../evaluate-gameplay/references/presentation.md) で誤回避、予告を認識できた時刻、攻撃判定とのずれ、同時表示数、フレーム時間を別に報告する。実機未計測はその旨を残す。残像や音が次の挑戦へ残る場合は接続を戻し、中止・破棄時の回収を直す。
