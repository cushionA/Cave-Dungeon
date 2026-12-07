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
