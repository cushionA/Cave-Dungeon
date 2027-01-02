---
name: create-character
description: 新しい敵、ボス、仲間、召喚魔物を制作し、キャラクターの設定、Prefab、行動、登場と退場を接続するときに使う。
---

# 一体を作り、実戦で役割を確かめる

1. 陣営、役割、固有の予備動作、対処法を一つずつ決める。[役割と段階変化の例](references/sources.md) を使い、既存個体と交換すると何が変わるか書く。既存個体をどこに置くかだけなら [遭遇設計](../level-design/references/encounter.md) へ。
2. 同じ陣営の [CharacterInfo](../../../Assets/MyAsset/Core/ScriptableObjects/CharacterInfo.cs)、Prefab と [実行時の個体](../../../Assets/MyAsset/Runtime/Character/CharacterActor3D.cs) をたどる。Editor で候補を分け、既存の識別子や共有元を守る。移動速度、ガード、体格、接地、当たり判定、被弾と撃破、[骨格・装備の接続](../bind-assets/SKILL.md) を確認。固有の [技](../create-combat-action/SKILL.md) と [戦術](../create-tactics/SKILL.md) は必要な方だけ追加する。
3. 登場先を選ぶ。通常敵は [遭遇](../../../Assets/MyAsset/Runtime/AI/EncounterCombat3D.cs)、ボスは [フェーズ](../../../Assets/MyAsset/Runtime/World/BossEncounter3D.cs) と移行中の撃破、仲間は [行動制御](../../../Assets/MyAsset/Runtime/AI/CompanionController3D.cs) と号令、召喚は [出撃](../../../Assets/MyAsset/Runtime/AI/ExpeditionSummonDeployment3D.cs) と編成コスト・解除を確認する。
4. 候補シーンで単体、集団、撃破後の再訪を試し、対象が退場しても古い ActorRef への操作や二重報酬が残らないことを確認。[同条件の試遊](../evaluate-gameplay/SKILL.md) で役割の差と対処できた場面を示す。失敗時は候補の登録だけ戻し、元の編成で再試験する。
