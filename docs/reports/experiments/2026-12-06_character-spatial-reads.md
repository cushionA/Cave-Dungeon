# キャラクター空間表の読み取り調査

`e954fb5d` の `Assets/MyAsset/Runtime` と `Assets/MyAsset/Core` で、#270 の8種類のアクセスを調べた。Roslynで式の種類と型を照合し、`Update`、`FixedUpdate`、`LateUpdate` と `GameLoop` の入口から到達できる呼び出しを集計した。初期化経路には `Awake`、`OnEnable`、`Start`、`Initialize` などから到達する式を入れた。デリゲートやUnityイベントによる間接呼び出しは静的解析で取り切れないため、残りはイベント・静的到達なしの欄に含めた。アクセス箇所の件数にはセッターと参照取得も含む。 [明細](2026-12-06_character-spatial-reads.tsv) [#270](https://github.com/cushionA/Cave-Dungeon/issues/270)

| アクセス | 計 | 毎フレーム | 初期化 | イベント・静的到達なし | キャラクター | 弾・ギミック | カメラ・UI |
|---|---:|---:|---:|---:|---:|---:|---:|
| Transformの位置・向きなど | 121 | 83 | 18 | 20 | 60 | 50 | 11 |
| 座標変換 | 20 | 15 | 0 | 5 | 10 | 10 | 0 |
| コンポーネント取得 | 172 | 38 | 107 | 27 | 100 | 48 | 24 |
| Motorの足元・向き・速度 | 68 | 60 | 0 | 8 | 68 | 0 | 0 |
| bounds | 59 | 45 | 1 | 13 | 41 | 13 | 5 |
| GetManaged | 50 | 20 | 1 | 29 | 50 | 0 | 0 |
| MultiLockTargeting3D.TryGetActor | 40 | 37 | 0 | 3 | 40 | 0 | 0 |
| CharacterVitals.position | 38 | 19 | 1 | 18 | 38 | 0 | 0 |
| **合計** | **568** | **317** | **128** | **123** | **407** | **121** | **40** |

## 共有表へ接続した読み手

探索戦術と反応ガード、ロックオンと誘導弾を優先した。探索戦術は最多48体の足元と胴を観測者ごとに読み、誘導弾は弾ごとに同じ標的や探索候補を読む。号令、連携ワープの標的順位、味方の爆風範囲、HUDの位置も同じ空間表から読む。 [探索戦術](../../../Assets/MyAsset/Runtime/AI/CompanionTactics3D.cs) [ロックオン](../../../Assets/MyAsset/Runtime/Combat/MultiLockTargeting3D.cs) [誘導弾](../../../Assets/MyAsset/Runtime/Combat/Projectile/ProjectileManager3D.Homing.cs)

| 値 | 書き手と読み方 |
|---|---|
| 足元・向き・速度・胴の中心と半径 | `CharacterSpatialSampler3D` が固定更新の3D移動後に書く。登録、ワープ着地、方向指定付きガードの開始、消滅状態の切替では1行を更新する。`ActorRef` は世代ごと照合する。胴の高さは足元と中心の差を2倍して得る。 |
| 胴の有効状態とレイヤー・シーン | 有効状態と0〜31のレイヤーを `ActorMotion3D` の同じバイトに格納する。最新のサンプルを標的判定に使う。シーン番号は `SceneSlots` で物理空間に解決する。 |
| 旧2DのXY・3DのXZ | 旧2Dの位置公開時にXYを共有表のXZへ写し、`GetPlanarPosition` で読む。空間値を公開しない旧データとデータ単体のテスト用に `CharacterVitals.position` の互換経路を持つ。ワールドXYに表示するダメージポップアップは旧2Dの個体に限る。3D戦術は空間表の足元を観測のXZへ投影する。 |
| HP・MP・攻防・状態異常 | HP・MP・攻防は既存のSoAから読み、状態異常の残り時間や付与者は `StatusEffectStore` で照合する。 |

## 実体を読む境界

| 処理 | 理由 |
|---|---|
| 空間の同期・ワープ着地 | 同期は身体から値を採取する。ワープは着地の床・法線とカプセルの現在の空きを検査する。 |
| 近接命中・飛翔体接触・地面への範囲攻撃 | 近接は現在の重なりと射線で命中を確定する。自動誘導は物理クエリで重なりと射線を確認する。飛翔体接触は世代と胴の状態を再検証し、誘導・警告と同じ陣営・生存状態・レイヤーの条件を通って効果を適用する。無敵によるダメージの遮断は効果を適用する時点で判定する。地面への範囲攻撃は着弾時点の接地点・法線をモーターから取る。 |
| 旧2Dの明示ロック・カメラ追従 | 旧2Dの明示ロックは現在の `TargetingCenter` を使う。カメラはキャラ以外も指定できる描画時の `Transform` を追う。 |
| タイトル・初期化・演出 | コンポーネントの取得、床・弾・ステージの座標、モデルへのアニメーション適用は各ライフサイクルの処理で行う。 |

最初の全件検証で、共有シミュレーションを手動で進める誘導・詠唱試験と、共有シミュレーションを停止して3Dモーターを動かす遠征試験の計6件に、同期されていない空間値が渡った。技と弾の更新前に同期し、マネージャーが無効でも独立した3Dの移動後に同期するよう修正した。集合指示を受理した時点では、起点になる個体を1体同期する。 [GameManager](../../../Assets/MyAsset/Runtime/GameManager.cs) [GameLoop](../../../Assets/MyAsset/Runtime/GameLoop.cs) [集合指示](../../../Assets/MyAsset/Runtime/AI/ExpeditionSummonDeployment3D.FieldOrders.cs)

