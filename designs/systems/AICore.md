# System: AICore

現行の3D実行経路は [3D AIのデータフロー](AIDataFlow3D.md) を参照する。この文書は共通のルール形式と、`AIBrain` や2Dの知覚を使った初期設計も記録している。
Section: 2 — AI・仲間・連携

## 責務
AIBrainの基盤。3層判定アーキテクチャ（ターゲット切替→行動切替→デフォルト行動）、モードシステム、知覚（センサー）、行動選択のフレームワーク。敵AIと仲間AIの両方がこの基盤上で動作する。

## 依存
- 入力: DataContainer（CharacterVitals, CombatStats, CharacterFlags, DamageScoreEntry[]）、GameManager（イベントハブ）、MagicSystem（魔法実行）、ProjectileSystem（飛翔体発射）
- 出力: ActionSlot実行（移動/攻撃/魔法/ワープ等、全行動を統一構造で実行）

## アーキテクチャ準拠
- `Architect/07_AI判定システム再設計.md` の3層判定、AIConditionType(12種)、AIRule、AIMode に準拠
- `Architect/05_AIシステム.md` のセンサー、モード遷移に準拠

## コンポーネント構成
| コンポーネント | 責務 | MonoBehaviour? |
|--------------|------|---------------|
| AIBrain | 3層判定メインループ（Evaluate） | Yes |
| SensorSystem | 視野・聴覚・近接検知 → CharacterFlags更新 | Yes |
| ModeController | AIMode遷移管理 | No |
| ConditionEvaluator | AICondition配列のAND評価 | No |
| TargetSelector | AITargetSelect + TargetFilter でターゲット選択 | No |
| ActionExecutor | Dictionary\<ActionExecType, ActionBase\>で実行（switch文排除） | No |
| DamageScoreTracker | 累積ダメージスコアの加算・減衰管理 | No |
| DeliberationBuffer | 意図的な判断遅延（難易度調整用） | No |

---

## 統一行動データ: ActionSlot

**旧ActionData（ActState + byte param）は完全廃止。全キャラAI共通のActionSlotに統合。**
攻撃も魔法もワープも移動もガードも、全て同じ構造体で表現する。

```csharp
/// <summary>
/// AIの行動定義。全キャラクター（敵・味方・NPC）共通。
/// 実行パターン（ActionExecType） × パラメータの汎用構造。
/// ターゲットは第1層（targetRules）で確定済み。行動にターゲット上書きはない。
/// ※ 連携アクション（CoopAction）のみ、コンボ段ごとのターゲットをCoopActionManager側で独自管理する。
/// </summary>
[Serializable]
public struct ActionSlot
{
    /// <summary>実行パターン（5分類）</summary>
    public ActionExecType execType;

    /// <summary>
    /// 実行パターン固有の参照ID。
    /// - Attack: AttackMotionDataのインデックス（弱/強/スキル/コンボ段をこれで区別）
    /// - Cast: MagicDefinition ID（攻撃魔法も回復もバフもチャージ攻撃も飛翔体スキルも全て同じ）
    /// - Instant: InstantAction enum値（Dodge, WarpToTarget, WarpBehind, ShootExplosive, PullLever等）
    /// - Sustained: SustainedAction enum値（MoveToTarget, Follow, Retreat, Guard, Patrol, MpRecover等）
    /// - Broadcast: BroadcastAction enum値（DesignateTarget, Rally, Scatter等）
    /// </summary>
    public int paramId;

    /// <summary>
    /// 追加パラメータ。execType × paramId の組み合わせで意味が変わる:
    /// - Attack: （未使用）
    /// - Cast: （未使用、MagicDefinition側にcastTime等がある）
    /// - Instant: WarpBehind→オフセット距離、Dodge→回避方向等
    /// - Sustained: 持続時間（秒）。0 = 無期限（次の行動判定で切り替わるまで持続）
    ///   例: Guard paramValue=5.0 → 5秒ガード後に自動終了
    ///        Follow paramValue=0  → 別の行動ルールが成立するまで追従し続ける
    ///   ※ NPC AIカスタムではプレイヤーがこの値を自由に設定できる
    /// - Broadcast: 効果持続時間（秒）。DesignateTarget→指定維持時間等
    /// </summary>
    public float paramValue;

    /// <summary>エディタ表示用の名前</summary>
    public string displayName;
}
```

### ActionExecType — 実行パターン5分類

```csharp
/// <summary>
/// 行動の実行パターンを5種に分類。
/// ActionExecutorはDictionary<ActionExecType, ActionBase>でハンドラを引く。
/// </summary>
public enum ActionExecType : byte
{
    /// <summary>
    /// 近接攻撃系。AttackMotionData参照、ヒットボックス・motionValue・コンボ管理。
    /// paramIdでAttackMotionDataインデックスを引く。
    /// 弱攻撃/強攻撃/スキル攻撃/コンボ段はparamIdが違うだけ。
    /// </summary>
    Attack,

    /// <summary>
    /// 詠唱→発動→ProjectileSystem。paramIdでMagicDefinition IDを引く。
    /// 攻撃魔法、回復魔法、バフ、デバフ、召喚、チャージ攻撃、武器スキル飛翔体 — 全て同じ。
    /// </summary>
    Cast,

    /// <summary>
    /// アニメ1回再生して完了。ワープ、回避、環境物利用等。
    /// paramIdでInstantAction enum値を引く。
    /// </summary>
    Instant,

    /// <summary>
    /// 開始→毎フレームTick→終了条件で終了。
    /// 移動、ガード、追従、挟撃維持、盾展開、隠密等。
    /// paramIdでSustainedAction enum値を引く。
    /// paramValueで持続時間を指定（0=無期限、次の行動判定で切り替わるまで持続）。
    /// NPCカスタムAIではプレイヤーが持続時間を自由に設定可能。
    /// カウンター用の reactionTrigger は構想段階。
    /// </summary>
    Sustained,

    /// <summary>
    /// 自分は何もしない。他キャラのAI状態を操作。
    /// ターゲット指示、集合、散開、挑発等。
    /// paramIdでBroadcastAction enum値を引く。
    /// </summary>
    Broadcast,
}
```

