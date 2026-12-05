# AIデータ構造の再設計とリファクタ計画（3D）

状態: 計画。実装は未着手（2026-12-05 作成）。
対象: 3Dの個体AI・指揮・集団戦が読むデータと、その更新の順序。
関連: [3Dのデータフロー](AIDataFlow3D.md)・[データコンテナ](DataContainer.md)・[元設計の参考コード](../../Architect/参考コード/AIコード/BrainStatus.cs)

この文書は、AIが判断に使うデータを「小さな列の表」に組み直す手順を決める。目的は次の3つ。

- 集団戦の人数で、毎フレームの観測コストが人数の2乗で増えないようにする。
- 将来の判断エンジン（モード変更と指揮だけに使う）が、世界を直接触らずに表を読んで提案を返せるようにする。
- 元設計（BrainStatus）の工夫を戻す。ただし元設計の問題は持ち込まない。

## 1. 決定済みの前提

| 項目 | 決定 |
|---|---|
| 2Dの実行経路 | AIに限らず全部撤去する。範囲が広すぎる部分は前提と残タスクを残してissueに分ける（[#271](https://github.com/cushionA/Cave-Dungeon/issues/271)） |
| 個体の識別子 | `gameObject.GetHashCode()` を `Awake` で1回計算して保持する。今のままでよい |
| 判断エンジンの範囲 | 頻度の低いモード変更と指揮だけ。個々の行動の選択は今の条件分岐（ルール）のまま |
| Jobs | 表をJobで読める形（`NativeArray` の値型の列）にする。Jobスレッドで実行するかは計測で決める |
| 判断の頻度 | 毎フレーム判断しない。表の計算を一定間隔で回してよい |

## 2. 今の構造で困ること

### 2.1 固定更新ごとに全組み合わせの射線を撃っている

`EncounterCombat3D.FixedUpdate` は毎回 `EncounterObservation3D.Capture` を呼ぶ。`Capture` は参加者の全組を回り、敵対する組ごとに `PhysicsScene.Raycast` を1本撃つ。16対32が全員射程内なら、1回の固定更新で約1,024本になる。

[3D観測の計測](../../docs/reports/experiments/2026-12-01_native-3d-observation-profile.md)では、16×32の開けた場面で取得が約0.71ms、味方全員の標的選択が約0.67msだった（Editor、単回測定）。選択は取得済みの目撃を読むだけなのに、取得と同じくらいかかっている。原因は個別に測っていない。候補は、受信者ごとの目撃リストの線形走査、参加者構造体のコピー、タプルの `HashSet` 照会。

### 2.2 3Dの位置がSoAにない

SoAの `CharacterVitals.position` は `Vector2` で、3Dでは `CompanionTactics3D` が観測のたびに `new Vector2(position.x, position.z)` と高さを捨てて書き戻している。高さ・向き・速度・接地面はSoAにない。そのため観測側が毎回 `CharacterController`・`Collider`・`Scene` といった管理オブジェクトを参照して取り直している（`EncounterObservation3D.Participant`）。

### 2.3 大きな構造体

サイズはフィールドの型から見積もった概算。実測（`UnsafeUtility.SizeOf`）は移行の最初に行う。

| 構造体 | 概算 | 中身 | AIが実際に読む部分 |
|---|---:|---|---|
| `CharacterBaseStats`（SoA列） | 約430B | 基礎値・能力値に、`CombatStats` と `MoveParams` を丸ごと内包 | なし（登録・レベルアップ・装備変更時だけ） |
| `CombatStats`（SoA列） | 約290B | 7属性の攻撃・防御（各28B）、ガード（約44B）、状態異常耐性15種（約188B） | 攻撃・防御の合計と弱点だけ |
| `CharacterVitals`（SoA列） | 約52B | 現在値と最大値、2D位置、レベル、回復速度 | 現在値の割合 |
| `AIActorObservation`（観測） | 約80〜90B | 参照・2D位置・2D物理空間・フラグ・各割合・攻防 | 判断ごとに一部 |
| `EncounterObservation3D.Participant` | 約80B | 管理参照（`CharacterController`、`Collider`）と位置 | 位置・陣営・物理空間 |
| `ActorRef` | 16B | `int` ハッシュ + `long` 世代 | 全部（参照なので） |

大きいこと自体より、次の3点が問題になる。

- **値のコピー**: `TryGetVitals` などの `out` や、辞書の `TryGetValue` は構造体全体をコピーする。
- **キャッシュの無駄**: `CombatStats` から攻撃・防御の56Bを読むのに、1体あたり290Bの行をまたぐ。
- **Jobへの複写**: 今のBurst経路は観測を約20本の `NativeArray` へ毎tick複写する。[判断の計測](../../docs/reports/experiments/2026-11-24_ai-terrain-gimmicks.md)では100体で「コピーとスケジュール」が0.335msで、Burst全体の中で最も大きい区間だった。

### 2.4 観測スナップショットの作り方

- `AIObservationContext` はtickごとに十数個の `Dictionary`（キーはタプルや `ActorRef`）を作り直す。
- `NativeWorld.TryGetActor` は照会のたびに `AIActorObservation` を組み立て直す。
- 「誰が自分を狙っているか」の数え上げはO(N)で、全員について行うとO(N²)になる。
- 3Dの観測の実装が3つある（2Dの `AIObservationCoordinator`、`CompanionTactics3D.Capture`、`EncounterObservation3D`）。

### 2.5 モード変更の判断と適用が一体になっている

`ModeController.EvaluateTransitions` は条件が成立するとその場で `SwitchMode` を呼び、`JudgmentLoop.SetCapturedMode` が実行中の行動を即座に取り消す。モードを書き換える経路も複数ある（遷移ルール、手動指定、号令、遭遇の指揮）。モードは配列のインデックスで参照していて、ルールの並べ替えで意味が変わる。最低滞在時間（ヒステリシス）もない。判断エンジンを差し込むには、「提案」と「適用」を分ける必要がある。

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
4. **参照の持ち方を2種類に限る。** tick内は密なインデックス（`ushort`）。tickをまたぐ参照は世代付きの `ActorRef`。生のハッシュは保存しない。考え方は[世代付きIDの表](https://gamedev.net/tutorials/programming/general-and-gameplay-programming/managing-decoupling-part-4-the-id-lookup-table-r3062)と同じ。
5. **組み合わせのデータ（N²）は疎に持つ。** 「見えている相手」は観測者ごとの可変長リストを1本の平らな配列に詰める（CSR形式: 開始位置の配列＋中身の配列）。元設計のルール範囲表と同じ形。
6. **集計は陣営・分隊で1回。** 「敵がどこにいるか」「どこが危ないか」は陣営ごとの表や格子（影響マップ）に1回まとめ、個体はそれを読む（[Mark: Modular Tactical Influence Maps](https://www.gameaipro.com/GameAIPro2/GameAIPro2_Chapter30_Modular_Tactical_Influence_Maps.pdf)）。
7. **層ごとに頻度を変える。** 全体方針（指揮）→分隊→個体の順に、上ほど低頻度で判断する。Killzone 2のボットも、戦略AIが命令を出し、個体は命令の範囲で動く階層構成だった（[Verweij 2007](https://www.guerrilla-games.com/read/a-hierarchically-layered-multiplayer-bot-system-for-a-first-person-shooter)）。
8. **判断エンジンは表を読み、小さな提案を返すだけ。** 世界に書き込まない。適用するかは調停役が決める。

## 5. 新しいテーブル構成

### 5.1 全体の流れ

```mermaid
flowchart LR
    Motor["移動（固定更新）"] --> Pose["姿勢・運動の列"]
    Events["被弾・装備・状態異常"] --> Summary["戦闘要約・記憶の列"]
    Pose --> Perception["視認の表（CSR）"]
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

表はSoA（`SoACharaDataDic`）とは別に持つ `NativeArray` の表で、同じ個体の行を同じスロット番号に置く（理由は「8. 決定事項」）。サイズは1行あたり。

空間の3列（`ActorPose3D`・`ActorMotion3D`・`ActorBody3D`）は**AI専用ではなく、キャラクター空間データの共通の表**として作る。AI以外（戦闘・カメラ・UIなど）の位置やコンポーネントの読み取りは、この表ができた後に [#270](https://github.com/cushionA/Cave-Dungeon/issues/270) で置き換える。そのため、空間の列は固定更新ごとに更新する。

| 層 | 表 | 1行の中身 | サイズ | 書き手 | 頻度 | 主な読み手 |
|---|---|---|---:|---|---|---|
| 識別 | スロット対応 | `ActorRef` → スロット、スロット → `ActorRef` | 8B＋8B | 登録・解除 | イベント | 全部 |
| 空間 | `ActorPose3D` | 足元位置、水平向き | 16B | 空間の同期処理 | 固定更新 | 視認、集計、攻撃、（#270後）全般 |
| 空間 | `ActorMotion3D` | 速度、物理空間スロット、接地状態、接地面ID | 16B | 空間の同期処理 | 固定更新 | 予測、接近経路、（#270後）全般 |
| 空間 | `ActorBody3D` | 胴の中心（ワールド座標）、水平半径 | 16B | 空間の同期処理 | 固定更新 | 視認、攻撃範囲、照準 |
| 状態 | `ActorVitalPercent` | HP・MP・スタミナ・アーマーの割合（各 `byte`） | 4B | AI tick の取得 | AI tick | ルール条件 |
| 状態（冷） | `ActorCombatSummary` | 攻撃合計、防御合計、弱点、攻撃属性、階級、狙われ上限 | 8B | 装備・状態異常・レベルの変更 | イベント | 標的選択、指揮 |
| 知覚 | 視認表（CSR） | 観測者ごとの「見えている相手」のインデックス | 2B×件数 | 視認処理 | AI tick（分割） | 既知の敵、集計 |
| 知覚 | `FactionTargetKnowledge` | 陣営×相手: 最後に見たtick、報告者、最後の位置 | 20B | 視認処理 | AI tick | 標的選択、指揮 |
| 集計 | `ActorAwareness` | 最寄りの敵・味方、近くの敵・味方の数、自分を狙う数、見えている敵の数 | 12B | 集計処理 | AI tick | ルール条件 |
| 記憶 | `ActorMemory` | 最後の攻撃者、最後に攻撃されたtick、ヘイト対象、最後に敵を見たtick | 24B | 被弾・視認 | イベント | ルール条件、指揮 |
| 判断 | `ActorDecisionState` | 現在モードID、保留中のモードID、モード開始tick、次の判断tick、適用元、理由 | 16B | 調停役だけ | 判断時 | ルール、エンジン |
| ルール | ルール表（CSR） | 種類ID×モードID → ルール行の範囲 | 8B＋行 | ルールの構築・編集 | イベント | 判断 |
| 分隊 | `SquadSummary` | 重心、広がり、人数、交戦中の数、平均HP | 20B | 集計処理 | 2〜4Hz | 指揮、エンジン |
| 陣営 | 影響マップ | 水平格子ごとの脅威・味方の存在 | 格子1マス4B | 集計処理 | 2〜4Hz | 指揮、位置取り |

48体（16対32）での目安は、毎tick読む個体の表が1体あたり約90B、全体で約4KB。視認表は最悪でも48×47件×2B ≒ 4.5KB。今の `AIActorObservation`（約80〜90B）と同じ量を、使う列だけに分けて持つ形になる。

### 5.3 型の案

フィールド名は案。管理オブジェクト（`Collider`、`Scene` など）は表に入れず、小さな整数のIDに置き換える。

```csharp
public readonly struct ActorPose3D   { Vector3 feet; float yawRadians; }                          // 16B（実装済み）
public readonly struct ActorMotion3D { Vector3 velocity; byte worldSlot; ActorMotionFlags flags;
                                       ushort groundSurfaceId; }                                // 16B（実装済み）
public readonly struct ActorBody3D   { Vector3 center; float radius; }                          // 16B（実装済み）
public struct ActorVitalPercent{ public byte hp, mp, stamina, armor; }                         // 4B
public struct ActorCombatSummary { public short attack, defense; public Element weak, attackElement;
                                   public byte rank, targetingLimit; }                         // 8B
public struct ActorAwareness   { public ushort nearestEnemy, nearestAlly; public byte nearEnemies,
                                 nearAllies, targetedBy, visibleEnemies; public float nearestEnemySq; } // 12B
public struct ActorDecisionState { public ushort modeId, pendingModeId; public int modeSinceTick,
                                   nextJudgeTick; public byte source, reason; public ushort pad; } // 16B
```

- 胴の中心は座標そのものを持つ。足元からの差分で持つと、足元＋差分で丸め誤差が出るため。足元も胴の中心も `Transform` から求める（`Collider.bounds` は物理の同期前だと瞬間移動の直前の位置を返す）。
- 行に値が書かれたかは `ActorMotionFlags.Sampled` で表す。登録直後や3D以外のキャラクターの行は立たない。
- 物理空間（`PhysicsScene`）は世界の登録表でスロット番号に変える。接地面の `Collider` も同様に登録表のIDに変える。
- 「インデックスなし」は `ushort.MaxValue` で表し、「未取得」と「0件」を区別する。

### 5.4 参照の持ち方

- **tick内**: 密なインデックス（`ushort`）。そのtickの表の中だけで有効。
- **tickをまたぐ**: `ActorRef`。世代を `long` から `uint` にすると16Bから8Bになる。世代は登録ごとに1増える通し番号（`ActorRegistry._nextGeneration`）なので、約43億回の登録まで重複しない。
- **境界での確認**: 記憶の参照（攻撃者・ヘイト）をtick内のインデックスに変えるときに、世代を照合する。今の `AIDecisionResult` の tick・revision の照合はそのまま残す。

### 5.5 視認の表

1. **距離で候補を絞る**: 水平面の格子（セル2〜4m）に全員を入れ、敵対する組で射程内のものだけを候補にする。
2. **観測者を分けて更新する**: 1回のAI tickで更新するのは観測者の一部（例: `(スロット + tick) % 4 == 0`）。見えなくなったことは「最後に見たtick」で判断するので、更新されなかった組は前回の結果を保つ。
3. **射線をまとめて撃つ**: 候補の組を `RaycastCommand` の配列にして [`RaycastCommand.ScheduleBatch`](https://docs.unity.com/en-us/engine/6000.3/script-reference/unityengine/raycastcommand/schedulebatch.md) で一括実行する。キャラクターの体を遮蔽レイヤーから外しておけば、「何にも当たらない＝見える」で判定でき、当たった `Collider` を照合する必要がなくなる。
4. **結果を陣営の表へまとめる**: 見えた組から `FactionTargetKnowledge`（陣営×相手）を更新する。味方の報告はこの表を読むことと同じになり、今の `TryChooseSighting` の線形走査は「陣営の既知の敵（多くて32件）を距離で選ぶ」処理になる。

固定更新を50Hz、AI tickを10Hz、観測者を4分割とすると、16対32の射線は固定更新1回あたり約1,024本から、平均で約1,024 ÷ 5 ÷ 4 ≒ 51本になる（距離で絞る前の上限）。この試算は計測で確かめる。

### 5.6 陣営・分隊の集計

- `ActorAwareness` は全員分を1回の処理で作る。自分を狙う人数は、全員の現在の標的を1回走査して数える（O(N)）。
- 影響マップは水平格子（例: 2mセル、64×64）に陣営ごとの脅威と存在を書く。1層あたり64×64×4B = 16KB。指揮と位置取りが読む。
- `SquadSummary` は分隊ごとに重心・広がり・交戦数・平均HPを持つ。判断エンジンへの主な入力になる。

### 5.7 モードの調停と判断エンジン

モード変更は「提案」と「適用」に分ける。

```csharp
public struct ModeProposal { public ushort modeId; public byte priority; public byte reason; public int validUntilTick; } // 8B

public interface IModeDecider    // ルール版と判断エンジン版を差し替える
{
    bool TryPropose(in ModeDecisionView view, int actorIndex, out ModeProposal proposal);
}

public interface ICommandDecider // 指揮。分隊・陣営の表を読み、号令の提案を返す
{
    void Decide(in SquadDecisionView view, List<CommandProposal> output);
}
```

- `ModeDecisionView` と `SquadDecisionView` は、上の表への読み取り専用の参照だけを持つ。判断エンジンは世界の管理オブジェクトに触れない。
- **調停役**（`ModeArbiter`）だけが `ActorDecisionState` に書く。優先度は「強制 ＞ 手動 ＞ 号令 ＞ 自律（ルールまたはエンジン）」。
- **最低滞在時間**: モードに入ってから一定tickは、自律の提案では切り替えない。
- **適用の時機**: AI tick の境界で適用する。実行中の行動は、取り消せる区間（`AnimationStateData.isCancelable`）に入るまで待つか、優先度が強制なら即座に取り消す。
- モードはルール内の配列位置ではなく、安定したモードIDで参照する。
- 指揮の提案は、今の受付口（`EncounterCombat3D.TryIssue`）を通して号令（`FieldOrder`）になる。号令の受付で `targetingLimit` を使う。

#### モード判断と行動判断の切り離し

判断エンジンは「データをもとに選択肢から1つを選ぶ」ものと想定する。モードの選択はこの形に合うが、今のコードではモード判断が行動判断と同じ流れの中にある（遷移条件が成立するとその場で `SwitchMode` し、実行中の行動を取り消す）。エンジンを入れるには、次のように切り離す。

| | モード判断 | 行動判断 |
|---|---|---|
| 頻度 | 2〜4Hz | AI tick（約10Hz） |
| 方式 | `IModeDecider`（ルール版またはエンジン版） | 今の条件分岐のルール |
| 読むもの | 分隊・陣営の要約、周囲の集計、記憶、判断状態 | 現在モードのルール範囲と、個体の表 |
| 書くもの | 提案だけ（`ModeProposal`） | 行動の結果（`AIDecisionResult`） |
| 状態への反映 | 調停役が `ActorDecisionState` に書く | なし（モードは読むだけ） |

- 行動判断はモードを決めない。`ActorDecisionState.modeId` を読み、そのモードのルール範囲だけを評価する。
- モードの切り替えは、次の行動判断より前の境界で反映する。同じtickの行動判断は、切り替え前と後のどちらかのモードで一貫して評価する。
- 今の遷移ルール（`ModeTransitionRule`）は、捨てずに `IModeDecider` のルール版として移す。エンジン版と切り替えて同じテストを通せる。
- 指揮も同じ形にする。指揮の判断（`ICommandDecider`）は号令を提案するだけで、個体の行動は号令を入力として読む。

## 6. 更新の順序

| 時機 | 処理 | 書く表 |
|---|---|---|
| 固定更新の最後（全員の移動の後） | 空間の同期処理が、登録済みの全キャラクターの姿勢・運動を1回でまとめて書く | `ActorPose3D`、`ActorMotion3D` |
| イベント | 被弾・装備・状態異常・登録 | `ActorMemory`、`ActorCombatSummary`、スロット対応 |
| AI tick（約10Hz） | ①割合の取得 → ②視認（分割、射線を一括実行）→ ③陣営の既知の敵 → ④周囲の集計 → ⑤行動ルールの判断 → ⑥結果の照合と実行 | `ActorVitalPercent`、視認表、`FactionTargetKnowledge`、`ActorAwareness` |
| 2〜4Hz | 分隊の要約と影響マップ → モード・指揮の提案 → 調停と適用 | `SquadSummary`、影響マップ、`ActorDecisionState` |

②の射線を前のtickの終わりに発行し、次のtickの初めに結果を受け取る形にすれば、物理の待ち時間をメインスレッドから外せる。そのぶん結果は1tick古くなるが、すべての値にtickが付くので判断側は古さを判定できる。

空間の列の書き手は、各キャラクターの移動処理ではなく、固定更新の最後に動く1つの同期処理にする。各キャラクターが自分の移動の後に書く形だと、`FixedUpdate` の実行順しだいで、同じ表の中に今回の値と前回の値が混ざるため。同期処理は全員の移動が終わった後に1回だけ走り、表全体に同じ固定更新の番号を付ける。

- `Update`・`LateUpdate` で読む処理（カメラ・UIなど）は、その固定更新の最新の値を読む。
- 次の固定更新の `FixedUpdate` で読む処理（AIなど）は、1回前の固定更新の終わりの値を読む。全員が同じ時点の値になる。
- 観測などが「その時点の位置」を必要とする場合は、同じ書き手に全行の書き直しを頼める（`GameManager.SampleCharacterSpatial`）。書き手は1つのまま、書く時機が増えるだけ。段階1の `EncounterObservation3D` は、既存の挙動（観測した瞬間の位置を使う）を保つためにこれを使う。段階2で、固定更新の最後の値で足りるかを判断する。
- 射線は物理側の位置を使うので、射線を撃つ処理は今までどおり `Physics.SyncTransforms` が要る。

## 7. 移行の手順

各段階は単独でマージでき、既存の観測・遭遇のPlayModeテストを通すことを完了条件に含める。性能は[3D観測の計測](../../docs/reports/experiments/2026-12-01_native-3d-observation-profile.md)と同じ条件で前後を比べる。

| 段階 | 内容 | 完了の条件 |
|---|---|---|
| 0. 2Dの撤去 | 2Dの実行経路を撤去する（[#271](https://github.com/cushionA/Cave-Dungeon/issues/271)。AIの経路は段階3より前に外す） | 3Dの観測・遭遇のテストが通る。構造体サイズの実測値を記録する |
| 1. 空間の列（実装済み、Unityでのテスト実行待ち） | スロット対応、物理空間と接地面の番号付け、`ActorPose3D`・`ActorMotion3D`・`ActorBody3D` を追加（`Core/Spatial/`）。`GameLoop` の固定更新フェーズの最後に `CharacterSpatialSampler3D` が全行を書き、`EncounterObservation3D` の参加者情報が表を読む | 表の位置と `Transform` が一致する。解除時の詰め替えで別個体の行が混ざらない |
| 2. 視認の表 | 距離の格子、観測者の分割、`RaycastCommand` の一括実行、CSRの視認表、`FactionTargetKnowledge`。`SightingsFor`・`CanSee`・`TryChooseSighting` の公開APIは残し、中身を差し替える | 既存の観測テストの結果（目撃元・tick・位置・支持床）が一致する。16×32で取得と選択の時間を比べる |
| 3. 観測スナップショットの縮小 | `AIActorObservation` を列に分け、判断カーネルが列を読む。タプルキーの辞書を密な配列に置き換える。`CompanionTactics3D.Capture` を共通の表に統合し、観測の実装を1つにする | 同期とBurstで、全AIの標的・行動・発行回数が一致する |
| 4. 戦闘要約 | `ActorCombatSummary` をイベントで更新し、AIが `CombatStats` を直接読まないようにする | 装備変更・状態異常の前後で要約と元の値が一致する |
| 5. 判断状態と調停 | `ActorDecisionState`、モードID、`IModeDecider` のルール版、`ModeArbiter`。モードを書き換える経路をすべて調停役経由にする | 遷移ルール・手動・号令・遭遇の指揮が同じ優先度で裁かれる。最低滞在時間と取り消し区間のテスト |
| 6. 分隊・陣営の集計と指揮 | `SquadSummary`、影響マップ、`ICommandDecider` のルール版。`rank`・`targetingLimit` を号令の受付に使う | 敵指揮官の既存の号令の挙動を保つ |
| 7. 判断エンジンの接続 | `IModeDecider`・`ICommandDecider` のエンジン版を追加。同じ入力表を保存して再生し、提案が再現することを確かめる | ルール版と切り替えて同じテストが通る |
| 8. SoAの熱冷分離（任意） | `CharacterVitals` から位置と最大値・回復速度を分ける。`CombatStats` から状態異常耐性（約188B）を別の列へ。`CharacterBaseStats` をSoAの外の冷たい保管へ | 呼び出し箇所が多い（`GetVitals` 約76箇所、`GetCombatStats` 約14箇所）ので、AI以外への影響を見てから判断する |

段階1〜3が性能面の本体で、段階5が判断エンジンを入れるための本体。段階5は段階1〜4と独立に着手できる。

### 担当の分け方

| 範囲 | 担当 |
|---|---|
| 段階1〜5（AIのデータフロー改善: 空間の列、視認の表、観測の統合と縮小、戦闘要約、判断状態とモード判断の切り離し） | このタスク |
| 段階0（2Dの撤去） | [#271](https://github.com/cushionA/Cave-Dungeon/issues/271) |
| AI以外のキャラ情報の読み取りの置き換えと機械検出 | [#270](https://github.com/cushionA/Cave-Dungeon/issues/270) |
| 段階6（分隊・陣営の集計と指揮の層） | [#272](https://github.com/cushionA/Cave-Dungeon/issues/272) |
| 段階7（判断エンジン版の接続） | [#273](https://github.com/cushionA/Cave-Dungeon/issues/273) |
| 段階8（SoAの熱冷分離） | [#274](https://github.com/cushionA/Cave-Dungeon/issues/274) |
| `ActorRef` の世代の `uint` 化 | [#275](https://github.com/cushionA/Cave-Dungeon/issues/275) |

### 依存: キャラ情報の読み取りのデータコンテナ接続

AI以外も含め、キャラクターの位置やコンポーネントを `Transform`・`GetComponent`・管理オブジェクト経由で読む箇所を、表の読み取りに置き換える作業を [#270](https://github.com/cushionA/Cave-Dungeon/issues/270) に分けた。全体の性能にはAIの高速化より大きく効く見込みで、どの読み取りが毎フレームの経路にあるかは要調査。段階1の空間の列はこのissueと共有し、段階1と段階3は #270 の接続を前提にする。

新しい直接読みの追加は、既存のlint（`tools/lint_check.py`）にルールを足し、CIの差分検査で止める（既存の箇所は移行で減らす）。方針の詳細は #270 に書いた。

## 8. 決定事項

2026-12-05 に決めた内容。

1. **AI表の置き場所**: SoAには足さず、AI専用の `NativeArray` の表を別に持つ。Burstの判断がそのまま読めて毎tickの複写がなくなり、外部パッケージ（ODC）のソース生成の仕様に縛られない。登録・解除のとき、SoAとAI表の詰め替えを同じ処理で揃える。
2. **2Dの撤去範囲**: AIに限らず全部撤去する。影響範囲の調査も含めて [#271](https://github.com/cushionA/Cave-Dungeon/issues/271) で進め、範囲が広すぎる部分は前提と残タスクを残して別のissueに分ける。
3. **`ActorRef` の世代**: `uint` にする（8B、[#275](https://github.com/cushionA/Cave-Dungeon/issues/275)）。世代は登録ごとに1増える通し番号なので、約43億回の登録まで重複しない。新しい表は `ActorRef` を型のまま持つので、縮小の前後で表の作り直しは要らない。
4. **判断エンジンの入出力**: エンジンは「データをもとに選択肢から1つを選ぶ」ものと想定し、`ModeProposal` と `CommandProposal` の形で受ける。そのためにモード判断を行動判断から切り離す（5.7）。特定のエンジンには合わせない。使うエンジンは未定で、入力の変換はエンジン側の実装（`IModeDecider`・`ICommandDecider` の中）で行う。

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