## 機械検出

`CS-DATA-001` はループ本体、候補の型や取得元、およびコンポーネントの値を読む式を合わせて確認する。ループの境界には括弧とブロックを使う。値を読まない参照取得や単純代入は警告対象外。既存検出は8件で、移行後は近接命中と旧2D明示ロックの2件。PRでは `origin/main...HEAD` の新規検出を失敗にし、単一ファイルの検出は警告として扱う。

別メソッドに渡した別名や複雑な型推論はこの検出器の範囲外。その範囲が必要になった時点で、C#の意味モデルを使うRoslynアナライザーへの移行を検討する。 [ルール定義](../../../.claude/rules/lint-patterns.json) [差分検査のテスト](../../../tools/test_lint_check.py)

## Unity Profilerの比較

Unity 6000.6.8f1 Linux Editor、Intel Xeon Platinum 8573C、可視CPU 5、llvmpipeの同じCloud環境で、変更前 `e954fb5d` とPR初回版 `0411b3c4` を順に計測した。両方で同じ計測テストを使用し、PlayModeは各8件成功した。探索戦術は味方16体・敵32体の合成シーンで、次の固定更新を待った各12回の評価を集計した。遭遇と弾は各5回の暖機後、20回の固定更新を個別に測った。表のマーカー値はPerformance Testingの集計値で、各行の固定更新時間は中央値。 [探索戦術の計測](../../../Assets/Tests/PlayMode/CompanionController3DPlayTests.cs) [戦闘の計測](../../../Assets/Tests/PlayMode/SpatialCombat3DPlayTests.Performance.cs)

| 条件 | 評価または固定更新の中央値 | 関連マーカーの変更前 → 変更後 |
|---|---:|---:|
| 自己条件 | 12.6 → 11.9 µs | `CompanionTactics3D.Capture` 2.07 → 1.66 µs |
| 敵の選択 | 71.1 → 52.6 µs | `CompanionTactics3D.Capture` 49.6 → 27.0 µs |
| 敵の数を数える条件 | 177.2 → 80.1 µs | `CompanionTactics3D.Capture` 51.0 → 26.5 µs |
| 報告あり・味方4体、敵8体 | 0.222 → 0.254 ms | `EncounterObservation3D.Capture` 50.2 → 69.9 µs |
| 報告あり・味方16体、敵32体 | 0.820 → 0.856 ms | `EncounterObservation3D.Capture` 150.3 → 325.0 µs |
| 直進弾16発 | 0.136 → 0.145 ms | `ProjectileManager3D.Advance` 7.22 → 9.88 µs |
| 直進弾64発 | 0.256 → 0.295 ms | `ProjectileManager3D.Advance` 3.71 → 4.18 µs |
| ロック済み誘導弾64発 | 0.341 → 0.322 ms | `ProjectileManager3D.Advance` 3.96 → 4.89 µs |

採取した `GC()` の176サンプルは両実行とも0件だった。探索戦術の候補走査とロック済み誘導弾は短くなり、集団戦と直進弾では固定更新の中央値が増えた。計測値は同一Cloud環境の合成シーンでのCPU時間。 [計測方法](../../../.claude/skills/playtest/references/test-types/t5-performance.md)

## 回帰検証

変更前のコードでは、新しいロック候補試験が同期前の移動先を返して失敗した。同じ試験はPR初回版で成功し、同期前の座標、1行同期後の座標、再登録した個体の世代を照合できた。PR初回版の関連24件は全件成功した。

PR初回版はUnity 6000.6.8f1でEditMode 2,448件、PlayMode 945件が成功し、失敗は両方0件だった。セル幅比較と固定ステップ上限比較の明示実行用テストが各1件スキップされた。Lintの回帰テスト15件が成功し、`CS-DATA-*` の差分検出は0件だった。 [Unityの実行手順](../../../README.md#codex-cloudでのunity実行)

PR #289のレビュー修正後は、対象を絞ったEditMode 11件とPlayMode 81件がすべて成功した。方向指定付きガードとワープ着地は、全行同期を待たずに更新された値を返すことを確認した。マネージャー無効時の移動、シーン移動とアンロード後のロック警告、無敵時の警告とダメージ、反射元の切替、連携ワープの候補選択を確認した。EditModeでは空間値がない場合の旧2D座標と、レイヤー番号の範囲およびフラグの保持を検証した。 [レビュー](https://github.com/cushionA/Cave-Dungeon/pull/289#pullrequestreview-6209464529)

初回のレビュー修正後に全体を再実行し、EditMode 2,451件とPlayMode 950件が成功した。失敗は0件で、明示実行用のテストは各1件スキップされた。

再レビューでは、空間表の行が未サンプルの間も地図に前のマーカーが残ることを再現した。修正後は世代付きの行を読み、未サンプルならマーカーを隠し、次の固定更新で採取した新しい足元を表示する。自動誘導は検索結果の保存を `ResolveAutomaticHomingTarget` で行う。最終差分のPlayMode 93件が成功し、実遠征の地図とHUD、誘導と反射、警告、連携、および計測8件を確認した。 [再レビュー](https://github.com/cushionA/Cave-Dungeon/pull/289#pullrequestreview-6209505517)