### paramId用サブ列挙 — Instant / Sustained / Broadcast

```csharp
/// <summary>Instant行動の種別。paramIdにキャストして使用。</summary>
public enum InstantAction : byte
{
    Dodge,              // 回避
    WarpToTarget,       // ターゲット位置にワープ
    WarpBehind,         // ターゲット背後にワープ
    UseItem = 3,        // 旧戦術の読込専用。判定では飛ばす
    BodySlam = 5,       // ノックバック体当たり
    ShootExplosive,     // 爆発物を撃つ
    PullLever,          // レバーを引く
}

/// <summary>Sustained行動の種別。paramIdにキャストして使用。</summary>
public enum SustainedAction : byte
{
    MoveToTarget,       // ターゲットに接近
    Follow,             // 指定ターゲットに追従
    Retreat,            // ターゲットから距離を取る
    Flee,               // 逃走（ターゲットと逆方向に走り続ける。Retreatは距離を取って止まる、Fleeは逃げ続ける）
    Patrol,             // 巡回（paramValueでルートID）
    Guard,              // ガード構え
    Flank,              // 敵をターゲットと挟む位置を維持
    ShieldDeploy,       // 味方の前に盾を展開
    Decoy,              // 囮（DamageScore倍率を上げて引きつける）
    Cover,              // かばう（味方の前に立つ）
    Stealth,            // 隠密
    Orbit,              // ターゲット周辺を周回
    MpRecover,          // シスターがその場でMP回復に専念
    Idle,               // 待機
}

/// <summary>Broadcast行動の種別。paramIdにキャストして使用。</summary>
public enum BroadcastAction : byte
{
    DesignateTarget,    // ターゲット指示
    Rally,              // 集合
    Scatter,            // 散開
    Taunt,              // 挑発（周囲の敵のターゲットを自分に向ける）
    FocusFire,          // 集中攻撃指示
    Disengage,          // 戦闘離脱指示
    ModeSync,           // モード同期（味方全員を同じモードに）
    DefendPoint,        // 地点を守る
    ReleaseOrder,       // 号令を解いて自律行動に戻す
}
```

### 制作用の値型と3Dでの利用状況

[ReactionTrigger](../../Assets/MyAsset/Core/AI/Core/ReactionTrigger.cs) は条件種別・比較方法・閾値・反応行動の番号を持つ。`type-file-identity` に記録した値型であり、現行の [ActionSlot](../../Assets/MyAsset/Core/Actions/ActionSlot.cs) に反応条件の欄はない。[EnemyTypeEntry](../../Assets/MyAsset/Runtime/AI/EnemyTypeEntry.cs) は敵タイプIDとプレハブの組を表す。3Dの [通常敵出現処理](../../Assets/MyAsset/Runtime/AI/OrdinaryEnemySpawner3D.cs) は出現地点ごとにプレハブを直接指定する。

両方とも公開された直列化可能な値型として維持する。リポジトリ内のC#、シーン、アセット、同梱DLLに定義外からの型名参照やスクリプトGUIDの参照は見つからなかった。外部の制作ツールや動的に構成した型名での参照は未確認。型の削除や変更の前に外部の制作データを照合し、型の配置記録も更新する。

Sustained 行動に反応条件を接続する場合の例

- **カウンター攻撃**: Guard中（Sustained） + 被弾条件 → Attack（反撃）
- **カウンターワープ**: Guard中 + 被弾条件 → Instant(WarpBehind)
- **カウンター回避**: Guard中 + NearbyHostileProjectileCount条件 → Instant(Dodge)

---

## ActionBase 基底クラス

```csharp
/// <summary>
/// 全実行パターン共通の基底クラス。
/// ActionExecutorがDictionary<ActionExecType, ActionBase>で保持する。
/// </summary>
public abstract class ActionBase
{
    // === 共通フィールド（ActionSlotのparamId/paramValueとは別に、定義側で持つ） ===

    /// <summary>MP消費量</summary>
    public float mpCost;

    /// <summary>スタミナ消費量</summary>
    public float staminaCost;

    /// <summary>クールダウン時間（秒）</summary>
    public float cooldown;

    // === 共通メソッド ===

    /// <summary>行動完了時に発火するイベント</summary>
    public event Action OnCompleted;

    /// <summary>行動を開始する（OnExecuteをラップ）</summary>
    public void Execute(int selfHash, int targetHash, ActionSlot slot)
    {
        OnExecute(selfHash, targetHash, slot);
    }

    /// <summary>派生クラスで実装する実行処理</summary>
    protected abstract void OnExecute(int selfHash, int targetHash, ActionSlot slot);

    /// <summary>
    /// 行動を中断する。Sustained/Castで使用。
    /// Attack/Instant/Broadcastでは空実装。
    /// </summary>
    public virtual void Cancel() { }

    /// <summary>
    /// 毎フレーム更新。Sustainedで使用。
    /// 他のタイプでは空実装。
    /// </summary>
    public virtual void Tick(float deltaTime) { }

    /// <summary>行動を完了し、OnCompletedイベントを発火する</summary>
    protected void Complete()
    {
        OnCompleted?.Invoke();
    }
}
```

### 派生クラス概要

| クラス | ActionExecType | 主な処理 |
|--------|---------------|---------|
| AttackAction | Attack | AttackMotionData参照、ヒットボックス生成、motionValue適用、コンボ管理 |
| CastAction | Cast | 詠唱時間カウント→発動モーション→ProjectileSystem/MagicSystem呼び出し |
| InstantAction | Instant | アニメーション1回再生、即時効果適用（ワープ座標計算、アイテム効果等） |
| SustainedAction | Sustained | 開始処理→Tickで毎フレーム更新→終了条件判定。reactionTrigger評価は未接続 |
| BroadcastAction | Broadcast | 対象キャラのAI状態を操作（ターゲット上書き、モード変更、集合点設定等） |

