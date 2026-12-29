# AIデータ構造の再設計とリファクタ計画（3D）

キャラクターの足元・運動・胴は共有の空間表に置く。3DのAIが標的を決めるための射線は、シスターが候補を絞った後に使う。遭遇に参加しただけの相手は、雑魚の既知の標的に加えない。
対象: 3Dの個体AI・指揮・集団戦が読むデータと、その更新の順序。
関連: [3Dのデータフロー](AIDataFlow3D.md)・[データコンテナ](DataContainer.md)

この文書は、AIが判断に使うデータを「小さな列の表」に組み直す手順を決める。目的は次の3つ。

- 集団戦の人数で、毎フレームの観測コストが人数の2乗で増えないようにする。
- 将来の判断エンジン（モード変更と指揮だけに使う）が、世界を直接触らずに表を読んで提案を返せるようにする。
- 元設計（BrainStatus）の工夫を戻す。ただし元設計の問題は持ち込まない。

## 1. 決定済みの前提

| 項目 | 決定 |
|---|---|
| 2Dの実行経路 | AIに限らず全部撤去する。範囲が広すぎる部分は前提と残タスクを残してissueに分ける（[#271](https://github.com/cushionA/Cave-Dungeon/issues/271)） |
| 個体の識別子 | `EntityId` に対応する実行時の整数キーを身体と被弾処理で共有する。登録をまたぐ参照は世代付きの `ActorRef` を使う。[アクターキーの契約](DataContainer.md#アクターキー) |
| 判断エンジンの範囲 | 頻度の低いモード変更と指揮だけ。個々の行動の選択は今の条件分岐（ルール）のまま |
| Jobs | 表をJobで読める形（`NativeArray` の値型の列）にする。Jobスレッドで実行するかは計測で決める |
| 判断の頻度 | 毎フレーム判断しない。表の計算を一定間隔で回してよい |

## 2. 今の構造で困ること

### 2.1 変更前の全組み合わせの射線

変更前の `EncounterObservation3D.Capture` は参加者の全組を回り、射程内の敵対する組ごとに `PhysicsScene.Raycast` を1本撃っていた。16対32が全員射程内にいると、1回の固定更新で1,024本になった。

[3D観測の計測](../../docs/reports/experiments/2026-12-01_native-3d-observation-profile.md)では、16×32の開けた場面で取得が約0.71ms、味方全員の標的選択が約0.67msだった（Editor、単回測定）。この測定時点の実装は、受信者ごとに目撃のリストを走査し、タプルの `HashSet` で直接視認を確認していた。区間内の各処理の時間は分けていない。現在の報告と射線の条件は5.5を参照。

### 2.2 空間表を導入する前の3D位置

当初、SoAの `CharacterVitals.position` は `Vector2` で、3Dでは `CompanionTactics3D` が観測のたびに足元のXZだけを書き戻していた。観測側は高さ・向き・速度・接地面を `CharacterController`・`Collider`・`Scene` から取り直していた。現在は共有空間表から3Dの位置を読み、旧2Dの位置列は #271 で削除した。

### 2.3 大きな構造体

段階8の素体、戦闘値、リソースの型サイズは Unity 6000.6.8f1 の Linux Editor で `UnsafeUtility.SizeOf<T>()` を使って測った。観測行の88 Bは以前に同じ方法で測った値を記録している。 [段階8の測定条件と結果](DataContainer.md#列のサイズ)

| 構造体 | サイズ | 中身 | AIが実際に読む部分 |
|---|---:|---|---|
| `CharacterBaseStats`（素体の値） | 428 B | 基礎値・能力値に `CombatStats` と `MoveParams` を内包 | なし。アクターキーを使って SoA の外で保管 |
| `CombatStats`（戦闘値と耐性のスナップショット） | 292 B | 攻撃・防御・ガード・ノックバックの戦闘値104 Bと、状態異常耐性188 B | 攻撃・防御の合計と弱点は `ActorCombatSummary` から取得 |
| `CharacterVitals`（リソースのスナップショット） | 44 B | 現在値16 B、上限とレベル20 B、スタミナ回復設定8 B | 現在値と上限の列から割合を算出 |
| `AIActorObservation`（観測） | 88B（Unity 6000.6.8f1 Linux Editorで実測） | 参照・2D位置・2D物理空間・フラグ・各割合・攻防 | 判断ごとに一部 |
| `EncounterObservation3D.Participant` | 約80B | 管理参照（`CharacterController`、`Collider`）と位置 | 位置・陣営・物理空間 |
| `ActorRef` | 8B | `int` のアクターキー + `uint` の登録世代 | 全部（参照なので） |

大きいこと自体より、次の3点が問題になる。

- **値のコピー**: `TryGetVitals` などの `out` や、辞書の `TryGetValue` は構造体全体をコピーする。
- **攻防の読み取り**: 段階4より前は、仲間の観測が `CombatStats` から7属性の攻撃・防御を毎回集計していた。段階4では、戦闘値の確定時に作った `ActorCombatSummary` を読む。
- **旧2D AIのJobへの複写**: 旧Burst経路は観測を約20本の `NativeArray` へ毎tick複写していた。[判断の計測](../../docs/reports/experiments/2026-11-24_ai-terrain-gimmicks.md)では100体で「コピーとスケジュール」が0.335msで、Burst全体で最も大きい区間だった。旧Burst経路は2D AIの撤去時に削除した。

段階8（#274）では現在値、上限とレベル、スタミナ回復設定をそれぞれ別の列にした。装備や成長で確定する耐性も戦闘値から分離し、通常のダメージ計算は攻撃・防御・ガード・ノックバックの戦闘値を読む。素体の攻撃値と能力値52 Bを生成列に保ち、428 Bの素体全体は登録・装備変更・成長時に参照する。行の詰め替えでは生成列が一緒に移動し、素体はアクターキーとの対応を維持する。[データコンテナの契約](DataContainer.md) [構造体の計測と回帰テスト](../../Assets/Tests/EditMode/DataContainerSoACoreTests.cs)

### 2.4 観測スナップショットの作り方

- 段階3より前は `AIObservationContext` が観測者ごとに個体の `AIActorObservation` を辞書に格納していた。旧2D AIの `NativeWorld.TryGetActor` も照会のたびに観測行を組み立てていた。
- 全員が自分を狙う相手を個別に数えるとO(N²)になる。観測した標的関係から、標的ごとの人数を集計する。
- 3Dは探索時に `CompanionTactics3D`、遭遇時に `EncounterObservation3D` が観測する。
- 仲間の通常判断では、設定を読み込むときにモードごとの条件と遷移先を調べる。追従や無条件ガードだけなら本人の観測で足りる。標的を保持している場合や、敵の数・標的選択などに周囲が必要な場合は全員を走査する。判断で使う候補に射線を遅延し、テストから全可視個体を列挙するときも同じ視認処理を使う。

### 2.5 モード変更の判断と適用が一体になっている

段階5より前は、`ModeController.EvaluateTransitions` が条件成立時にその場でモードを切り替え、`JudgmentLoop.SetCapturedMode` が実行中の行動を即座に取り消していた。手動指定と探索の号令にも独自の切り替え処理があり、遷移先を配列位置で扱っていた。段階5はこれらの入力を提案に変換し、[共通の調停処理](#57-モードの調停と判断エンジン)で適用する。

## 3. 元設計（BrainStatus）から戻すもの・戻さないもの

| 元の工夫 | 良かった点 | 元設計の問題 | 新設計での扱い |
|---|---|---|---|
| `CharacterBaseInfo.nowPosition`（位置をSoAに置く） | 観測側が `Transform` に触らずに済む | 最大値（ほぼ不変）と現在値（毎フレーム）が同じ構造体。`short` の精度 | 位置は専用の小さな列（16B）に分ける。最大値は冷たい列へ |
| `RecognitionData`（近くの味方・敵の数、最寄りの攻撃距離、ヘイト、攻撃者） | 判断が読む集計を個体ごとに持っていた | 参照が世代なしの `int` ハッシュで、個体の入れ替わり後に別個体を指しうる。各個体が自分で周囲を数えるとO(N²)。値の時刻がない | 集計は1回の処理で全員分を作る。tick内参照は密なインデックス、tickをまたぐ参照は世代付き |
| `CharacterColdLog`（最終判断時刻・現在モード） | 判断のタイミングとモードを個体の状態として持った | 名前は「冷たい」だが毎tick書く値。判断時刻が `float4` の固定4枠 | 「判断状態」の列として、tick単位の整数で持つ |
| `BrainDataForJob`（キャラ種ごとにルールを平らな配列＋範囲で持つ） | 同じ種類のキャラがルールを共有し、Jobで読める | シスター専用の配列が別系統（`_sisIntervalData` など）。1つの構造体が全ルール表を抱える | 「種類ID × モードID → 範囲」の表に統一する。シスターは編集可能な1種類として扱う |
| `SolidData.rank`・`targetingLimit` | 指揮の判断材料（階級、同じ相手を狙う人数の上限） | 今の実装では使われていない | 指揮の判断と攻撃枠の受理で使う |

## 4. 設計の原則

1. **列は「一緒に読むもの」で切る。** 毎tick読む列は1行16〜32Bを目安にする。Unityの[Entitiesのデータ粒度の指針](https://docs.unity3d.com/Packages/com.unity.entities@1.3/manual/systems-data-granularity.html)と[DOTSのデータ設計](https://learn.unity.com/course/dots-best-practices/tutorial/part-2-data-design)も、小さな部品に分けて、処理が読むデータだけをキャッシュに載せることを勧めている。
2. **熱い値と冷たい値を分ける。** 毎フレーム変わる値と、登録・装備変更時だけ変わる値を同じ行に置かない（Fabian『[Data-Oriented Design](https://dataorienteddesign.com/dodbook.pdf)』）。
3. **1つの列の書き手は1つ。** 書き手と更新頻度を表ごとに決め、列全体に「最後に書いたtick」を1つ持たせる。値ごとに時刻を持つのは、記憶（いつ見たか）の列だけにする。F.E.A.R.のAIも、センサーが観測を時刻付きの事実として共通の作業記憶に書き、計画側はそれを読むだけだった（[Orkin 2005](https://www.cs.uky.edu/~sgware/reading/papers/orkin2005agent.pdf)）。
4. **参照の持ち方を2種類に限る。** tick内は密なインデックス（`ushort`）。tickをまたぐ参照はキーと登録世代を持つ `ActorRef` を保持する。[世代付きIDの表](https://gamedev.net/tutorials/programming/general-and-gameplay-programming/managing-decoupling-part-4-the-id-lookup-table-r3062)
5. **誰が、いつ、相手を知ったかを保つ。** シスターの視認、接触、被弾、号令の標的指定から、その時点で使える情報を陣営に伝える。
6. **集計は陣営・分隊で1回。** 「敵がどこにいるか」「どこが危ないか」は陣営ごとの表や格子（影響マップ）に1回まとめ、個体はそれを読む（[Mark: Modular Tactical Influence Maps](https://www.gameaipro.com/GameAIPro2/GameAIPro2_Chapter30_Modular_Tactical_Influence_Maps.pdf)）。
7. **層ごとに頻度を変える。** 全体方針（指揮）→分隊→個体の順に、上ほど低頻度で判断する。Killzone 2のボットも、戦略AIが命令を出し、個体は命令の範囲で動く階層構成だった（[Verweij 2007](https://www.guerrilla-games.com/read/a-hierarchically-layered-multiplayer-bot-system-for-a-first-person-shooter)）。
8. **判断エンジンは表を読み、小さな提案を返すだけ。** 世界に書き込まない。適用するかは調停役が決める。

## 5. 新しいテーブル構成

### 5.1 全体の流れ

```mermaid
flowchart LR
    Motor["移動（固定更新）"] --> Pose["姿勢・運動の列"]
    CombatCommit["戦闘値の確定"] --> Summary["戦闘要約の列"]
    Summary --> Observation["探索と遭遇の戦闘観測"] --> Rules
    Events["被弾・報告"] --> Memory["記憶の列"]
    Pose --> Perception["シスターの候補選択と射線"]
    Events --> Knowledge
    Perception --> Knowledge["陣営の既知の敵"]
    Pose --> Influence["影響マップ"]
    Knowledge --> Awareness["個体の周囲集計"]
    Awareness --> Rules["行動ルール（条件分岐）"]
    Knowledge --> Squad["分隊の要約"]
    Influence --> Squad
    Squad --> Engine["モード・指揮の提案（ルールまたは判断エンジン）"]
    Engine --> Arbiter["調停（優先度・最低滞在・適用時機）"]
    Arbiter --> Decision["判断状態の列"]
    Decision --> Rules
```

### 5.2 表の一覧

段階1で追加する共有データはスロット対応と空間の3列。報告は遭遇単位で持つ。以下は未実装の各段階の候補も含む。サイズは1行あたり。

空間の3列（`ActorPose3D`・`ActorMotion3D`・`ActorBody3D`）は、AIと他のゲーム処理が共用する `NativeArray` に置く。全体で共有する列を増やすのは、次のいずれかを満たすときに限る。

- ひとつの処理が多数のキャラクターの値を並べて読む。
- Burstジョブがその値を読む。
- 複数の判断が同じ時点の値を見て結論を出す必要がある。

HP・MP・攻防・陣営・特性は既存の `GameManager.Data`（`SoACharaDataDic`）を参照する。状態異常・バフによる行動制限や倍率はSoAの `CharacterStatusEffects` から、効果ごとの残り時間・付与者・スタック数は `StatusEffectStore` から読む。本人の動作でだけ必要な値は、世代を照合した上で `GetManaged(hash)` から `CharacterActor3D` のキャッシュ済み `Motor`・`Body` を読む。たとえば接地点と地面の法線は移動処理から発動時に取得する。観測者ごとの視認や陣営が受け取った目撃は、誰がいつ知ったかで値が変わるため、個体の空間表とは別に扱う。

探索時の `CompanionTactics3D.Capture` は、周囲の探索が要る戦術・モード遷移で空間表の行を走査する。足元のXZと胴の中心は同じサンプルから取り、SoA索引を一度引いてフラグ、HP・MP・スタミナ・アーマー、戦闘要約を取得する。自己条件だけを評価するときは本人の行を引く。`GameManagerCore` が持つ `AIActorObservationTable` は取り込んだ値を永続 `NativeList` の3列に保持する。

| 列 | 値 |
|---|---|
| `AIActorIdentity` | 登録世代付きの個体参照、足元のXZ、フラグ、現在HP |
| `AIActorVitals` | リソースの割合、現在MP・スタミナ。HPは条件用の百分率と並び替え用の比率をそれぞれ保持する |
| `AIActorCombat` | 攻撃合計、防御合計、弱点 |

同じ `ActorRef` で値が一致する最新行を複数の観測が参照する。固定時刻が同じでもHP・位置・戦闘要約などの値が変われば新しい行を取得し、既に取得した観測は元の行を読み続ける。観測の更新や破棄で参照を解放し、参照がなくなった行を再利用する。`AIQueryKernel` は候補の絞り込みで識別列を読み、条件判定や並び替えで必要な状態列・攻防列を読む。

`SoACharaDataDic.Add` と `SetCombatStats` は、`CombatStats` と同じ行に `ActorCombatSummary` を確定する。攻撃・防御は `ElementalStatus.Total` の `int` 値を保持し、防御値が0以下の属性を弱点のビットに立てる。装備変更で再計算した値は `SoAEquipmentWorld.CommitActor` から確定するため、変更通知の中でも更新後の要約を読める。状態異常の攻防倍率は命中計算で適用され、要約はSoAに確定した素の戦闘値から得る。遭遇の `EncounterCombatant3D.TrySelectGuardDuration` は自己観測に、SoAを直接読む互換の `TargetSelector` は攻防順の整列と弱点フィルターに同じ要約を使う。

候補の順序、騎士のロックオン、未確認・遮蔽・可視の射線結果、攻撃の予備動作は各観測で持つ。探索の遅延射線は候補ごとに結果を保持する。遭遇は観測直前に参加者の空間表を同期し、報告に取得時の位置と支持床を保持する。

探索戦術の距離判定と候補別の射線は、共有表の胴中心を使う。固定更新では3Dの移動が済んだ後、技と飛翔体を進める前に全行を同期する。登録時、連携・転移の着地時、消滅による胴の有効状態の切替時は対象の1行を同期する。射線の遮蔽は物理空間で確認し、対象本体への接触はコライダー索引から世代付き個体と照合する。 [読み取りの調査と計測](../../docs/reports/experiments/2026-12-06_character-spatial-reads.md)

| 層 | 表 | 1行の中身 | サイズ | 書き手 | 頻度 | 主な読み手 |
|---|---|---|---:|---|---|---|
| 識別 | スロット対応 | `ActorRef` → スロット、スロット → `ActorRef` | 8B＋8B | 登録・解除 | イベント | 全部 |
| 空間 | `ActorPose3D` | 足元位置、水平向き | 16B | 空間の同期処理 | 固定更新 | 視認、集計、射撃、HUD |
| 空間 | `ActorMotion3D` | 速度、シーン番号、接地状態、胴の有効ビットとレイヤー、接地面ID | 16B | 空間の同期処理 | 固定更新 | 予測、接近経路、ロック・射撃の対象判定 |
| 空間 | `ActorBody3D` | 胴の中心（ワールド座標）、水平半径 | 16B | 空間の同期処理 | 固定更新 | 視認、攻撃範囲、照準 |
| 状態 | `ActorVitalPercent` | HP・MP・スタミナ・アーマーの割合（各 `byte`） | 4B | AI tick の取得 | AI tick | ルール条件 |
| 状態（冷） | `ActorCombatSummary` | 攻撃合計、防御合計、弱点 | 12B（実測） | SoAの戦闘値を確定する処理 | 登録・戦闘値の更新時 | 探索戦術、遭遇の反応ガード方針 |
| 知覚 | 遭遇の報告 | 報告者、標的の登録世代、取得時点の位置と支持床 | 報告件数による | 遭遇参加者 | 対象を確認した時 | 号令、標的選択、接近、ガード |
| 知覚 | `FactionTargetKnowledge` | 陣営×相手: 最後に見たtick、報告者、最後の位置 | 20B | 視認処理 | AI tick | 標的選択、指揮 |
| 集計 | `ActorAwareness` | 最寄りの敵・味方、近くの敵・味方の数、自分を狙う数、見えている敵の数 | 12B | 集計処理 | AI tick | ルール条件 |
| 記憶 | `ActorMemory` | 最後の攻撃者、最後に攻撃されたtick、ヘイト対象、最後に敵を見たtick | 24B | 被弾・視認 | イベント | ルール条件、指揮 |
| 判断 | `ActorDecisionState` | 現在モードID、保留中のモードID、モード開始tick、次の判断tick、適用元、理由 | 16B | 調停役だけ | 判断時 | ルール、エンジン |
| ルール | ルール表（CSR） | 種類ID×モードID → ルール行の範囲 | 8B＋行 | ルールの構築・編集 | イベント | 判断 |
| 分隊 | `SquadSummary` | 重心、水平RMS半径、人数、交戦中の数、平均HP割合 | 28B | 集計処理 | 約4Hz | 指揮、エンジン |
| 陣営 | 影響マップ | 水平格子ごとの脅威・味方の存在 | セルの値4B | 集計処理 | 約4Hz | 指揮、位置取り |

48体（16対32）での旧設計上の目安は、毎tick読む個体の表が1体あたり約90B、全体で約4KB。旧方式の全員分の視認ビットは48人で384B（48行×8B）。遭遇では参加者数と実際の報告件数を分け、探索では共有行の作成数と観測者ごとの射線数を測る。

### 5.3 型の案

実装済みの型と今後の型の案を示す。管理オブジェクト（`Collider`、`Scene` など）は表に入れず、小さな整数のIDに置き換える。

```csharp
public readonly struct ActorPose3D   { Vector3 feet; float yawRadians; }                          // 16B（実装済み）
public readonly struct ActorMotion3D { Vector3 velocity; byte sceneSlot; ActorMotionFlags flags;
                                       ushort groundSurfaceId; }                                // 16B（実装済み）
public readonly struct ActorBody3D   { Vector3 center; float radius; }                          // 16B（実装済み）
public struct ActorVitalPercent{ public byte hp, mp, stamina, armor; }                         // 4B
public readonly struct ActorCombatSummary { public readonly int AttackPower, DefensePower;
                                            public readonly Element WeakPoints; }               // 12B（実装済み）
public struct ActorAwareness   { public ushort nearestEnemy, nearestAlly; public byte nearEnemies,
                                 nearAllies, targetedBy, visibleEnemies; public float nearestEnemySq; } // 12B
public struct ActorDecisionState { public ushort modeId, pendingModeId; public int modeSinceTick,
                                   nextJudgeTick; public byte source, reason; public ushort pad; } // 16B
```

- 胴の中心は座標そのものを持つ。足元からの差分で持つと、足元＋差分で丸め誤差が出るため。足元も胴の中心も `Transform` から求める（`Collider.bounds` は物理の同期前だと瞬間移動の直前の位置を返す）。
- 高さが必要なときは `ActorBody3D.HeightFromFeet(pose.feet)` で「2 ×（胴中心のY − 足元のY）」を求める。
- `ActorMotionFlags.Sampled` は有効な3Dの行に立つ。胴の有効ビットは同じ時点の `CharacterController.enabled` を表す。胴を一時無効にしたキャラの位置も引き続き読める。
- シーン番号はロード中のシーンに割り当てる1バイトの番号。遭遇観測はこれを使い、所属する `Scene` で参加者の範囲を、`PhysicsScene` で射線を調べる物理空間を決める。遭遇範囲を省略した観測では、加算ロードした別シーンが同じ物理空間を共有しても相互に目撃しない。通常の遭遇戦では `EncounterCombat3D.CaptureFrame` が参加者を絞って共通の遭遇範囲を渡すため、範囲にはその指定を使い、各参加者の番号から物理空間を引く。接地面の `Collider` は接地面IDで引く。
- 「インデックスなし」は `ushort.MaxValue` で表し、「未取得」と「0件」を区別する。

### 5.4 参照の持ち方

- **tick内**: 密なインデックス（`ushort`）。そのtickの表の中だけで有効。
- **tickをまたぐ**: `ActorRef`。`int` のアクターキーと `uint` の登録世代で8B。世代は同じ `ActorRegistry` 内で登録ごとに1増え、0は無効な参照に使う。約43億回の登録で上限に達した後は、古い世代の参照を再び有効にしないよう、新しい登録をエラーにする。
- **境界での確認**: 記憶の参照（攻撃者・ヘイト）をtick内のインデックスに変えるときに、世代を照合する。今の `AIDecisionResult` の tick・revision の照合はそのまま残す。

### 5.5 遭遇の報告とシスターの視認

遭遇では参加資格と現時点の足元・胴・支持床を確認する。陣営が標的を知るきっかけは、実際の接触、被弾、発令者による標的指定、シスターからの報告。爆発物の試作室では、配置に指定した敵射手へ開始時の騎士の位置を一度伝える。移動に使うのは報告時の位置で、相手が遮蔽の裏を移動しても、次の報告を受けるまでは追跡先を更新しない。個体の登録世代、遭遇範囲、物理空間を照合する。常駐する報告は敵ごとの最新1件にまとめる。

シスターが「見える敵のうちHP割合が最も低い敵」を選ぶ場合、陣営・生存・距離で候補を絞り、HP割合の低い順に遮蔽を調べ、最初に見えた相手を選ぶ。見える人数を知る条件は対象になり得る全員を確認する。自身の状態だけで判断できる行動には射線が要らない。

雑魚は既知の標的への攻撃開始時に、行動可能か、射程や足場などの条件が整っているかを確認する。発射後は弾が通った区間と壁や身体との衝突で命中先を決める。壁に撃ち続けた射手が位置を変える挙動は別件で扱う。[Issue #277](https://github.com/cushionA/Cave-Dungeon/issues/277)

従来の密集48体では1観測あたり1,024本を撃ち、射線だけで403〜426 µsを使っていた。[変更前の計測](../../docs/reports/experiments/2026-12-01_native-3d-observation-profile.md#48体の密集分散と観測の内訳)

### 5.6 陣営・分隊の集計

- `ActorAwareness` は全員分を1回の処理で作る。自分を狙う人数は、全員の現在の標的を1回走査して数える（O(N)）。
- 分隊は遭遇内の陣営と指揮官の `ActorRef` で識別する。戦闘員に `squadCommander` が設定されていれば、同じ陣営・遭遇・物理空間の現行の指揮官を使う。指定が無効なら陣営の既定指揮官に入り、既定指揮官も使えなければ陣営の未配属枠に入る。指揮官本人は自身の分隊に入る。指揮官の `squadCommander` に自身を設定すると、部下が離脱しても単独の分隊を維持する。
- `SquadSummary` は固定更新の同じ遭遇観測を使い、分隊の足元の重心、水平面のRMS半径、人数、交戦人数、個体ごとのHP割合の平均を集計する。交戦人数は、同じ遭遇と物理空間の敵を対象にした攻撃・詠唱を実行中の個体を一度数える。
- 影響マップは陣営全体の疎なXZ格子。自陣の参加者を存在数に、陣営が受けた敵の報告を報告時点の位置で脅威数に加える。2mセルを使い、参加者または報告があるセルだけを保持する。二つのカウントは各 `ushort` で持つ。分隊要約と格子は直近の定期集計で、離脱は次回更新時に反映する。格子は同期的な指揮判断中に読み、発令者や報告者の有効性は現行の観測と号令受付で照合する。

### 5.7 モードの調停と判断エンジン

モード変更は「提案」と「適用」に分ける。

```csharp
public readonly struct ModeProposal
{
    public ushort ModeId { get; }
    public ModeProposalSource Source { get; }
    public byte Reason { get; }
    public int ValidUntilTick { get; }
}

public interface IModeDecider    // ルール版と判断エンジン版を差し替える
{
    bool TryPropose(in ModeDecisionView view, out ModeProposal proposal);
}

public interface ICommandDecider // 指揮。分隊・陣営の表を読み、号令の提案を返す
{
    void Decide(in SquadDecisionView view, List<CommandProposal> output);
}
```

- `ModeDecisionView` と `SquadDecisionView` は、上の表への読み取り専用の参照だけを持つ。判断エンジンは世界の管理オブジェクトに触れない。
- **調停役**（`ModeArbiter`）だけが `ActorDecisionState` に書く。優先度は「強制 ＞ 手動 ＞ 号令 ＞ 自律（ルールまたはエンジン）」。
- 探索戦術の自律判断は0.25秒間隔で行い、現在モードに0.25秒滞在してから自律提案を適用できる。どちらも固定更新のtick数に換算する。手動と号令は毎固定更新で調停する。
- 通常の変更は、行動の `ActionExecution.canCancel` と持続移動の終了を確認してから適用する。強制変更は直ちに行動を取り消せる。
- 保存済みの遷移とショートカットは取り込み時に配列位置から実行用IDへ解決する。戦術内の各モードに `decisionModeId` を保存し、旧データの空欄や重複には一意なIDを割り当てる。プリセットへの参照は引き続き `modeId` を使う。
- 指揮の提案は、今の受付口（`EncounterCombat3D.TryIssue`）を通して号令（`FieldOrder`）になる。号令の受付で `targetingLimit` を使う。

#### モード判断と行動判断の切り離し

段階5では既存の遷移条件をルール版の `IModeDecider` で評価し、その結果を次の行動判断の前に調停する。判断エンジンを接続する段階7でも同じ提案形式を使う。

| | モード判断 | 行動判断 |
|---|---|---|
| 頻度 | 探索では4Hz相当 | 設定ごとの判定間隔 |
| 方式 | `IModeDecider`（ルール版またはエンジン版） | 今の条件分岐のルール |
| 読むもの | 分隊・陣営の要約、周囲の集計、記憶、判断状態 | 現在モードのルール範囲と、個体の表 |
| 書くもの | 提案だけ（`ModeProposal`） | 行動の結果（`AIDecisionResult`） |
| 状態への反映 | 調停役が `ActorDecisionState` に書く | なし（モードは読むだけ） |

- 行動判断は `ActorDecisionState.CurrentModeId` で確定したモードのルール範囲を評価する。
- モードの切り替えは、次の行動判断より前の境界で反映する。同じtickの行動判断は、切り替え前と後のどちらかのモードで一貫して評価する。
- ルール版は最初に成立した `ModeTransitionRule` を使う。提案が保留中の場合も次の自律判断で条件を評価し直す。
- 通常の戦術再設定・ロードは強制で判断状態を再初期化し、保留中の提案を破棄する。同じ `decisionModeId` の実行用IDは戦術を切り替えても再利用する。未割り当てのIDを使い切った時点で、新しい戦術に含まれず、適用中でも保留中でもないIDを再割り当てできる。`ModeController` は割り当て可能数を超える設定を拒否し、取り込み済みのモードとIDを保持する（#283）。適用中の探索 `ModeSync` がある場合は、最新の戦術への差し替えを行動境界まで保留する。
- 探索では、同じモードを指定する新しい号令も行動境界までは判断状態に保留として記録し、適用時に受理を通知する。解除時は現在の持続行動が終了してから、号令前のモードか新しく読み込んだ戦術の先頭モードに戻る。号令の解除を処理するときに有効な手動モードを適用できた場合は、そのモードを解除後も保持する。手動指定が行動境界を待つ間に期限切れになった場合は、号令前のモードへ戻る（#285）。
- 遭遇の `ModeSync` は、指揮官が指定した飛翔体ガード方針を発令時に取り込む。受け手は発令時の登録世代で照合する。集合・集中攻撃・地点防衛などの号令がガード方針の適用を抑えている間は保留を返す。
- 指揮も同じ形にする。指揮の判断（`ICommandDecider`）は号令を提案するだけで、個体の行動は号令を入力として読む。

#### 段階5の検証

[PR #281](https://github.com/cushionA/Cave-Dungeon/pull/281) と統合する前の段階5では、Unity 6000.6.8f1 の全 EditMode 2,432件が成功した（`EditMode.HdvEzb24`）。PlayMode は927件成功、明示指定で1件スキップ、既存の橋の魔術テスト1件が Unity のオフラインライセンス猶予期限切れのログで失敗した（`PlayMode.J843Sj7w`）。同テストは直前の全体実行で成功した（`PlayMode.HhFVo4QR`）。

低HPによる遷移、手動ショートカット、探索・遭遇での号令の保留と解除、設定差し替え時の古い提案の失効が成功した。16対32の本人条件・標的選択・敵の数え上げは、すべての計測サンプルでウォームアップ後のGC割り当てが0回だった。関連の呼び出し経路と検証したソースを記録した。[呼び出し経路](../call-paths.json)

PR #281 の `7f586986` に積み直した統合版 `ca77ca00` を、ライセンス再認証後に Unity 6000.6.8f1 で全件実行した。EditMode は2,437件すべて成功（`EditMode.PsMDRlhT`）。PlayMode は929件成功、明示実行指定の計測1件をスキップ、失敗0件（`PlayMode.f5iu7QTa`）。前回止まった橋の魔術、旧セーブの復元、同一モードへの号令の保留、遭遇では戦術号令の失効後に発令時のガード方針を適用する動作を確認した。16対32の観測計測でも3条件すべてのウォームアップ後のGC割り当てが0回だった。[呼び出し経路](../call-paths.json)

## 6. 更新の順序

| 時機 | 処理 | 書く表 |
|---|---|---|
| 遭遇の観測直前 | 空間の同期処理が参加者の行を更新し、生成や瞬間移動の直後の値を観測に渡す | 参加者の `ActorPose3D`、`ActorMotion3D`、`ActorBody3D` |
| 3Dの移動後、技と飛翔体の前 | 空間の同期処理が、登録済みの全キャラクターの姿勢・運動・胴を1回でまとめて書く | `ActorPose3D`、`ActorMotion3D`、`ActorBody3D` |
| 戦闘値の確定時 | 登録・装備・成長・セーブ復元で、通知前に戦闘値と要約を更新する | `ActorCombatSummary` |
| イベント | 被弾・状態異常・登録 | `ActorMemory`、スロット対応 |
| AI tick（将来案、約10Hz） | ①割合の取得 → ②シスターの候補と必要な射線→ ③陣営の既知の敵 → ④周囲の集計 → ⑤行動ルールの判断 → ⑥結果の照合と実行 | `ActorVitalPercent`、視認表、`FactionTargetKnowledge`、`ActorAwareness` |
| 集団戦の観測後、0.25秒以上の間隔 | 分隊の要約と陣営の影響マップを更新する | `SquadSummary`、影響マップ |
| 開幕集合が保留中の固定更新 | 現行の試行と前衛報告で選択した `ICommandDecider` を評価する。提案は `TryIssue` に渡す | 受理済みの号令 |

空間の列は `CharacterSpatialSampler3D` が書く。通常の全行同期は固定更新につき1回行い、全行更新番号 `Version` を進める。

- 全行同期は、`FixedUpdate` のスクリプトで3Dの移動を終えた後、共有シミュレーションの技と飛翔体を進める前に行う。`SimulationTick` を直接進める場合にも、そのtickで使う空間値を採取する。
- マネージャーの共有シミュレーションを停止した場合や、その `GameObject` を無効にした場合も、`GameLoop` は別の `GameObject` で動く3Dキャラクターの移動後に同期する。キャラクターが無効になった時点で、その登録世代と空間表の行を削除する。
- 次の `FixedUpdate` では、直前の全行同期の値に加え、登録・ワープ・先に行われた遭遇観測で更新された個体の行を読める。全行同期より後に始まる方向指定付きガードは、`GameActionRuntime` で向きを変更した直後に本人の行を同期する。
- 騎士の連携ワープ・遠征の転移・チェックポイントの配置は、共通の `ExpeditionSavePoint3D.PlaceKnight` を通る。移動と胴の有効状態の復元後に `CharacterSpatialSampler3D.Sample` がその1体の行を更新する。遭遇の観測直前にも参加者を同じ処理で更新する。個体の更新では `Version` は進まない。
- 参加者の更新中に新しいシーン番号か支持床IDを取得できなかった場合は、全行を同期してから参加者の読み取りをやり直す。全行同期では登録行数を基準に無効な番号を先に回収し、古い番号を持つ行も書き直す。回収後も番号が不足する場合は警告を出す。
- 遭遇でシスターが射線を確認する場合は、候補を絞ってから `Physics.SyncTransforms` で物理側の位置をそろえる。
- 空間表を読むBurstジョブを追加する際は、行の同期・登録・解除・破棄の前に、読み取りジョブの完了を `JobHandle` で保証する。

## 7. 移行の手順

段階0で試作の2D実行経路と `CharacterVitals.position` を撤去した。距離や地図に使う平面位置は、3Dの足元をワールドXZに投影して得る。 [移行記録](../../docs/reports/migrations/2026-12-06_remove-2d-runtime.md)

各段階は単独でマージでき、既存の観測・遭遇のPlayModeテストを通すことを完了条件に含める。性能は[3D観測の計測](../../docs/reports/experiments/2026-12-01_native-3d-observation-profile.md)と同じ条件で前後を比べる。

| 段階 | 内容 | 完了の条件 |
|---|---|---|
| 0. 2Dの撤去 | 2Dの実行経路を撤去する（[#271](https://github.com/cushionA/Cave-Dungeon/issues/271)。AIの経路は段階3より前に外す） | 3Dの観測・遭遇のテストが通る。構造体サイズの実測値を記録する |
| 1. 空間の列 | スロット対応、シーンと接地面の番号付け、`ActorPose3D`・`ActorMotion3D`・`ActorBody3D` を追加（`Core/Spatial/`）。`GameLoop` の固定更新フェーズの最後に `CharacterSpatialSampler3D` が全行を書き、`EncounterObservation3D` の参加者情報が表を読む | 表の位置と `Transform` が一致する。解除時の詰め替えで別個体の行が混ざらない |
| 2. 報告と射線 | 遭遇は取得時点の報告を使い、シスターは条件と優先順位で絞った相手を確認する | 密集時・分散時とも雑魚の全組照会は0回。シスターの遮蔽時の候補繰り下げ、世代違い、壁に当たった実弾を確認する |
| 3. 観測スナップショットの縮小 | `CompanionTactics3D.Capture` が個体の値を共有列に取り込む。観測者は個体データの行を指し、候補ごとの遅延射線結果を保持する。`AIQueryKernel` は必要な列を読む | 16対32の本人HP条件・最低HPの敵の選択・敵32体のカウントで、共有前と標的・行動・発行回数・射線数が一致する。共有行の作成数、定常時のGC割り当て、同じ固定時刻内の値の変化と観測者ごとの視認を確認する |
| 4. 戦闘要約 | 戦闘値を確定する処理で `ActorCombatSummary` を作り、探索戦術と遭遇の反応ガード方針の観測に使う | 装備変更の通知内と状態異常の前後で要約と元の値が一致する。同じ固定時刻で再取得した観測に更新が反映され、取得済みの観測は値を保持する |
| 5. 判断状態と調停 | `ActorDecisionState`、モードID、`IModeDecider` のルール版、`ModeArbiter`。モードを書き換える経路をすべて調停役経由にする | 遷移ルール・手動・号令・遭遇の指揮が同じ優先度で裁かれる。最低滞在時間と取り消し区間のテスト |
| 6. 分隊・陣営の集計と指揮 | `SquadSummary`、影響マップ、`ICommandDecider` のルール版。`rank`・`targetingLimit` を号令の受付に使う | 敵指揮官の既存の号令の挙動を保つ |
| 7. 判断エンジンの接続 | `IModeDecider`・`ICommandDecider` のエンジン版を追加。同じ入力表を保存して再生し、提案が再現することを確かめる | ルール版と切り替えて同じテストが通る |
| 8. SoAの熱冷分離（任意） | `CharacterVitals` から位置と最大値・回復速度を分ける。`CombatStats` から状態異常耐性（約188B）を別の列へ。`CharacterBaseStats` をSoAの外の冷たい保管へ | 呼び出し箇所が多い（`GetVitals` 約76箇所、`GetCombatStats` 約14箇所）ので、AI以外への影響を見てから判断する |

段階1〜3が性能面の本体で、段階5が判断エンジンを入れるための本体。段階5は段階1〜4と独立に着手できる。

探索戦術の観測値を同時刻に使い回すキャッシュの試作では、16対32の比較で判断時間が短縮しなかったため、旧実装は判断ごとに個体の値を取り込む方式に戻した。段階3の実装では、旧2D AI経路の撤去後に共有列を追加し、観測同士で同じ値の行を共有する。 [同条件の比較](../../docs/reports/experiments/2026-12-01_native-3d-observation-profile.md#同条件での共有ありなしの比較) · [#271](https://github.com/cushionA/Cave-Dungeon/issues/271)

Unity 6000.6.8f1の16対32の同一配置で、移行前 `PlayMode.shgPZ9Be` と移行後 `PlayMode.SynpzNVT` の各3件を比較した。移行後は2人それぞれの標的・行動・発行回数・射線数が移行前の結果と一致し、暖機後の判定でGC割り当てはなかった。

| 条件 | 標的と行動 | 発行・射線（1人あたり） | 2人で作った共有行 | 暖機後の1判断（移行前 → 後） |
|---|---|---|---:|---:|
| 本人のHPが正 | 標的なしで待機 | 発行1回、射線0本 | 2 | 3.43 → 3.54 µs |
| 最低HPの敵を選択 | Enemy 0へ移動 | 発行1回、射線1本 | 48 | 58.60 → 54.37 µs |
| 見える敵が32体 | 標的なしで追従 | 発行1回、射線32本 | 48 | 98.63 → 104.47 µs |

共有3列の実測は80 B/行。2人が同じ敵を選ぶケースでは、個体データが96行分（7,680 B）から48行分（3,840 B）になった。候補一覧、射線結果、添字と参照管理の領域はこの値に含まない。判定時間はいずれも32判断を1組として計測した12組の中央値を32で割った値で、Editorの別実行間の比較。 [計測テスト](../../Assets/Tests/PlayMode/CompanionController3DPlayTests.cs)

全EditMode 2,423件（`EditMode.88aoj8FT`）、全PlayMode 924件（`PlayMode.HankMF59`）が成功した。通常実行でスキップされた明示指定の計測1件も個別実行 `PlayMode.FRnC0azy` で成功した。

### 段階4の戦闘要約

コンパイル済みの `Game.Core` で `sizeof(ActorCombatSummary)` は12 Bだった。Unity 6000.6.8f1の関連EditMode 76件（`EditMode.9pF64l3A`）で、装備の着脱通知時の値、同一固定時刻での再観測、取得済みの値の保持、SoAの詰め替えを伴うハッシュ再利用、状態異常の付与・解除・期限切れを確認した。

検証用コピーで要約の書き込みだけを外すと、装備通知のテストは期待値40,017に対して更新前の17を読み、失敗した（`EditMode.JszZ8VP0`）。

騎士のVIT・MND配分前後とディスクからの成長復元後に取得したAI観測で、攻撃・防御合計が確定済みの戦闘値と一致し、防御値が0以下の属性が弱点に反映されることを確認した。配分で防御合計は23から108になり、初期スロットの読み込みで23、成長済みスロットのディスク復元で108に戻った。Unity 6000.6.8f1の関連PlayMode 9件が成功した（`PlayMode.Zr2tSDEZ`）。[成長と復元の検証](../../Assets/Tests/PlayMode/PlayerProgression3DPlayTests.cs#L227)

同じCloudホストのUnity 6000.6.8f1で、`1ccfd6b4` の `PlayMode.jjTxXABW` と段階4の `PlayMode.yvOWnBx9` を比較した。16対32の3条件で、標的・行動・発行回数・射線数・共有行数が一致し、両実行で暖機後のGC割り当ては0だった。

| 条件 | 標的と行動 | 発行・射線（1人あたり） | 2人で作った共有行 | 暖機後の1判断 | 固定時刻更新後の1判断 |
|---|---|---:|---:|---:|---:|
| 本人のHPが正 | 標的なしで待機 | 1回・0本 | 2 | 4.64 → 2.93 µs | 16.30 → 12.30 µs |
| 最低HPの敵を選択 | Enemy 0へ移動 | 1回・1本 | 48 | 89.25 → 56.18 µs | 72.90 → 71.75 µs |
| 見える敵が32体 | 標的なしで追従 | 1回・32本 | 48 | 99.41 → 102.78 µs | 117.10 → 114.65 µs |

共有観測は80 B/行。追加したSoAの戦闘要約は48体分で576 B。暖機後の値は32判断を1組として計測した12組の中央値を32で割った値。固定時刻更新後の値は12判断の中央値。どちらも別のEditor実行で測った値。[計測テスト](../../Assets/Tests/PlayMode/CompanionController3DPlayTests.cs)

全EditModeは2,427件成功（`EditMode.oDHI5dg7`）。全PlayModeは923件成功、遠征の `AuthoredTravelPoint_OnlyAnExpeditionOwnedPassageCanOpenAndRecordAVisit` が1件失敗、明示指定の1件がスキップされた（`PlayMode.dXnrNxDY`）。同じPlayMode実行で探索戦術24件、遭遇戦闘78件、集団戦シーン14件が成功した。明示指定の計測は個別実行で成功した（`PlayMode.yvOWnBx9`）。

元の作業ツリーで対象を絞った再実行でも、遠征テストは移動後のメニュー閉鎖を確認する箇所で失敗した（`PlayMode.yvOWnBx9`）。同じ検証用コピーで実行した遠征テストは、起点 `1ccfd6b4`（`PlayMode.jjTxXABW`）と段階4（`PlayMode.1QzGlF5H`）の両方で成功した。

### 担当の分け方

| 範囲 | 担当 |
|---|---|
| 段階1〜5（AIのデータフロー改善: 空間の列、遭遇の報告、観測の統合と縮小、戦闘要約、判断状態とモード判断の切り離し） | このタスク |
| 段階0（2Dの撤去） | [#271](https://github.com/cushionA/Cave-Dungeon/issues/271) |
| AI以外のキャラ情報の読み取りの置き換えと機械検出 | [#270](https://github.com/cushionA/Cave-Dungeon/issues/270) |
| 段階6（分隊・陣営の集計と指揮の層） | [#272](https://github.com/cushionA/Cave-Dungeon/issues/272) |
| 段階7（判断エンジン版の接続） | [#273](https://github.com/cushionA/Cave-Dungeon/issues/273) |
| 段階8（SoAの熱冷分離） | [#274](https://github.com/cushionA/Cave-Dungeon/issues/274) |
| `ActorRef` の世代の `uint` 化 | [#275](https://github.com/cushionA/Cave-Dungeon/issues/275) |

### 段階6の集計と号令

開幕集合のルールは、指定された指揮官の現行世代と試行、敵側の既存号令、指定された前衛からの報告を確認して提案する。報告待ちは集計周期から切り離し、次の固定更新で判定する。提案を受けた `EncounterCombat3D.TryIssue` が発令の可否を決め、受理後にその指揮官を集合位置の起点にする。分隊の割当は集計用で、現行の号令の発令権限と陣営への配送は既存の受付に従う。

集中攻撃とターゲット指示では、指定標的の `CharacterInfo.targetingLimit` を受付で使う。既存アセットの0は無制限。正の上限では胴の当たり判定が有効な個体から階級順に選び、同階級は配置優先度、次いでアクターキーの昇順に従う。集中攻撃の担当が離脱すると、残っている担当を維持し、次の固定更新で同じ号令の空き枠を補充する。前の登録世代の応答は新しい世代へ引き継がない。担当外の前衛・予備位置は維持し、前衛が空けば通常の補充を行う。ターゲット指示の再発令では有効な割当を現在の上限まで引き継ぎ、上限が縮んだ場合は優先順で超過分を解除する。別の標的への既存割当は引き継ぐ。攻撃実行枠は `MissionAttackSlots3D` が従来どおり扱う。

16対32・各陣営2分隊の合成入力で、1m・2m・4mセルを比較した。陣営あたりの使用セル数は48・27・10で、全6条件の暖機後のGC割り当ては0 Bだった。2回の実行で、選択した2mセル・設定4Hzは実効3.85Hz、1集計7.13〜10.43 µs、固定更新1回あたり0.55〜0.80 µsだった。設定2Hzでは1集計7.16〜14.81 µs、固定更新1回あたり0.29〜0.59 µs。固定更新間隔20ms、512回暖機、8,192回計測。Unityの管理アセンブリと.NET 8.0.33を用いた合成入力の計測で、ゲーム全体の固定更新や物理の時間は計測範囲外。 [計測テスト](../../Assets/Tests/EditMode/EncounterCommandSummary3DTests.cs)

2mセルでは1mより使用するセルが少なく、4mで一つのセルに入る近接個体をより細かく区別できる。4Hz設定では追加の集計時間が固定更新1回あたり1 µs未満で、2Hz設定より短い間隔で戦況を更新できたため初期値にした。

Unity 6000.6.8f1の参照で5アセンブリのRoslynコンパイルに成功した。PR #288のレビュー対応後に、集計・指揮・行動実行のアサーション36件がEditor外で成功した。CloudのUnityライセンスが使用できず、実シーン、号令、全件のUnityテストは起動前に停止した。 [呼び出し経路](../call-paths.json)

### 段階7の決定表と再生（#273）

既定では段階5・6のルールを使う。再現や調整が必要な個体・遭遇ごとに [Inspector](DecisionAuthoring.md) の `Use Decision Table` を有効にする。シスターの `CompanionController3D` は自律モードの変更、`EncounterCombat3D` は敵の開幕集合だけが対象。行動選択、ターゲット、手動指定や号令の優先順位は5.7の経路を共有する。

| 選択した判断 | 実行する場所と間隔 | 固定する値と提案 |
|---|---|---|
| `DecisionTableModeDecider` | シミュレーションのメインスレッド。自律判断が許可されたときに0.25秒間隔 | `ModeDecisionView` から観測tick、試行、設定の世代、本人・標的の登録世代、現在のモードID、遷移先ID、条件の観測値と既知・不明を取り込む。遅延射線の照会もここで完了する。先頭一致の行だけを使い、欠番や現在モードへの遷移なら提案しない。採用は `ModeArbiter` が決める。 |
| `DecisionTableCommandDecider` | 同じスレッドで集合待ちの固定更新ごと | `SquadDecisionView` から観測tick、試行、指揮官と前衛の登録世代、集合待ち、報告の有無、分隊人数を取り込む。陣営格子への参照は残さない。`Minimum Rally Members` は0で従来の条件。正なら直近の定期集計でその人数が揃うまで待つ。発令は `EncounterCombat3D.TryIssue` を通る。 |

`SaveLastModeInput()` は取り込み済みの条件と行を複製し、`LastCommandInput` は値で返す。どちらも `TryReplay` によって世界の再読込や乱数なしに提案を再現できる。保持するのは調整用のメモリ上の記録で、遠征のセーブ形式は変えない。再生で再現するのは判断時の候補まで。時間切れや、調停を経た実際の採否は別に判定する。

時間上限はモード1 ms、号令0.25 ms。値の取り込みから提案の生成までを測り、時間を過ぎて戻った提案は捨てる。モードは各行・条件の取り込み前にも確認する。実行中の物理照会の強制中断はしない。前回の有効な提案だけを次の判断周期まで保持し、再使用で有効期限を延長しない。集団戦ではシスターの固定更新で時計を進め、怯み、号令、連携詠唱で判断を休んだ間も期限を数える。試行、設定、本人・対象の登録世代、現在のモードが変わった場合は引き継がない。開幕集合は報告や人数条件を失った場合、他の号令を受理済みの場合も取り消す。

集合のPlayMode試験では試験対象の決定表だけ時計を差し替える。時刻を固定して前衛の報告と登録世代による判断を調べる。時間切れの試験では初めて有効な報告が届く判断中に時計を進め、再生では集合を提案できても実際の号令が出ないことを確認する。待機中の受領記録が想定と違う場合は、期限超過の有無、決定表の入力、各個体の登録世代、全受領記録を記載する。

[集合号令の再確認（#552）](https://github.com/cushionA/Cave-Dungeon/issues/552)では、Linux と Unity 6000.7.0f1 で `GroupBattle3DScenePlayTests` を単独（`28c97351`）と全件回帰（`95ad485e`、main の `f59511be` と同じツリー）で実行し、どちらも18件すべて成功した。現世代の前衛の報告で集合する試験と、判断が期限を超えると集合しない試験の両方が通った。元の失敗時には判断にかかった時間の記録がなく、時間切れだったかは特定できていない。

#### 計測と再現の確認

Linux の AMD EPYC 9V74、Unity 6000.7.0f1、EditMode で各512回暖機後に4,096回ずつ実測。モードは取得済みの本人HPに対する4行目が一致する条件、号令は報告済みの3人分隊。物理照会、移動、アニメーション、Inspectorでの複製は計測外。各条件で提案4,096回、暖機後の計測区間での管理ヒープの割り当ては0 Bだった。

| 1判断あたり | 中央値 | 95パーセンタイル | 最大 |
|---|---:|---:|---:|
| ルールのモード | 0.60 µs | 0.60 µs | 32.60 µs |
| 決定表のモード | 1.40 µs | 1.50 µs | 28.70 µs |
| ルールの号令 | 0.10 µs | 0.10 µs | 24.20 µs |
| 決定表の号令 | 0.20 µs | 0.20 µs | 0.20 µs |

決定表は追跡用に後続の行まで固定するため、既定のルールより時間がかかる。20 msの固定更新での両者の合計時間枠を6.25%とし、今回測定した範囲より複雑な遷移条件や射線照会に余裕を残す。タイムアウトは時刻を置換して再現する。[入力固定・遅延・計測のテスト](../../Assets/Tests/EditMode/DecisionTableTests.cs)、[モード変更と手動優先](../../Assets/Tests/PlayMode/CompanionController3DPlayTests.cs)、[現行の前衛報告と集合](../../Assets/Tests/PlayMode/GroupBattle3DScenePlayTests.cs)

### 依存: キャラ情報の読み取りのデータコンテナ接続

`CS-DATA-001` はループ内で他キャラからコンポーネントの値を読む式を警告する。PRのCIでは `origin/main...HEAD` に追加された検出だけを失敗にする。書き手とワープ着地の物理境界は、理由付きでルール定義に登録する。 [読み取りの調査と計測](../../docs/reports/experiments/2026-12-06_character-spatial-reads.md) [#270](https://github.com/cushionA/Cave-Dungeon/issues/270)

## 8. 決定事項

2026-12-05 に決めた内容。

1. **共有表と既存のSoA**。段階1の空間表は `NativeArray` で持ち、登録・解除をSoAと同じ経路で扱う。以後の列の採用は5.2の条件で決める。特定の戦術やアクションだけが使う属性は既存の格納先を参照できる。
2. **2Dの撤去範囲**: AIに限らず全部撤去する。影響範囲の調査も含めて [#271](https://github.com/cushionA/Cave-Dungeon/issues/271) で進め、範囲が広すぎる部分は前提と残タスクを残して別のissueに分ける。
3. **`ActorRef` の世代**: `uint` にする（8B、[#275](https://github.com/cushionA/Cave-Dungeon/issues/275)）。世代は登録ごとに1増える通し番号なので、約43億回の登録まで重複しない。新しい表は `ActorRef` を型のまま持つので、縮小の前後で表の作り直しは要らない。
4. **判断エンジンの入出力**は `ModeProposal` と `CommandProposal` の形で受ける。モード判断と行動判断を分け（5.7）、入力の変換はエンジンの実装（`IModeDecider`・`ICommandDecider` の中）で行う。段階7ではルールに加えて同期の決定表を選べる。

## 9. 参考資料

データ指向の設計:
- Mike Acton, [Data-Oriented Design and C++](https://isocpp.org/blog/2015/01/cppcon-2014-data-oriented-design-and-c-mike-acton)（CppCon 2014）
- Richard Fabian, [Data-Oriented Design](https://dataorienteddesign.com/dodbook.pdf)（熱いデータと冷たいデータの分離、存在に基づく処理）
- Unity, [Entities: systems data granularity](https://docs.unity3d.com/Packages/com.unity.entities@1.3/manual/systems-data-granularity.html)・[DOTS Best Practices: Data design](https://learn.unity.com/course/dots-best-practices/tutorial/part-2-data-design)
- Niklas Gray, [Managing Decoupling Part 4 – The ID Lookup Table](https://gamedev.net/tutorials/programming/general-and-gameplay-programming/managing-decoupling-part-4-the-id-lookup-table-r3062)（世代付きIDと詰めた配列）

Unityの機能:
- [RaycastCommand.ScheduleBatch](https://docs.unity.com/en-us/engine/6000.3/script-reference/unityengine/raycastcommand/schedulebatch.md)（射線の一括実行。オーバーロードは版で違うので、6000.6のページで確認する）

ゲームAI:
- Jeff Orkin, [Agent Architecture Considerations for Real-Time Planning in Games](https://www.cs.uky.edu/~sgware/reading/papers/orkin2005agent.pdf)（2005）と [Three States and a Plan: The A.I. of F.E.A.R.](https://pages.cs.wisc.edu/~dyer/cs540/handouts/gdc2006_orkin_jeff_fear.pdf)（GDC 2006）。センサーが作業記憶に事実を書き、判断はそれを読む
- Dave Mark, [Modular Tactical Influence Maps](https://www.gameaipro.com/GameAIPro2/GameAIPro2_Chapter30_Modular_Tactical_Influence_Maps.pdf)（Game AI Pro 2, 第30章）
- Tim Verweij, [A Hierarchically-Layered Multiplayer Bot System for a First-Person Shooter](https://www.guerrilla-games.com/read/a-hierarchically-layered-multiplayer-bot-system-for-a-first-person-shooter)（Killzone 2のボット。戦略・分隊・個体の階層）
- Straatman & Beij, [Killzone's AI: Dynamic Procedural Tactics](https://www.guerrilla-games.com/media/News/Files/gdce05_killzone_ai.pdf)（GDC Europe 2005。位置評価と戦術）
- Game AI Pro（[全章無料](https://www.gameaipro.com/)）第1巻 第9章 "An Introduction to Utility Theory"（モード選択に効用値を使う場合の入門）
