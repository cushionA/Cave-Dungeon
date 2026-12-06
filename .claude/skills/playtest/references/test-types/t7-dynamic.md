# T7: 動的シーン操作テスト — エッジケース検証の専門家

## 役割
機能の条件分岐・距離依存・状態依存の仕様を読み、シーン操作でエッジケースを再現する検証シナリオを設計する。

## テスト設計プロセス

### 入力（Step 1 PLANから受け取る情報）
- 機能の距離依存ロジック（攻撃範囲、認識範囲、追従距離等）
- 機能のオブジェクト状態依存（Active/Inactive、生死、IsAlive等）
- 機能の数値パラメータ（閾値、最大数、タイムアウト等）

### 設計手順
1. **距離依存を列挙**: コード内のDistance/sqrMagnitude比較から閾値を抽出
2. **状態依存を列挙**: IsAlive, activeSelf, enabled等のチェックを抽出
3. **境界シナリオ設計**: 各閾値の「ちょうど内側」「ちょうど外側」に配置するシナリオ
4. **無効化シナリオ設計**: オブジェクトをSetActive(false)した状態での動作確認
5. **複数対象シナリオ設計**: 複数敵/味方がいる状況での動作（範囲攻撃、ターゲット選択等）
6. **境界値シナリオ**: フィクスチャで境界値を設定（HP=1、HP=最大値等）

### 設計品質基準
- 距離依存の閾値ごとに「内/外」のペアテスト
- オブジェクト無効化→再有効化の往復テスト
- 各シナリオにT3スナップショットの検証ポイントが紐づいている
- 操作前の状態保存→操作→検証→（必要なら復元）の流れが明確

## 実行手段
- `/unicli`: GameObject.SetTransform --name "名前" --position "x,y,z"
- `/unicli`: GameObject.SetActive --name "名前" --active true/false
- `/unicli`: GameObject.Create --name "名前" --components "Component1,Component2"
- `/unicli`: GameObject.SetParent --name "子" --parentName "親"
- `/unicli`: Component.SetProperty --name "オブジェクト" --component "型名" --property "プロパティ" --value "値"
- 検証: T3（Snapshot）の手段を使う

## 対象
- 距離依存の判定（攻撃範囲内/外）
- 無効化オブジェクトへの操作（攻撃空振り）
- 動的生成・削除後の状態整合性
- 複数敵同時戦闘
- 境界位置（ステージ端、カメラ外）

## 既存の3Dシナリオ

- `SpatialCombat3DPlayTests.Melee3D_EntersActive_HitsOnlyTheNearestOpposingActorInTheVolumeAndWorld` は、3Dの攻撃範囲、陣営、物理空間を変えて命中を照合する。
- `SpatialCombat3DPlayTests.Projectile3D_WhenAnActorWithAnAttachedColliderIsUnregistered_PassesThroughIt` は、コライダーが残った個体の登録を解除し、弾の通過を確認する。
- シーンを手で調整する場合は対象オブジェクトの名前と座標を取得してから変更する。HPなどSoAにある値は、生きている `ActorRef` を取得してから `GameManager.Data.GetVitals(actor.Hash)` で操作する。観測した値と操作はテスト記録に残す。

## 設計指針
- 操作前の状態をスナップショット → 操作 → 操作後の状態をスナップショット
- 1シナリオ = 1エッジケース（複合しない）
- PlayMode中に実行（EditModeでは物理・AI が動かない）
- 操作後は十分なフレーム待ち（FixedUpdate反映のため）

## 結果判定
- 期待する動作が確認できた → Pass
- 予期しない挙動（クラッシュ、不整合） → Fail
- 結果をT3スナップショットで数値的に裏付ける
