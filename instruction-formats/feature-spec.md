# Feature Spec 指示フォーマット

このフォーマットを使用して、ゲーム機能の仕様をAIに指示する。
TDDワークフローと連携し、テストケースとアセット要件を含む。

## SDD 3 層との対応 (Wave 5 Phase 23)

本フォーマットは Spec-Driven Development の 3 層 (Spec / Design / Tasks) を
**1 ファイルに圧縮した形**。1 機能の規模では別ファイルに分割するコストが
得られる利益に見合わないため、セクション単位で対応関係を明示する。

| SDD 層 | 本フォーマット内のセクション | 役割 |
|--------|-----------------------------|------|
| **Spec**  | `Overview` + `Behavior` + `Test Cases` | 何が成立するか (verifiableRequirements の素材) |
| **Design** | `Components` + `Required Assets` + `Dependencies` | どう実装するか |
| **Tasks** | (Test Cases 1 個 = 1 task として暗黙) | 実行単位への分解 |

セクション規模が大きい場合 (1 system に 5+ feature) は `designs/specs/{system}/` 以下に
spec.md / design.md / tasks.md と分離する。詳細: `.claude/rules/sdd-workflow.md`。

## フォーマット

```
# Feature: [機能名]

## Overview
[機能の概要と目的を1-3文で記述]

## Behavior
- [振る舞い1: 条件 → 結果]
- [振る舞い2: 条件 → 結果]
- ...

## Components
- [コンポーネント名]: [責務の説明]
  - Dependencies: [依存コンポーネント]
  - Inspector Properties:
    - [プロパティ名] ([型]): [説明] (default: [値])

## Test Cases

### Edit Mode
- [テスト名]: [テスト内容]

### Play Mode (必要な場合)
- [テスト名]: [テスト内容]

## Required Assets
[asset-request.md フォーマットを使用]

## Dependencies
- [依存する他の機能]
- [必要なパッケージ]
```

## 使用例

```
# Feature: カメラ基準の騎士移動

## Overview
遠征中はカメラの水平向きに沿って前進する。メニューに切り替えた後は移動入力を持ち越さない。

## Behavior
- カメラが右を向いている状態で W を押すとワールドの +X 方向に移動する。
- UI アクションマップへの切り替え後は、W を押したままでも前進しない。

## Components
- PlayerCharacterInput3D がアクションマップと入力を処理する。
- CharacterMotor3D が CharacterController.Move を通して衝突を反映する。

## Test Cases
### Edit Mode
- 方向計算を変更する場合は、無入力、軸方向、斜め入力を比較する。
### Play Mode
- PlayerCharacterInput3DPlayTests.ShippedMove_WKeyUsesCameraYaw_AndStopsWhenPlayerMapIsDisabled
  固定更新後の X・Z 座標、向き、UI 切り替え後の停止を確認する。

## Required Assets
- Assets/InputSystem_Actions.inputactions

## Dependencies
- Input System、CharacterController、カメラ、接地可能な床
```