---

## AIMode（ActionSlot統合版）

```csharp
/// <summary>
/// AIの1つのモードを定義する。
/// 敵AIも仲間AIも同じ構造。行動はすべてActionSlotで統一。
/// </summary>
[Serializable]
public struct AIMode
{
    public string modeName;

    /// <summary>ターゲット切替ルール（優先度順）</summary>
    public AIRule[] targetRules;

    /// <summary>行動切替ルール（優先度順）</summary>
    public AIRule[] actionRules;

    /// <summary>ターゲット選択方法の配列（targetRulesから参照）</summary>
    public AITargetSelect[] targetSelects;

    /// <summary>行動データの配列（actionRulesから参照）</summary>
    public ActionSlot[] actions;

    /// <summary>行動ルールが全不一致の場合のデフォルト行動</summary>
    public int defaultActionIndex;

    /// <summary>判定間隔 x: ターゲット, y: 行動</summary>
    public Vector2 judgeInterval;
}
```

---

## AIBrain 3層判定ループ

```
Evaluate(nowTime):
  1. SensorSystem.Update() → CharacterFlags の認識ビット更新
  2. ModeController.CheckTransition() → モード遷移チェック
  3. DeliberationBuffer.Tick() → 遅延中なら保留

  4. 第1層: ターゲット切替判定
     currentMode.targetRules[] を優先度順に評価
     → ConditionEvaluator.EvaluateAll(rule.conditions)
     → マッチ: TargetSelector.Select(targetSelects[rule.actionIndex])
     → 不マッチ: 現ターゲット維持

  5. 第2層: 行動切替判定（ターゲット確定状態で）
     currentMode.actionRules[] を優先度順に評価
     → マッチ: actions[rule.actionIndex] を実行
     → 全不マッチ: actions[defaultActionIndex] を実行

  6. 第3層: 行動実行（常に何かする = 棒立ち防止）
     ActionExecutor.Execute(actionSlot, selfHash, targetHash)
```

## ActionExecutor（Dictionary方式、switch文排除）

```csharp
/// <summary>
/// ActionSlotを実際の行動に変換・実行する。
/// Dictionary<ActionExecType, ActionBase>でハンドラを引く。switch文は使わない。
/// 全キャラAI共通。敵もNPCも同じExecutorで動く。
/// Register()メソッドで外部からハンドラを登録する。
/// </summary>
public class ActionExecutor
{
    private readonly Dictionary<ActionExecType, ActionBase> _handlers;

    public ActionExecutor()
    {
        _handlers = new Dictionary<ActionExecType, ActionBase>();
    }

    /// <summary>ActionExecTypeに対応するハンドラを登録する</summary>
    public void Register(ActionExecType execType, ActionBase handler)
    {
        _handlers[execType] = handler;
    }

    public void Execute(ActionSlot slot, int selfHash, int targetHash)
    {
        // ターゲットは第1層で確定済み。行動によるターゲット上書きはない。
        ActionBase handler = _handlers[slot.execType];
        handler.Execute(selfHash, targetHash, slot);
    }

    /// <summary>現在のSustained行動を中断する</summary>
    public void CancelCurrent()
    {
        _handlers[ActionExecType.Sustained].Cancel();
        _handlers[ActionExecType.Cast].Cancel();
    }

    /// <summary>Sustained行動の毎フレーム更新</summary>
    public void Tick(float deltaTime)
    {
        _handlers[ActionExecType.Sustained].Tick(deltaTime);
    }
}
```

---

## AIの行動カタログ（処理パターン別）

### Attack（近接攻撃系）
全ての近接攻撃。弱/強/スキル/コンボ段はparamId（AttackMotionDataインデックス）で区別するだけ。

| paramId例 | 行動 |
|-----------|------|
| 0 | 弱攻撃1段目 |
| 1 | 弱攻撃2段目 |
| 2 | 強攻撃 |
| 3 | スキル攻撃A |
| 4 | ジャンプ攻撃 |

### Cast（詠唱→発動→飛翔体/効果）
paramIdでMagicDefinition IDを引く。攻撃魔法も回復もチャージ攻撃もスキル飛翔体も全て同じ。

| 用途 | paramId参照先 |
|------|-------------|
| 攻撃魔法（ファイアボール等） | MagicDefinition ID |
| 回復魔法（ヒール等） | MagicDefinition ID |
| バフ/デバフ | MagicDefinition ID |
| 召喚 | MagicDefinition ID |
| チャージ攻撃 | MagicDefinition ID |
| 武器スキル飛翔体 | MagicDefinition ID |

### Instant（アニメ1回→即完了）
paramIdでInstantAction enum値を引く。

| InstantAction | 説明 |
|---------------|------|
| Dodge | 回避 |
| WarpToTarget | ターゲット位置にワープ |
| WarpBehind | ターゲット背後にワープ |
| UseItem | 旧データの読込専用。シスターの行動候補に出さず、実行しない |
| ShootExplosive | 爆発物を撃つ |
| PullLever | レバーを引く |
| BodySlam | ノックバック体当たり |

### Sustained（開始→毎フレームTick→終了条件で終了）
paramIdでSustainedAction enum値を引く。

