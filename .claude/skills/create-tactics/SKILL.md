---
name: create-tactics
description: 味方・敵の戦術を新しく組む、判断条件・行動と標的の優先順を変える、切り替えや中断時の挙動を検証するときに使う。
---

# 判断を一つ変えて比較する

1. 望む行動と「同じ状況でも選ばない例」を一対にする。味方は [仲間の行動](../../../Assets/MyAsset/Runtime/AI/CompanionController3D.cs) と [個別戦術](../../../Assets/MyAsset/Runtime/AI/CompanionTactics3D.cs)、敵は [遭遇の意思決定](../../../Assets/MyAsset/Runtime/AI/EncounterCombat3D.cs) をたどる。既存数値の確認だけなら [マスタ調査](../edit-master-data/SKILL.md) へ。
2. 観測可能な事実、行動の優先順位、標的の優先順位、選べないときの次候補、継続・中止条件を表にする。[判断と中断の例](references/sources.md) の検査を現行ルールに適用する。BT や NavMesh の追加は前提にしない。
3. 例として「騎士の HP 低下時に回復を優先」なら、閾値の直前・一致・直後、MP 不足、射線なし、仲間の回復と同時、対象離脱を試す。選択・実行・効果を分け、行動の往復や中止時に残る予約も記録する。
4. 味方は候補を分けて [対応行動の制約](../../../Assets/MyAsset/Editor/DecisionAuthoring.cs) と照合し、`python3 -B tools/cave.py check master` と [実戦の試験](../../../Assets/Tests/PlayMode/ExpeditionMock3DScenePlayTests.SisterTactics.cs) で変更前後を比べる。標的、選択理由、回復成功、戦闘不能、判断が切り替わった回数を残す。無効な案は破棄して元の設定で再現する。
5. [#483](https://github.com/cushionA/Cave-Dungeon/issues/483) は味方の対話編集。対象版で反映手段がなければ条件表と差分、必要な試験を渡す。既存の CSV 数値更新で優先順や配列を作成したとは扱わない。
