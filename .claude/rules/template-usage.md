---
description: Derive similar GameObjects from existing prefabs as Prefab Variants
---

# テンプレート使用規約

似た構成の GameObject は、既存の Prefab から Prefab Variant として派生させる。テンプレートの一覧ファイルは置かない（2026-12-07 に運用をやめた。経緯は [#357](https://github.com/cushionA/Cave-Dungeon/issues/357)）。

## 派生元の選び方
1. GameObject や Prefab を新しく作る前に、同じ役割の Prefab が `Assets/` の下にないか探す（自前の Prefab は主に `Assets/MyAsset/Data/` にある）
2. あれば、その Prefab の Prefab Variant を作り、違う部分だけを上書きする
3. なければ新しく作る。同じ構成を 2 回以上作るなら、共通部分を Prefab にして派生元にする

## カスタマイズ方針
- コンポーネントの追加: 自由に追加できる
- コンポーネントの削除: Prefab Variant では避ける。必要なら派生元を分ける
- プロパティの変更: Prefab Variant で上書きする。派生元を変えると、上書きしていないすべての Variant に反映される

## 3D キャラクターのひな形

[Assets/MyAsset/Data](../../Assets/MyAsset/Data) の対応する Prefab から Variant を作る。シーンへ置くときは次の設定を確認する。

| 役割 | 派生元 | シーン側の設定 |
|---|---|---|
| 敵 | [PLACEHOLDER_Enemy3D](../../Assets/MyAsset/Data/PLACEHOLDER_Enemy3D.prefab) | 遭遇の参加者に追加し、攻撃、持ち場、指揮官を設定する |
| シスター | [PLACEHOLDER_Sister3D](../../Assets/MyAsset/Data/PLACEHOLDER_Sister3D.prefab) | 騎士、遭遇、戦術、召喚種、出現地点を設定する |
| 騎士 | [PLACEHOLDER_Knight3D](../../Assets/MyAsset/Data/PLACEHOLDER_Knight3D.prefab) | カメラ、シスター、指揮先、装備の候補と表示を設定する |
| 召喚 | [PLACEHOLDER_GoblinEngineer3D](../../Assets/MyAsset/Data/PLACEHOLDER_GoblinEngineer3D.prefab) | シスターの種族欄に本体と見た目を指定する。戦闘参加の設定例は [PLACEHOLDER_DrillEngineer3D](../../Assets/MyAsset/Data/PLACEHOLDER_DrillEngineer3D.prefab) |

- ルートには CharacterActor3D、CharacterController、CharacterMotor3D、DamageReceiver と役割ごとの入力・AI・データを置く。敵、シスター、騎士は召喚のひな形からこの構成を継承する。特定の役割だけの変更は、その Variant 側へ加える。
- 子の `Visual` を Actor の Visual Root に指定し、そこに Animator、CharacterAnimationController、モデルと発射点 `ShotAnchor` を置く。モデルの寸法と原点はこの中で調整する。見た目に移動や被弾用の Collider を追加しない。
- 仮のクリップは Animator 直下の `Body` を動かす。モデル交換時は `Visual` を残し、`Body` を交換する。骨格を変更する場合は Animator の Avatar と Controller、Actor の Attack Motions と被弾姿勢も同じリグ用に指定する。見た目にルートモーションを適用しない。
- 召喚モデルを再利用する場合は Animator を一つまでにし、そのモデルの直下に `ShotAnchor` を置く。[取り付けと再利用の条件](../../designs/systems/SummonSystem.md#召喚モデルの取り付けと再利用)も参照する。
- 工兵の同じ骨格で表示欄を再利用するときは [profile の手順](../../docs/wiki/アセット管理.md#工兵の表示を交換する前に) を使う。調整済みの工兵 Prefab が正本。指定済みの値だけを既存 Variant へ一度写し、個別 override は次回も残す。親と実行時の上書きは行わない。
