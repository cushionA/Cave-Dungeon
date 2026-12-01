---
name: bind-assets
description: Bind placed assets to placeholder GameObjects, replacing temporary references
user-invocable: true
disable-model-invocation: true
---

# Bind Assets

配置済みアセットをプレースホルダーGameObjectにバインドする。

## 手順

1. **プレースホルダー検出**: シーン内の `[PLACEHOLDER]` 付きGameObjectを列挙
2. **アセット照合**: `python tools/feature-db.py assets --status pending` で配置パス、ファイルの有無、対象 GameObject / コンポーネント / プロパティを確認
3. **ファイル存在確認**: マッピングされたパスにアセットファイルが存在するか確認
4. **バインド実行**: 配置図の対象プロパティを差し替え、シーンまたはPrefabに保存した参照を確認する。対象欄が空の旧行は元の配置指示を確認する。Unity参照を持たない独立素材は、配置指示とファイルの一致を確認する。
5. **feature-db更新**: 確認済みの素材ごとに `python tools/feature-db.py bind <asset_id>` を実行する。ファイルのみ配置済みで差替えを待つ素材は pending のまま残る。
6. **結果レポート**:

```
=== Asset Binding Results ===

BOUND:
- player_idle.png → Player.SpriteRenderer.sprite ✓
- walk.anim → PlayerAnimator.Walk.motion ✓

STILL PENDING:
- footstep.wav — file not found at Assets/Audio/SFX/footstep.wav

Summary: 2 bound, 1 still pending
```

## 注意
- バインド前にシーンのバックアップを取ることを推奨
- MCP unity tools 経由で実行（利用可能な場合）
- 手動の場合はC#エディタスクリプトを生成して実行
