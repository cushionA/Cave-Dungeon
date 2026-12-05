---
date: 2026-12-05
session_topic: 3D AIの空間表・射線変更とフェーズ3の観測計測
status: in-progress
branch: feature/AIデータフロー整理
related_pr: null
last_commit: 4c592ab
---

## 引き継ぎ後の更新

- 空間表に胴の有効ビット、所属シーンの番号、足元と胴中心から高さを求める関数を実装した。固定更新の合間の騎士のワープは、着地直後に本人の行だけを同期する。遭遇観測は直前に参加者の行を同期する。新しいシーン番号・支持床IDが不足した場合は、全行同期で番号を回収してから参加者の読み取りをやり直す。
- 探索戦術の観測共有は、16対32の同条件比較を経て試作キャッシュを外した。2人で最低HPの敵を選ぶ場合は各48行を取得する。同時刻のHP変更・瞬間移動・生成を確認する回帰テストを残した。 [同条件の比較](../experiments/2026-12-01_native-3d-observation-profile.md#同条件での共有ありなしの比較)
- 仲間の通常判断は、本人の条件と追従・ガードだけで完結する設定で周囲の走査を省く。標的選択や敵の数によるモード遷移では引き続き周囲を観測する。明示的な全観測と、登録・解除時の候補一覧の更新も回帰テストに含めた。
- 共有表の採用基準と既存キャッシュの参照経路を[設計書5.2](../../../designs/systems/AIDataRefactor3D.md#52-表の一覧)と [#270](https://github.com/cushionA/Cave-Dungeon/issues/270) に反映した。
- Unity 6000.6.8f1 でコンパイルと対象テスト179件が成功した（EditMode 6件、PlayMode 173件）。空間表、遭遇観測・戦闘、仲間判断、連携ワープ、遠征転移、複数ロックを含む。検証した経路とソースのハッシュは [call-paths.json](../../../designs/call-paths.json) に記録した。
- シーン番号の辞書キーを `SceneHandle` にした。既登録シーンの検索が原因だったキャラごとのメモリ割り当てが、12体・48体の観測で0回に戻った。[測定条件と結果](../experiments/2026-12-01_native-3d-observation-profile.md#シーン番号の検索とメモリ割り当て)
- フェーズ2の初版では遭遇の直接視認を有向1組1ビットで記録する方式を実装した。16対32ならビット列本体は384B。陣営の報告と本人の目撃を区別し、観測時機・同期・射線判定はこの計測時点では既存の挙動を保っていた。
- 実集団戦シーンのロード時に足元を読む順序も修正し、キャラクターとモーターで胴のキャッシュを共用するようにした。視認表の実装後、UnityのEditMode 6件とPlayMode 196件が成功。計測した12体・48体の観測と標的選択の定常時割り当ては0回だった。[変更前後の計測](../experiments/2026-12-01_native-3d-observation-profile.md#視認を有向1組1ビットにした後の計測)
- 遭遇観測を同じ48体の密集・分散で区間計測。距離判定は両方1,024組、実射線は1,024本・64本。空間表更新、射線累計、射線ゼロの対照、2回の独立計測を記録した。[観測の内訳](../experiments/2026-12-01_native-3d-observation-profile.md#48体の密集分散と観測の内訳)
- 全組の射線は廃止。雑魚は接触・被弾・指定・味方の報告で知った標的を使い、発射後の弾が壁に当たるかは物理で決める。シスターは候補を絞ってから必要な射線を確認する。壁への連射に応じた位置変更は [#277](https://github.com/cushionA/Cave-Dungeon/issues/277) で扱う。関連PlayMode 525件、全EditMode 2,580件が成功。計測条件と実行IDは[変更後の観測記録](../experiments/2026-12-01_native-3d-observation-profile.md#シスターの候補選択と雑魚の報告に切り替えた後)に記載。

## フェーズ3に引き継ぐこと

- 16対32の同一配置で、本人のHP条件は1行、敵1体の選択と敵32体のカウントは各48行の観測を作った。独立した2人が同時に同じ相手を選ぶと96行になる。行サイズは88 B。[判断ごとの実測](../experiments/2026-12-01_native-3d-observation-profile.md#48体で仲間の判断が作る観測の写し)
- 観測一覧の列挙で生じた判断ごとのメモリ割り当てを解消した。区画をまたぐ集団戦は、敵の被弾と報告時の支持床を通す試験に更新した。最終版は全PlayMode 966件・全EditMode 2,580件成功。
- 次の実装は、周囲を見る戦術で重複する個体データを共有し、各人の候補・射線・受け取った報告を区別する。設計上、共通の判断カーネルを組み替える前に [#271](https://github.com/cushionA/Cave-Dungeon/issues/271) の旧2D AI経路を外す。移行時は上の3条件で標的・行動・発行回数を照合する。観測直前の空間表更新は継続する。

## 当初の引き継ぎ時点

- **完了タスク**:
  - `c3ac379`〜`870f4ee` 3D AIデータの再設計書 [AIDataRefactor3D](../../../designs/systems/AIDataRefactor3D.md) と決定事項
  - `41f238a` フェーズ1: キャラクター空間データの共有表（`Core/Spatial/`）と、固定更新末尾での一括同期。`EncounterObservation3D` は表から読む
  - 担当外の作業は issue に分割済み: #270（位置・コンポーネント読み取りの置き換え）、#271（2D撤去）、#272（集団戦の指揮の層）、#273（判断エンジンの差し替え）、#274（SoAの熱冷分離）、#275（`ActorRef` の世代を uint に）
- **進行中（合意済み・未実装）**: 空間表への追加3点と、表に載せる判断基準の明文化（下記「次セッションでやること」1〜2）
- **未着手（本ブランチの担当範囲）**: フェーズ2〜5（知覚の表、観測の一本化と縮小、戦闘の要約、判断状態とモード判断の分離）

## 引き継ぎ時点の作業一覧

1. **テスト実行**（このセッションではUnityを起動できず未実行。コンパイルも未確認）
   - EditMode: `CharacterSpatialTableTests`（5件）
   - PlayMode: `CharacterSpatialSync3DPlayTests`（4件）、既存の `EncounterObservation3DPlayTests` と `EncounterCombat3D` 系
   - 通ったら `designs/call-paths.json` の `AICore_CharacterSpatial3D` を `runtime_tested` にしてハッシュを記録
2. **空間表への追加（合意済み、行は16Bのまま）**
   - `ActorMotionFlags` に「胴の当たり判定が有効」の1ビットを追加（接近経路が `Body.enabled` を見ている。仲間の消滅中を区別する）
   - `ActorMotion3D.worldSlot` を「シーンの番号」に置き換え、番号から `Scene` と `PhysicsScene` の両方を引けるようにする（観測に残っている `character.gameObject.scene` の読み取りを消す）
   - `ActorBody3D` に高さを足元から計算する関数を追加（高さ = 2 ×（中心の高さ − 足元の高さ）。足元の定義は `CharacterMotor3D.FeetPosition`）
   - 接地点・地面の法線は**表に載せない**（地面に広がる攻撃とワープ着地が本人の値を発動時に読むだけ。`CharacterMotor3D` の接地情報から読む）
3. **判断基準を設計書と #270 に書く**: 表に載せるのは「多数のキャラを並べて読む／Burstジョブが読む／判断に使い同じ時点の値が要る」もの。それ以外は本人のコンポーネント（ハッシュから GameManager 経由で取得）から読む。#270 の機械検出も「ループ内で他キャラのコンポーネントを読む」箇所に絞る。あわせて「固定更新の合間にワープしたら `CharacterSpatialSampler3D.Sample` で1体を書き直す」決まりも書く
4. **フェーズ2（知覚の表）**: 着手前にユーザーへ方針を確認する。提案済みの案は、観測者ごとの見えている相手を一列に詰めた表（見えているか・最後に見た位置・時刻）、`RaycastCommand` でまとめて分割実行、空間表を元にした格子で候補を絞る、観測直前の書き直しを外して既存テストを1ステップ待つ形に直す

## 当初の注意点・見積もり

- 当初は、生成・瞬間移動の直後に観測するテストに合わせて、`EncounterObservation3D.Capture` の直前に全行を書き直していた。
- 胴の中心は `Collider.bounds` ではなく `TransformPoint(controller.center)` で計算している。瞬間移動の直後は `bounds` が1ステップ古いため
- 表の列はキャラの初回登録時に確保する（テストが Dispose を呼ばない場合のネイティブメモリ漏れを避けるため）
- `AIDecisionSystem`（Burst版の判断）は2D専用で、3Dのキャラは対象外（`AIObservationCoordinator` で除外）。#271 で一緒に撤去される見込み
- 3Dの現状の重さは、1キャラあたりのバイト数よりも「見る側ごとの観測の写し（`CompanionTactics3D` が周り全員分を仲間ごとに作る、約85B/体）」と「見えている相手の記録（`HashSet`、1組約40B）」が主因。計画では1キャラ約128Bを全体で1回だけ持ち（毎回の判断で読むのは約90B）、見えている相手は1組2Bになる
- 機能DB（`feature-log.db`）はgitignore対象で、このコンテナでは空だったため記録していない
- lint は1行 `if` の書き方への誤検知（`CS-BRACE-001`）のみ

## 関連ファイル

- `designs/systems/AIDataRefactor3D.md` — 再設計書（5.2 表の一覧、6 更新順、7 フェーズと担当、8 決定事項）
- `Assets/MyAsset/Core/Spatial/CharacterSpatialTable.cs` — 共有の空間表
- `Assets/MyAsset/Runtime/Character/CharacterSpatialSampler3D.cs` — 表への唯一の書き込み処理
- `Assets/MyAsset/Runtime/GameLoop.cs` — 固定更新末尾で `GameManager.SampleCharacterSpatial()` を呼ぶ
- `Assets/MyAsset/Runtime/AI/EncounterObservation3D.cs` — 表から読む観測
- `Assets/MyAsset/Runtime/AI/CompanionTactics3D.cs` — 観測の写しを作っている箇所（フェーズ3の対象）
- `Assets/Tests/EditMode/CharacterSpatialTableTests.cs` / `Assets/Tests/PlayMode/CharacterSpatialSync3DPlayTests.cs`

## 関連リソース

- 関連 issue: #270 #271 #272 #273 #274 #275
- 関連 PR: なし（作成指示なし）
- 旧ブランチ `ccr-eb8ab5fe-y9zu95` にも同じコミットがある
