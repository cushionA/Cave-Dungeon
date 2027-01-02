---
name: create-combat-action
description: 攻撃技、当身、武器スキル、魔法・飛翔体を新しく作り、入力、派生、移動、消費、モーションと判定をゲームに接続するときに使う。
---

# 一つの技を実際の入力で使えるようにする

1. 使い手、装備・持ち方、入力と狙う場面を聞き取る。[発動条件と中断の例](references/sources.md) から必要な観点を選び、入力 → 受付条件 → 消費 → 移動・判定 → 派生 → 復帰を表にする。各段の失敗、ボタン解放、被弾と残す効果も書く。
2. [同系の技を特定](../edit-master-data/SKILL.md) し、[AttackInfo](../../../Assets/MyAsset/Core/ScriptableObjects/AttackInfo.cs)、[動作と消費](../../../Assets/MyAsset/Core/Combat/AttackMotionData.cs)、[モーション](../../../Assets/MyAsset/Core/ScriptableObjects/MotionCatalog.cs) を照合。魔法は [定義](../../../Assets/MyAsset/Core/Combat/Magic/MagicDefinition.cs) と [発射・命中](../../../Assets/MyAsset/Runtime/Combat/Projectile/ProjectileManager3D.cs) も追う。既存設定で表せない分岐は [実装](../create-feature/SKILL.md) に切り出し、失敗する試験から始める。
3. 同系の登録を手本に Unity Editor で新規アセットと .meta を作り、[装備](../create-equipment/SKILL.md) か使用者の行動へ接続。判定開始、終了、キャンセル可能時刻、踏み込みと追尾の終了を [演出](../create-vfx/SKILL.md) と照合する。直接発動と普段の入力を別々に試す。
4. [戦闘試験](../../../Assets/Tests/PlayMode/ExpeditionActionAnimationMockPlayTests.Feel.cs) に入力、残量、選ばれた技、命中、操作復帰の期待値を追加。[action-feel](../action-feel/SKILL.md) で狙った間合いと外れた条件を比較する。失敗時は今回の割当を戻し、新規ファイルは参照がないと確認してから退避する。

## 試験設計の例

[#704 の短剣](https://github.com/cushionA/Cave-Dungeon/issues/704) は実装予定の例。当身失敗時は背後へ移動しない。成功後の無入力は背後斬りまで。R1 と R2 の追撃は選んだ派生だけに少量の追加 MP を課す。残量が消費量の直前・一致・直後を試す。R2 は押下中にスティック方向へ進み、解放直後に移動と追加の斬撃判定が止まることを記録。背後への移動中と追撃の出始めで無敵の条件を分ける。未確定の秒数や消費量は仮説として扱う。
