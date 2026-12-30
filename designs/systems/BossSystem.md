# System: BossSystem
Section: 3 — 世界の広がり

3Dでは、ボスの行動が戦況に応じて変わる仕組みを [BossControllerLogic](../../Assets/MyAsset/Core/AI/Boss/BossControllerLogic.cs) で引き継ぐ。配置は [3D遭遇での設定](#3d遭遇での設定)、動作例は [番人のフェーズ遷移と撃破](../../Assets/Tests/PlayMode/BossArena3DScenePlayTests.cs) を参照。下の初期案にある `Collider2D` の封鎖例は旧試作用。

## 責務
ボス戦の制御全般。フェーズ遷移付きボスAI、アリーナロック、専用演出トリガーを管理する。

## 履歴｜初期の依存関係

### 依存
- 入力: AICore（AIBrain, AIMode, ActionSlot）、DamageSystem（HP監視、ダメージ処理）、GameManager.Events
- 出力: OnBossPhaseChanged, OnBossDefeated, OnBossEncounterStart イベント → GateSystem（ClearGate開放）、UISystem（ボスHPバー）

## 3D遭遇での設定

`BossEncounter3D` に騎士、敵のボス個体、チャレンジ、ボスIDを指定し、`Boss` をオンにする。自動開始か、シーンのイベントから `BeginEncounter` を呼ぶ方法を選べる。集団戦を兼ねる場合は `GroupBattle` もオンにし、必要に応じて陣形・号令と増援枠を設定する。[ボス遭遇の実装](../../Assets/MyAsset/Runtime/World/BossEncounter3D.cs)

[通常遠征の坑道](../../Assets/Scenes/ExpeditionMock3DScene.unity)では、騎士が闘技場の床に立つと戦闘が始まる。同じシーンの騎士と開始床を指定した自動開始のボス戦では、[被弾処理](../../Assets/MyAsset/Runtime/Combat/DamageReceiver.cs)が命中時に遭遇の進行状態を照合する。開戦前に近接攻撃、飛翔体、爆風が届いても、番人のHPを減らさず、撃破報酬や北門、次周の解禁を発生させない。入場後は通常のダメージ処理と撃破判定を使う。

フェーズ遷移はボスのHP割合、遭遇経過時間、開始した行動数を `BossControllerLogic` に渡して評価する。`onPhaseChanged` は移行先のフェーズ番号を通知する。撃破は戦闘開始時に登録したボス個体の死亡通知で確定し、クリア時は `onCompleted` を呼ぶ。撤退やロードでは試行を終了する。[ボス戦の試作部屋](../../Assets/Scenes/BossArena3DTestScene.unity)

遷移先の `transitionInvincibleTime` が正のとき、`BossEncounter3D` はボスの登録世代に無敵効果を付ける。効果が重なる間は終了時点が遅い方まで有効とする。効果は通常の被弾判定で参照され、遷移を起こした固定更新から指定時間まで継続する。他の行動を中断せず、フェーズ条件の行動開始数にも加えない。

敵の増援はボス遭遇の `phaseAddSpawners` にID、Addressableの3D敵プレハブ、その区画内の出現位置を設定する。遭遇が有効になった時点で素材を先読みし、取得が完了してから戦闘を開始する。遷移先で `spawnAdds` を有効にし、`addSpawnerIds` に記載したIDごとに増援を同期で一体生成する。同じ遷移内の重複IDは一回にまとめ、対応がないIDや複数の設定に一致するIDは読み飛ばす。集団戦に参加させる場合は `phaseAddCombat` に遭遇の戦闘制御を設定し、プレハブに `EncounterCombatant3D` を付ける。撃破・撤退・ロード・ボスの再登録で試行が終了し、その試行の無敵効果と敵増援を解除する。遭遇を無効にした時は増援の破棄後に取得ハンドルを解放する。[3Dの形態移行処理](../../Assets/MyAsset/Runtime/World/BossEncounter3D.PhaseEffects.cs)

暁鐘遠征の番人を倒しても、既に飛んでいる敵弾と着弾予告付きの弾には通常の命中判定が残る。[発射時](../../Assets/MyAsset/Runtime/Combat/Projectile/ProjectileManager3D.cs)にその戦闘に参加していた敵の弾だけが、担当する騎士の登録世代とその試行の勝敗を参照する。番人の撃破で区画の封印を解き、報酬を一度だけ確定する。残弾で騎士が倒れたら通常の敗北画面から再挑戦できる。最終区画の踏破条件は従来どおり鐘を鳴らすこと。

周回の召喚解放を付ける場合は、ボスID、召喚する種ID、最低周回と任意の前提フラグを `aidRules` に設定する。試行の開始から撃破までの周回を照合して解放する。[召喚解放の条件](../../Assets/MyAsset/Core/AI/Summon/ExpeditionAidUnlocks.Bosses.cs)

## 履歴｜ボスとアリーナの初期設計

### コンポーネント構成

| コンポーネント | 責務 | MonoBehaviour? |
|--------------|------|---------------|
| BossController | ボスAI統括。AIBrain拡張でフェーズ遷移を制御 | Yes |
| BossPhaseManager | フェーズ条件評価・切替実行。AIMode配列のスワップ | No |
| BossArenaManager | アリーナロック/解除、出入口コライダー管理 | Yes |
| BossDefinition | ボスのフェーズ構成・遷移条件・ドロップをデータ定義 | No (ScriptableObject) |

### インタフェース

#### BossController → GameManager.Events
```csharp
// ボスエリアのトリガーに入ったら戦闘開始
GameManager.Events.OnBossEncounterStart?.Invoke(bossHash);

// フェーズ変更時
GameManager.Events.OnBossPhaseChanged?.Invoke(bossHash, oldPhase, newPhase);

// 撃破時
GameManager.Events.OnBossDefeated?.Invoke(bossHash);
```

#### BossArenaManager → MapSystem
- 戦闘開始: 出入口コライダーを有効化（アリーナロック）
- 戦闘終了: コライダー無効化 + 永続ClearGateをOpen状態に

#### BossController → UISystem
- ボスHPバー表示開始/フェーズ表示更新/非表示（既存UISystemのイベント経由）

### データフロー

```
プレイヤーがアリーナトリガーに侵入
    → BossArenaManager.LockArena()
    → BossController.StartEncounter()
    → GameManager.Events.OnBossEncounterStart

戦闘中:
    → AIBrain.Evaluate() で通常のAI判定ループ
    → BossPhaseManager.CheckTransition() を毎判定で実行
    → HP閾値到達 → BossPhaseManager.TransitionToPhase(nextPhase)
        → currentModes[] を次フェーズのAIMode[]にスワップ
        → 遷移演出トリガー（無敵時間 + カットイン等）
        → GameManager.Events.OnBossPhaseChanged

撃破:
    → BossController.OnDefeated()
    → GameManager.Events.OnBossDefeated
    → BossArenaManager.UnlockArena()
    → DropTable からドロップ生成
    → ClearGate 永続開放
```

### データ構造

#### BossDefinition (ScriptableObject)
```csharp
[CreateAssetMenu(menuName = "Game/Boss/BossDefinition")]
public class BossDefinition : ScriptableObject
{
    [Header("基本情報")]
    public string bossName;
    public string bossId;          // ClearGate用の識別子

    [Header("フェーズ構成")]
    public BossPhaseData[] phases; // フェーズ0から順に定義

    [Header("報酬")]
    public DropTable dropTable;    // 既存DropTable再利用
    public int expReward;
    public int currencyReward;

    [Header("アリーナ")]
    public float arenaLockDelay;   // 侵入→ロックまでの猶予(秒)
    public bool allowReEntry;      // 死亡後の再挑戦可否
}
```

#### BossPhaseData (Serializable)
```csharp
[System.Serializable]
public struct BossPhaseData
{
    public string phaseName;           // "第1形態" 等
    public AIMode[] modes;             // このフェーズのAIモード配列
    public PhaseCondition exitCondition; // このフェーズから次への遷移条件
    public float transitionInvincibleTime; // 遷移時無敵秒数
    public bool spawnAdds;             // 雑魚召喚フラグ
    public string[] addSpawnerIds;     // 召喚する雑魚のスポナーID
}
```

#### BossPhaseManager (Pure Logic)
```csharp
public class BossPhaseManager
{
    public int CurrentPhase { get; private set; }
    public int MaxPhase { get; }

    // コンストラクタでBossDefinitionを受け取る
    public BossPhaseManager(BossDefinition definition);

    // 遷移条件チェック（毎判定間隔で呼ばれる）
    public bool CheckTransition(float currentHpRatio, float elapsedTime, int actionCount);

    // フェーズ遷移実行 → 新しいAIMode[]を返す
    public AIMode[] TransitionToNextPhase();

    // 現フェーズのデータ取得
    public BossPhaseData GetCurrentPhaseData();
}
```

#### BossController (MonoBehaviour, extends AIBrain)
```csharp
public class BossController : MonoBehaviour
{
    [SerializeField] private BossDefinition _definition;
    [SerializeField] private BossArenaManager _arenaManager;

    private BossPhaseManager _phaseManager;
    private float _encounterElapsedTime;
    private bool _isEncounterActive;

    public void StartEncounter();
    public void OnDefeated();

    // AIBrainのEvaluate()をオーバーライドしてフェーズチェックを追加
    protected override void OnEvaluateComplete()
    {
        if (_phaseManager.CheckTransition(hpRatio, _encounterElapsedTime, actionCount))
        {
            AIMode[] newModes = _phaseManager.TransitionToNextPhase();
            SetModes(newModes); // AIBrainのモード配列を差し替え
        }
    }
}
```

#### BossArenaManager (MonoBehaviour)
```csharp
public class BossArenaManager : MonoBehaviour
{
    [SerializeField] private Collider2D[] _lockColliders;  // 出入口封鎖用
    [SerializeField] private string _clearGateId;           // 撃破後に開くゲートID

    public ArenaState State { get; private set; }

    public void LockArena();
    public void UnlockArena();  // + GateRegistry.Open(_clearGateId)
}
```

### 機能分解

| 機能名 | 説明 | テスト種別 | 優先度 |
|--------|------|-----------|--------|
| BossSystem_PhaseManager | フェーズ条件評価・遷移ロジック（HP閾値、タイマー、行動回数） | EditMode | High |
| BossSystem_Controller | BossControllerのエンカウント開始/終了、AIBrain統合 | EditMode | High |
| BossSystem_Arena | アリーナロック/解除、ClearGate連携 | EditMode | High |
| BossSystem_AddSpawn | フェーズ遷移時の雑魚召喚トリガー | EditMode | Medium |
| BossSystem_Rewards | 撃破報酬（DropTable/EXP/通貨）配布 | EditMode | Medium |

### 設計メモ
- BossControllerはAIBrainを**継承ではなくコンポジション**で使用する。AIBrainをSerializeFieldで保持し、フェーズ遷移時にAIBrainのモード配列を差し替える方式。これにより既存AIBrainコードを変更せずにボス固有ロジックを追加できる
- フェーズ遷移中の無敵時間はDamageSystemのinvincibleフラグで実現（既存機能）
- 雑魚召喚はEnemySpawnerのActivate()を直接呼ぶ（新システム不要）
- ボスHPバーUIはSection 3のUISystem拡張で対応（設計書は作成せず、機能として追加）