| SustainedAction | 説明 |
|-----------------|------|
| MoveToTarget | ターゲットに接近 |
| Follow | 指定ターゲットに追従 |
| Retreat | ターゲットから距離を取る |
| Flee | 逃走（ターゲットと逆方向に走り続ける。Retreatは距離を取って止まる、Fleeは逃げ続ける） |
| Patrol | 巡回（paramValueでルートID） |
| Guard | ガード構え |
| Flank | 敵をターゲットと挟む位置を維持 |
| ShieldDeploy | 味方の前に盾を展開 |
| Decoy | 囮（DamageScore倍率を上げて引きつける） |
| Cover | かばう（味方の前に立つ） |
| Stealth | 隠密 |
| Orbit | ターゲット周辺を周回 |
| MpRecover | [MP回復専念](CompanionAI_Basic.md#mp回復行動)。予備から現在MPへ移す速度を上げる |
| Idle | 待機 |

**Sustainedのオプション: reactionTrigger**
AICondition[] + ActionSlot でカウンター系を実現。Sustained行動中に条件が成立したら反応行動を差し込む。

| カウンター例 | Sustained行動 | reactionTrigger条件 | 反応ActionSlot |
|-------------|--------------|-------------------|---------------|
| カウンター攻撃 | Guard | 被弾（SelfActState == HitStun等） | Attack(paramId=反撃モーション) |
| カウンターワープ | Guard | 被弾 | Instant(WarpBehind) |
| カウンター回避 | Guard | NearbyHostileProjectileCount | Instant(Dodge) |

### Broadcast（自分は何もしない、他キャラのAI状態を操作）
初期の行動表では `paramId` から `BroadcastAction` を選んだ。下表はIDの意味を示す。3Dで発令できる種類は、発令者の権限と受け手側の実装で決まる。

| BroadcastAction | 説明 |
|-----------------|------|
| DesignateTarget | 担当や交戦相手がまだいない味方に標的を知らせる |
| Rally | 集合（味方に集合点を指定） |
| Scatter | 散開（味方を散らす） |
| Taunt | 挑発（周囲の敵のターゲットを自分に向ける） |
| FocusFire | 交戦中の味方にも、指示した一体を優先するよう求める |
| Disengage | 戦闘離脱指示 |
| ModeSync | モード同期（味方全員を同じモードに切替） |
| DefendPoint | 指定地点を守る |
| ReleaseOrder | 現在の任務を終了し、元の個体設定を再開する |

号令のIDはデータに保存される。既存の0～6を維持し、地点防衛と指示解除を末尾に追加した。各定義の使用者マスクをプレイヤー用の装備候補と実行時の検査で共用する。一回の発令には、実際の発令者に対応する一つのビットと、世代付きの個体参照を渡す。使用者の区分と受け手の陣営は別々に検査する。[号令と権限](../../Assets/MyAsset/Core/AI/Core/FieldOrder.cs)

3Dでは [騎士の入力](../../Assets/MyAsset/Runtime/Input/PlayerCharacterInput3D.FieldOrders.cs) から、[探索中の同行者](../../Assets/MyAsset/Runtime/AI/ExpeditionSummonDeployment3D.FieldOrders.cs) と [遭遇中の部隊](AIDataFlow3D.md#通知号令任務) へ状況に応じて指示を渡す。[3Dの遭遇処理](../../Assets/MyAsset/Runtime/AI/EncounterCombat3D.cs) で地点防衛を指示するには、指定位置とその場所を支える床が必要になる。挑発は敵指揮官に発令権限があるが、この遭遇処理は受け付けない。

[旧2Dの配送処理（fb744102）](https://github.com/cushionA/Cave-Dungeon/blob/fb744102a817901773944ecf940d261e24732a0f/Assets/MyAsset/Runtime/AI/RuntimeFieldOrders.cs) では集合・標的指定・集中攻撃・地点防衛・解除・挑発を受信できた。敵指揮官の挑発は対立陣営のAIに届いた。作者は [旧AI設定](https://github.com/cushionA/Cave-Dungeon/blob/fb744102a817901773944ecf940d261e24732a0f/Assets/MyAsset/Core/ScriptableObjects/AIInfo.cs) の `ActType.FieldOrder` と `ActData.fieldOrder` で行動と号令を指定した。AIの地点防衛では判断時に観測した発令者の位置を持ち場にした。散開・戦闘離脱・モード同期には将来用のIDと発令権限を割り当てていた。

---

## 使用例

### 雑魚敵（ActionSlot統合版）

```
AIMode "通常":
  targetRules:
    [0] DamageScore > 100 → DamageScore降順
    [1] Count(敵) >= 1    → Distance昇順

  actionRules:
    [0] Distance < 3      → actions[0] = ActionSlot(Attack, paramId=0)           ← 弱攻撃
    [1] Distance 3-8      → actions[1] = ActionSlot(Cast, paramId=ファイアボールID) ← 攻撃魔法
    [2] SelfHpRatio < 20  → actions[2] = ActionSlot(Sustained, paramId=Flee)      ← 逃走

  defaultActionIndex: 3  → actions[3] = ActionSlot(Sustained, paramId=Patrol, paramValue=ルート0)
```

### ボス フェーズ切替

```
AIMode[0] "フェーズ1":
  actionRules:
    [0] Distance < 4   → ActionSlot(Attack, paramId=大振りモーション)
    [1] Distance 4-10  → ActionSlot(Cast, paramId=衝撃波ID)
    [2] SelfHpRatio<50 → ActionSlot(Sustained, paramId=Guard)
                          reactionTrigger: [被弾] → ActionSlot(Attack, paramId=カウンター)
  modeTransition: SelfHpRatio < 50 → mode[1]

AIMode[1] "フェーズ2":
  actionRules:
    [0] SelfHpRatio < 30 → ActionSlot(Cast, paramId=回復魔法ID, target=Self)
    [1] Distance < 5     → ActionSlot(Cast, paramId=範囲攻撃ID)
    [2] Distance 5-12    → ActionSlot(Cast, paramId=連続弾ID)
  default: ActionSlot(Sustained, paramId=Retreat, paramValue=8.0)
```

### シスターの仲間AI（プレイヤーカスタム）

```
AIMode[0] "攻撃特化":
  targetRules:
    [0] DamageScore > 100 → DamageScore降順
    [1] Count(敵) >= 1    → Distance昇順
  actionRules:
    [0] Distance < 3      → ActionSlot(Attack, paramId=0)
    [1] Distance 3-8      → ActionSlot(Cast, paramId=ファイアボールID)
  default: ActionSlot(Sustained, paramId=Follow)   ← プレイヤー追従

AIMode[1] "回復支援":
  targetRules:
    [0] HpRatio < 30, 味方 → HpRatio昇順(味方)
  actionRules:
    [0] Distance < 5, SelfMpRatio > 20 → ActionSlot(Cast, paramId=ヒールID)
  default: ActionSlot(Sustained, paramId=Follow)

modeTransitionRules:
  [0] 味方HP30%以下 → mode[1]
  default: mode[0]
```

### カウンター系ボス（reactionTrigger活用）

```
AIMode "カウンター特化":
  actionRules:
    [0] Distance < 5 → ActionSlot(Sustained, paramId=Guard)
                        reactionTrigger:
                          [0] SelfActState == HitStun → ActionSlot(Instant, paramId=WarpBehind)
                          [1] NearbyHostileProjectileCount → ActionSlot(Instant, paramId=Dodge)
    [1] Distance 5-10 → ActionSlot(Cast, paramId=挑発弾ID)
  default: ActionSlot(Sustained, paramId=MoveToTarget)
```

---

## 敵AIと仲間AIの統一

敵AIも仲間AIも同じActionSlot/AIMode/ActionExecutorで動作する。
違いは「誰が設定するか」だけ。

```
敵AI: AIInfo（ScriptableObject）にAIMode配列を定義
  → エディタで設定するだけ。プレイヤーは触れない

仲間AI: CompanionAIConfig にAIMode配列を定義
  → プレイヤーがAIRuleBuilderで編集可能
  → + modeTransitionRules（自動切替条件）
  → + shortcutBindings（手動切替）
```

両者ともAIModeの構造は完全に同じ。ActionSlotの中身もActionExecutorも共通。

---

## 条件評価システム（ConditionEvaluator）
```csharp
bool EvaluateAll(AICondition[] conditions, int selfHash, int targetHash)
{
    foreach (var cond in conditions)
    {
        float value = GetConditionValue(cond, selfHash, targetHash);
        if (!Compare(value, cond.op, cond.operandA, cond.operandB))
            return false;
    }
    return true;
}
```

AIConditionType: None, Count, HpRatio, MpRatio, StaminaRatio, ArmorRatio, Distance, NearbyFaction, DamageScore, EventFired, SelfActState, TargetLineOfSight, NearbyHostileProjectileCount, MpAmount, StaminaAmount

CompareOp(9種): Less, LessEqual, Equal, GreaterEqual, Greater, NotEqual, InRange, HasFlag, HasAny

**装置に関する保存値**

保存済みの即時行動 4 と条件 9 は欠番にし、読み込んでも実行しない。3Dの爆発物は [現行の設定](#3dの爆発物を連動させる) を使う。

## ターゲット選択（TargetSelector）
1. TargetFilter で候補を絞り込み（CharacterFlags のビット演算で高速フィルタ）
2. TargetSortKey で最適な1体を選択（Distance, HpRatio, DamageScore等11種）
3. isDescending で昇順/降順を切替

### 標的と行動の判定間隔

[戦術の編集画面](../../Assets/MyAsset/Runtime/UI/CompanionAISettingsController.Dialogs.cs)では、標的を選び直す間隔（`judgeInterval.x`）と行動を判定する間隔（`judgeInterval.y`）を秒単位で別々に設定する。新規モードの初期値は標的0.4秒、行動0.6秒。どちらを先に入力してももう一方は変わらない。負の値と非有限値はその欄だけ0秒に直し、表示にも反映する。0秒なら判定できるたびに見直す。[編集・保存・再表示の試験](../../Assets/Tests/PlayMode/CompanionAISettings3DPlayTests.cs)

[JudgmentLoop](../../Assets/MyAsset/Core/AI/Core/JudgmentLoop.cs) はMP回復専念中も固定更新ごとに両方の残り時間を減らす。専念中は選択を保留し、終了後の最初の判定で期限が来た方を更新する。両方の期限が来ていれば、同じ観測で先に標的を選び直してから行動を選ぶ。

### 標的とスタンを使うルール

`GameManager` の共通処理では状態効果を進めてからキャラクターを観測する。3Dのシスターは `FixedUpdate` の戦術判断時に直近の状態効果を観測する。その後の共有固定更新で進んだ残り時間は、次回の観測に反映する。`AITargetRelations` が持つ「誰が誰を狙うか」を世代付きでコピーし、同じ観測から被ターゲット数を読める。スタンの残り秒数は `StatusEffectStore` から取得する。観測を作成した後の標的変更と状態効果の解除は、次回の観測に現れる。

- プレイヤーを護衛する仲間は `targetsProtectedPlayer` を指定すると、現在のプレイヤーを狙う敵を候補にできる。別の味方を狙っている敵は、距離や被ターゲット数が同じでも区別できる。
- `stunMustLastBeyondSeconds` に正の秒数を設定すると、その時間を**超えて**スタンが残る候補を選ぶ。0で無効。1秒と設定した場合、残り1秒ちょうどの敵は条件から外れる。ここで指定するのは作者の固定値で、移動や攻撃の発生を含む到達予測は別途必要になる。
- 2つの条件を有効にすると、両方を満たす同じ候補を探す。優先候補がない場合に通常の選定へ進めたいルールは `continueIfEmpty` を使う。`AIInfo` のモードでは、優先条件と従来の距離選択をこの順で組み立てる。仲間AI設定画面からも設定できる。

同期評価とBurstの評価は同じ選定処理を使う。実行側は選択した個体の世代と判定版を照合する。スケジュール後に別の処理が実行者の標的を変更した場合は、その新しい命令を優先して古い判断を破棄する。装置の操作時は、移動した味方・遮蔽物などの物理状態も再確認する。

`AIInfo` の行動トリガー `CoolTimeReady` と `TargetStatusEffect` は変換に未対応。これらを指定した行動はスロットに残り、自動選択と既定行動の候補から外れる。ほかに使える行動がないモードでは、行動を開始しない。

### 旧2Dの攻撃に射線条件を付ける

当時の `AIInfo` で行動の `Require Line Of Sight` を有効にすると、選んだ標的までの射線が通る場合にだけ、その行動を候補にできる。観測を確定するときに同じ物理シーンの相手を照会し、観測者が使用する Ground レイヤーで遮蔽を判定する。同期とBurstは同じ世代付き観測を読み、遮蔽されている場合や観測が取得できない場合は、待機など次に使える行動を選ぶ。[当時のAI設定の変換](https://github.com/cushionA/Cave-Dungeon/blob/6f2fa0be6fb35daf6129f82f7ae3e6a4b6548668/Assets/MyAsset/Core/AI/Core/AIInfoConverter.cs)・[当時の射線の観測](https://github.com/cushionA/Cave-Dungeon/blob/6f2fa0be6fb35daf6129f82f7ae3e6a4b6548668/Assets/MyAsset/Runtime/GameManager.cs)

同じ既定行動を選択するルールがすべて射線を要求する場合は、その行動を既定として実行しない。射線を要求しないルールも同じ行動を選ぶ設定では、指定された既定行動が有効になる。[ルールの変換](../../Assets/MyAsset/Core/AI/Core/AICompiledMode.cs)

### 周囲の敵対飛翔体数で判断する

「周囲の敵対飛翔体数」は、自分の周囲8ユニットの敵対弾を数える。以前の距離条件 `ProjectileNear` は保存値と設定値を読み込める。設定画面では旧条件として無効と表示する。[条件の種類](../../Assets/MyAsset/Core/AI/RuleBuilder/ConditionTypeMetadata.cs)

### 3Dの爆発物を連動させる

通常遠征・暁鐘遠征の初期配置と、シスターに仕掛けを設定する試験の違いは[機能経路の再確認](../CallPathVerification.md)を参照。

`ExplosiveProp3D` の `Linked Props` に、同じシーンの連動先を起爆したい順に設定する。敵の近接や弾では起爆しない。混乱で敵の現在の陣営が変わっても、攻撃者の元の陣営を照合する。騎士や味方の近接または弾が指定コライダーを起爆すると、直接の連動先から順にたどる。分岐が合流したり循環したりしても各爆発物は一度だけ起爆する。無効な爆発物や別シーンの参照は通過しない。それぞれの爆風は設定された球範囲で、最初の攻撃者に対して敵対する個体へ火属性ダメージを与える。 [3D爆発物](../../Assets/MyAsset/Runtime/Combat/ExplosiveProp3D.cs)

遭遇の `Explosive Props` には味方が直撃弾で狙える起点を設定する。敵はここに登録した火薬も狙わない。観測した敵に連鎖のいずれかの爆風が届き、到達できる爆風すべてに味方がいなければ候補になる。発射時にも爆風が及ぶ連動先・敵・味方と、弾が最初に触れる物体が狙った装置かを確認する。 [遭遇の爆発物選択](../../Assets/MyAsset/Runtime/AI/EncounterExplosiveAim3D.cs)

シスターの個別戦術では、即時行動の「爆発物を撃つ」を使う。シーンの `CompanionController3D` に直進の単発弾 `Explosive Shot` と同室の `Explosive Props` を設定すると、戦術画面で選べる。戦術の保存には `ShootExplosive` の番号を使う。観測した敵に爆風が届く爆発物を遭遇AIと同じ基準で探し、そのオブジェクトを狙って撃つ。安全な候補がない場合や弾の消費を払えない場合は、次の行動ルールまたは既定行動を評価する。発射時と着弾時には、選んだ爆発物の世代を照合する。 [シスターの戦術](../../Assets/MyAsset/Runtime/AI/CompanionTactics3D.cs)

独立した試作室では開始時に騎士の位置を知らされる敵射手を配置し、既存の直進弾を使う。敵射手は騎士を狙う。騎士がそのまま留まる場合も、発射後に移動する場合も、起点と連動先の火薬が残る。機能台帳の `use-scene-gimmick` は、この3D爆発物の配置・近接と直撃弾による起爆・味方AIの射撃・同室の連動を受入範囲とする。シスターの確認では同じ試作室の `Explosive chain drill` と `[PLACEHOLDER] Enemy caster` を無効にし、初期状態で無効の `Companion explosive drill` を有効にする。配置済みのシスターが専用の爆発物を撃ち、その爆風が敵に届く。3Dの接触板は個別の作者設計で扱う。 [爆発物の連動試作室](../../Assets/Scenes/ExplosiveChain3DTestScene.unity)

### 3Dのレバー

`Lever3D` は、引くとつないだ爆発物を起爆し、つないだ物体（扉や足場）の有効・無効を切り替える（#327）。同じオブジェクトに付く `NpcInteraction3D` の種類を `Switch` にすると、騎士は調べるボタンで引ける。爆風は引いた個体の攻撃として扱い、その陣営の相手にだけ当たる。

| 設定 | 内容 |
|---|---|
| Operation Point / Operation Reach | AIが立って引く床の上の点と、そこからの水平距離。上下差は0.6mまで |
| Linked Explosives | 引いたときに起爆する爆発物。爆発物の連動も起こる |
| Toggled Objects | 引くたびに有効・無効を切り替える物体 |
| Single Use / Cooldown Seconds | 一度だけ引けるか、次に引けるまでの秒数 |
| Allow Ally AI | 既定はオフ。オンにすると遭遇中の味方AIが起爆レバーを操作できる |

遭遇の `Levers` に置いたレバーは、操作を許可され、号令を受けていない味方が使う。敵は起爆レバーを予約せず、直接操作しても使用回数を消費しない。今すぐ攻撃できる相手がいないとき、陣営が知っている相手が爆風の範囲にいて、同じ陣営の個体（遭遇に参加していない個体を含む）が範囲にいないレバーを選ぶ。1つのレバーには1体だけが向かう。中継点とジャンプリンクを使って上下移動を含む経路で操作地点へ行き、引く直前にも範囲を確かめる。予約したレバーへ向かう間は選び直さない。経路がない、8秒で着かない、着いても引けない場合は通常の行動に戻り、1秒は同じ個体でレバーを探さない。爆発物をつながないレバー（扉だけなど）はAIは使わない。状態は保存せず、エリアシーンを読み直すと初期状態に戻る。 [レバー](../../Assets/MyAsset/Runtime/World/Lever3D.cs)・[遭遇のレバー操作](../../Assets/MyAsset/Runtime/AI/EncounterCombat3D.Levers.cs)・[操作地点への経路](../../Assets/MyAsset/Runtime/AI/EncounterApproachRoutes3D.cs)

シスターは戦術の即時行動「レバーを引く」で使う。シーンの `CompanionController3D` の `Levers` にレバーを置いたシスターだけ、戦術画面の即時行動にこの行動が出る（ほかの行動と同じく、行動の解放の対象）。戦術の保存には `PullLever` の番号を使う。判定で選んだ敵がいずれかのレバーの爆風に入り、シスターの陣営の個体（騎士を含む）が1体も入らない引けるレバーがあれば、最も近いレバーの操作地点へ向かう。`Lever Waypoints` と `Lever Jump Links`（`Lever Ground Layers` の床）で上下移動を含む経路を通る。着いたら同じ条件を確かめて引く。条件を満たすレバーがない場合は次の行動ルールへ進む。経路がない、8秒で着かない、途中で引けなくなった、着いても引けない場合は行動を終え、1秒は同じ行動を選ばない。向かう間は戦術の行動の評価を止め、騎士の集合や集団戦の駆動が始まると向かうのをやめる。シスターでは `Allow Ally AI` を見ず、`Levers` に置いたことを使ってよい合図とする。 [シスターのレバー操作](../../Assets/MyAsset/Runtime/AI/CompanionTactics3D.Levers.cs)・[操作地点への移動](../../Assets/MyAsset/Runtime/AI/CompanionController3D.Levers.cs)


### 3Dの通常敵を区画に配置する

通常探索の敵を出したいシーンに `OrdinaryEnemySpawner3D` を1つ置く。`Spawn Points` の各行に、区画内で一意の固定 `Id`、同じシーン内の立ち位置と向きを持つ `Pose`、敵陣営の `CharacterActor3D` を含む `Prefab`、出現距離の `Activate Range`、再出現方針の `Respawn` を指定する。`Prefab` にはプロジェクト内の敵Prefabを割り当てる。既存の敵をスポーン地点に移す場合は、対応する直接配置を外す。ボス・遭遇・遭遇の増援はそれぞれの管理で配置する。Prefabの `ProximityAttack3D` に遭遇を指定していない場合は、プールから出るときに遠征の騎士を標的に設定する。ほかのPrefabコンポーネントで個体ごとの状態を持つ場合は、有効化と無効化の境界でその状態を初期化する。 [通常敵の配置](../../Assets/MyAsset/Runtime/AI/OrdinaryEnemySpawner3D.cs) [近接範囲の試作AI](../../Assets/MyAsset/Runtime/Combat/ProximityAttack3D.cs)

遠征で利用可能な区画で `Scan Interval` ごとに、騎士から出現地点までの3D距離の二乗を調べる。`Activate Range` 内では `Max Alive` の範囲で一覧の順に出現させる。出現済みの個体は、その距離に `Despawn Multiplier` を掛けた範囲を出たときにプールに返す。再使用時にはSoAに新しい個体世代で登録し、HPなどはPrefabの初期値から始める。区画のアンロード時はプールごと破棄する。加算区画は遠征が利用を開始したときから有効になる。永続シーンでは必要に応じて `Knight` を明示でき、加算区画では永続シーンの騎士を取得する。 [区画の所有と騎士](../../Assets/MyAsset/Runtime/Streaming/LevelStreamingController.cs) [個体の登録解除](../../Assets/MyAsset/Runtime/Character/CharacterActor3D.cs)

既定の `On Rest` は撃破後、同じ遠征の実行中は区画を出入りしても復活せず、保存地点で休息すると生存中の配置も含めて初期配置に戻る。休息後の撃破判定は再配置した個体の世代から始める。この撃破状態は実行中の状態で、セーブを読み直したときは初期配置から始める。`Never` の撃破は `expedition.enemy.defeated.<Id>` をその区画のローカルフラグへ記録する。同じ周回では休息、セーブの再開、区画の再読込後も出現しない。新しい周回を開始すると区画フラグの初期化で再出現する。 [休息を通知するセーブ地点](../../Assets/MyAsset/Runtime/World/ExpeditionSavePoint3D.cs) [周回開始と区画フラグ](SaveSystem.md#次の周回を始める)

### 3D集団戦で障害を迂回する

`EncounterCombat3D` の `Approach Waypoints` に、同じ部屋の床をつなぐ中継点を最大12個設定する。`Approach Ground Layers` には通行を支える床を、`Obstruction Layers` には通行や射線を遮る壁を指定する。通常の接近や集中攻撃では、同じ陣営が目撃した標的へ向けて、射程内の到達可能な地点を選ぶ。中継点と終点の間は個体の幅と床を照会し、通行可能な候補のうち短い経路を使う。攻撃は個体自身の射線が通ってから始める。標的の変化や通路の閉塞があれば次の経路を選び直す。[遭遇の移動](../../Assets/MyAsset/Runtime/AI/EncounterCombat3D.cs)・[接近経路](../../Assets/MyAsset/Runtime/AI/EncounterApproachRoutes3D.cs)

加算区画では、その区画の遭遇試行に参加している永続騎士へ、配置済みの中継点を使って接近できる。騎士は所属シーンを保ち、同じ物理空間にある遭遇区画の床に接地している間だけ区画外シーンからの標的として扱う。接近経路を選ぶときと追従するときに、この条件を確認する。

溝を越えるジャンプには `Approach Jump Links` で、同じシーンの中継点から踏切・着地を一方向で結び、着地先のコライダーを指定する。`Can Use Jump Links` を有効にした戦闘個体は、自分の移動速度とジャンプ設定で届き、上空と着地先が空いている場合に候補として使う。予定した足場に接地してから攻撃位置へ向かう。ジャンプを使えない個体や着地先が塞がっている場合は、通行可能な歩行経路を選ぶ。[ジャンプリンク](../../Assets/MyAsset/Runtime/AI/EncounterJumpLink3D.cs)・[3D移動](../../Assets/MyAsset/Runtime/Character/CharacterMotor3D.cs)

踏切と着地の高さが0.2mを超えて異なる場合は、リンクの `Max Ascent` または `Max Descent` に許容する高低差を設定する。高い足場へのリンクは、個体の跳躍の下降側で着地点に届き、足場の縁と上空を通過できる場合に選べる。既定値は0で、従来のほぼ同じ高さのリンクに使える。 [跳躍軌道の照合](../../Assets/MyAsset/Runtime/AI/EncounterApproachRoutes3D.cs)

離陸後に遭遇が止まったり、個体が遭遇から外れたりした場合は、キャラクターモーターが着地まで駆動を引き継ぐ。空中で障害物に当たるか移動が封じられた場合は、水平方向の誘導を止めて重力を適用する。[空中移動の引き継ぎ](../../Assets/MyAsset/Runtime/Character/CharacterMotor3D.cs)

## 3Dの戦闘・個体AI・指揮

3Dでは観測→判断→行動受付の境界をシスター・敵・召喚で共用する設計とする。攻撃標的・護衛対象・連携相手・配置基準を別々に持ち、通知と号令は共通の配送を使う。現行の接続、技とアニメーションの参照、任務と陣形のデータ、機能DBの受入条件を以下に記録する。 [3Dのデータフロー](AIDataFlow3D.md)

## DamageScoreTracker
- DamageScoreEntry[4-8] per character（SoAコンテナ管理）
- ダメージ受領時: score += actualDamage × 倍率（ヘイト上昇状態なら1.2倍等）
- 毎判定時: score *= decayRate^elapsed（時間減衰）

## DeliberationBuffer（難易度調整）
```
Easy:   12フレーム遅延 + 0-6ランダム → 0.3-0.6秒
Normal: 6フレーム + 0-4ランダム → 0.1-0.33秒
Hard:   2フレーム + 0-2ランダム → 0.03-0.13秒
```

---

## インタフェース
- `GameManager.Events.OnDamageDealt` → DamageScoreTracker がスコア加算
- `GameManager.Events.OnCharacterDeath` → ターゲット消失時のフォールバック
- AIInfo（ScriptableObject）: AIMode[]（ActionSlot[]含む）、モード遷移設定、センサー設定

## 機能分解
| 機能名 | 説明 | テスト種別 | 優先度 |
|--------|------|-----------|--------|
| AICore_ActionBase | ActionBase基底（Execute/Cancel/Tick/Complete）と5派生クラスの実行 | EditMode | High |
| AICore_ActionExecutor | Dictionary\<ActionExecType, ActionBase\>によるswitch文排除のディスパッチ | EditMode | High |
| AICore_AttackExecution | Attack実行パターン（AttackMotionData参照、ヒットボックス、コンボ管理） | EditMode | High |
| AICore_CastExecution | Cast実行パターン（詠唱→発動→ProjectileSystem、Interrupt対応） | EditMode | High |
| AICore_InstantExecution | Instant実行パターン（ワープ、回避、環境物利用） | EditMode | High |
| AICore_SustainedExecution | Sustained実行パターン（開始→Tick→終了条件、reactionTrigger評価） | EditMode | High |
| AICore_BroadcastExecution | Broadcast実行パターン（他キャラAI状態操作） | EditMode | Medium |
| AICore_ConditionEvaluator | AICondition配列のAND評価、CompareOp全演算子 | EditMode | High |
| AICore_TargetSelection | TargetFilter + TargetSortKey によるターゲット選択 | EditMode | High |
| AICore_ThreeLayerJudgment | 3層判定ループ（ターゲット切替→行動切替→デフォルト行動） | EditMode | High |
| AICore_ModeTransition | AIMode間の遷移条件評価・切替 | EditMode | High |
| AICore_DamageScore | 累積ダメージスコアの加算・減衰・最大値取得 | EditMode | Medium |
| AICore_Sensor | 視野角・距離検知、CharacterFlags更新 | PlayMode | Medium |
| AICore_DeliberationBuffer | 難易度別の判断遅延 | EditMode | Medium |
| AICore_CooldownManagement | 行動別・グローバルクールタイム管理 | EditMode | Medium |

## 設計メモ
- **ActionSlotで全行動を統一**。旧ActionData（ActState+param）は完全廃止
- **ActionExecType 5分類**で実行パターンを明確に分離（Attack/Cast/Instant/Sustained/Broadcast）
- **ActionBase基底クラス**で共通フィールド（mpCost, staminaCost, cooldown）と共通メソッド（Execute→OnExecute, Cancel, Tick, Complete+OnCompleted）を定義
- **ActionExecutorはDictionary方式**でswitch文を排除。新しい実行パターン追加時もDictionaryに1行追加するだけ
- 敵AIも仲間AIも同じActionSlot/AIMode/ActionExecutorで動作。違いは「誰が設定するか」だけ
- 攻撃も魔法もワープも移動もガードも同じActionSlot構造体で表現 → AIエディタが一つで済む
- Sustained行動のreactionTriggerでカウンター系を統一的に表現（カウンター攻撃、カウンターワープ、カウンター回避）
- 味方は爆発物とレバーの設定済みの候補を観測し、安全に起動できるときだけ実行する。
- プレイヤーがActionSlotのルールを組める仲間はシスター。召喚魔物は作者が設定した種の行動で戦い、指揮官を経由して騎士の簡易指揮を受ける。
- 07_AI判定システム再設計のActionDataをActionSlotに更新する必要あり
