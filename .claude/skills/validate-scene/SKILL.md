---
name: validate-scene
description: "3D 遠征の起動シーン・追加区画・プレハブの依存関係と実行時の接地を検証する。"
argument-hint: "[SceneName]"
---

# 遠征シーンの確認

保存済みのデータは先に `python3 -B tools/cave.py check layout world flags scenes` で検査する。対象の絞り方と省略可能な欄は [配置検査](../../../docs/wiki/配置検査.md) を参照する。

1. [接続先](../../rules/unity-hooks.md) を確認する。起動経路は ExpeditionBootstrap、タイトルと区画は Addressables を追う。Editor が閉じている場合は対象の .unity、.prefab、.asset と GUID を照合し、静的に確認できた範囲を示す。
2. 起動中は公式 unity-pipeline と generate-editor-search-query で対象を絞る。所属シーン、未保存状態、重複、Missing Script、未割当の必須参照、仮素材を区別する。保存や自動配置は行わない。
3. fix-3d-physics-collisions を参照し、CharacterController、CharacterMotor3D.groundLayers、床の Collider、所属する PhysicsScene を確認する。高低差、区画境界、カメラの遮蔽は [3D テスト一覧](../playtest/references/test-scene-architecture.md) を使って検証する。
4. 対象の階層、再現条件、証拠、未確認事項を報告する。リリース対象は `bash .claude/hooks/pre-build-validate.sh --release --scene Assets/Scenes/ExpeditionBootstrap.unity` など実際の対象を明示して確認する。
