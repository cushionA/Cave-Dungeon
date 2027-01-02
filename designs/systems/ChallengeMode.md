# System: ChallengeMode
Section: 4 — エンドコンテンツ

## 責務
装備、シスターの戦術、召喚編成を変えて同じ目標に再挑戦し、結果を比べられるようにする。

## 3D遠征の工兵訓練・突破戦（#307）

旧2D試作の `5dc9fc85` には `ChallengeRunner`、採点、解放、ボスラッシュ、耐久戦、ローカル記録のロジックがあった。ゲームコードとシーン・アセットを照合した範囲では、これらを選択から結果まで接続した実行経路は確認できなかった。3D遠征では通常の増援訓練が既に再戦、撤退、臨時増援の片付けを担う。これを使えば、ボスの初回報酬や周回条件を繰り返し発火させずに、同じ仲間と装備で戦い方を試せる。

1. 工兵解放後、遠征の増援訓練の受付を調べる。`ExpeditionReinforcementDrill3D.Open` が通常訓練を開き、編成画面に種目、条件、記録、開始ボタンを表示する。通常訓練は従来どおり時間制限なしでゴールだけでも完了する。ボスラッシュと耐久戦は現段階ではCoreの設計範囲に留める。
2. 受付範囲内から「タイムアタック開始」を決定する。開始ボタンの選択中は Enter を決定に使う。騎士や味方が攻撃・詠唱中か、構え魔法や連撃を含む予約、訓練相手に作用し得る弾が残っている場合は、通常訓練を続け、攻撃終了後に再び開始するよう案内する。弾を消さず、この段階では計測も挑戦回数の加算もしない。開始できる状態で決定すると、通常訓練の試行と臨時増援を終了する。訓練相手を初期位置・全快で再登録し、同じ `EncounterGoal3D` に `DrillTimeAttack3D.asset` を渡す。騎士の装備、通常の召喚、シスターの設定は維持し、受付で再び増援を呼べる。戦闘中にも動く小型の残り時間表示とし、編成や結果の表示中も時間は進む。計測中の騎士は保存地点での休息・手動保存・転移を使えない。探索中・通常訓練中・挑戦終了後は利用できる。オートセーブの条件は変えない。
   飛翔体は同じ物理空間・対象レイヤー・陣営を条件にする。移動や追尾もあるため、現在は射線外でも対象にできる弾が消えるまでは待つ。他の弾の飛行を止めたり取り消したりしない。
3. 新しい試行の訓練相手を倒し、騎士がゴールに入ると成功する。仲間による撃破も有効。別の訓練・別個体のダメージを混ぜないよう、`OnDamageDealt` の騎士と相手の登録世代を照合して両者間の与被ダメージを `ChallengeRunner` に集計する。制限時間到達または騎士の死亡で失敗。「退出」または撤退柱で終了する。失敗・退出は挑戦回数だけに算入し、途中のロードやスロット変更は記録を中止する。
4. 既定は60秒、銀35秒、金20秒または1200点、プラチナは金タイム内かつ2400点かつ無死亡。閾値は種目アセットで調整する。`EncounterSession3D.Result` が選択した種目を `ChallengeScoreCalculator` で採点し、`DrillChallengeView` がタイム、スコア、ランク、更新の有無、自己ベスト、挑戦・クリア回数を表示する。記録は次の通常セーブまたはオートセーブで同じスロットに入る。死亡時は遠征の敗北と再開手順を優先し、未保存分は他の進行と同様に最後のセーブまで戻る。

受入確認は `ExpeditionMock3DScenePlayTests.DrillChallenge_*` と `AuthoredReinforcementDrill_*`、保存と初回失敗の境界は `Integration_ChallengeSaveSlotTests` と `Leaderboard_RecordUpdateTests` で行う。

## 依存
- 入力:
  - `GameEvents.OnCharacterDeath` — プレイヤー死亡検知（死亡回数カウント）
  - `GameEvents.OnDamageDealt` — ダメージ集計（スコア計算用）
  - `GameEvents.OnEnemyDefeated` — 敵撃破検知（Wave進行、ボス撃破判定）
  - `BossControllerLogic.OnBossDefeated` — ボスラッシュ用ボス撃破コールバック
  - `BossControllerLogic.StartEncounter()` — ボスラッシュ用ボス戦開始
  - `SaveManager.Register(ISaveable)` — クリア記録永続化
- 出力:
  - `EncounterSession3D.Started` / `Ended` — 3D遭遇の試行開始と終了通知

## コンポーネント構成

| コンポーネント | 責務 | MonoBehaviour? |
|--------------|------|---------------|
| ChallengeManager | チャレンジの解放状態（ISaveable） | No |
| LeaderboardManager | クリア時の自己ベストと試行の記録（ISaveable） | No |
| ExpeditionReinforcementDrill3D | 通常訓練と計時挑戦の切替、結果の反映 | Yes |
| ChallengeDefinition | チャレンジのデータ定義（ScriptableObject） | No (ScriptableObject) |
| ChallengeRunner | チャレンジ実行中の状態管理・タイマー・勝敗判定 | No |
| ChallengeScoreCalculator | スコア計算・ランク評価（static class） | No |
| BossRushLogic | ボスラッシュ固有ロジック（連戦管理） | No |
| SurvivalLogic | 耐久戦固有ロジック（Wave管理） | No |
| TotalWarPurificationLogic | 総力戦（浄化戦）の4フェーズ・目標達成・統率崩壊ロジック（[詳細](TotalWarPurification.md)） | No |
| TotalWarPurificationEncounter3D | `EncounterSession3D` 派生の 3D 総力戦遭遇・残党即時霧散 | Yes |
| DawnPurificationCourt3D | [暁鐘遠征の南門](TotalWarPurification.md#暁鐘遠征の南門)の開戦・撤退、魔法陣の占拠・奪還と増援 | Yes |

## データ構造

### ChallengeDefinition (ScriptableObject)
```csharp
[CreateAssetMenu(menuName = "Game/Challenge/ChallengeDefinition")]
public class ChallengeDefinition : ScriptableObject
{
    [SerializeField] private string challengeId;
    [SerializeField] private string challengeName;
    [SerializeField] private string description;
    [SerializeField] private ChallengeType challengeType;

    [Header("条件")]
    [SerializeField] private float timeLimit;              // 制限時間（0=無制限）
    [SerializeField] private int maxDeathCount;            // 最大死亡回数（0=即失敗）

    [Header("BossRush")]
    [SerializeField] private string[] bossIds;             // BossControllerLogic に渡す bossId 配列

    [Header("Survival")]
    [SerializeField] private int waveCount;                // Wave数
    [SerializeField] private int enemiesPerWave;           // 1Waveあたりの敵数

    [Header("Restriction")]
    [SerializeField] private int levelCap;                 // レベル上限（0=制限なし）

    [Header("ランク条件")]
    [SerializeField] private float silverTimeThreshold;    // Silver以上のクリアタイム
    [SerializeField] private float goldTimeThreshold;      // Gold以上のクリアタイム
    [SerializeField] private int goldScoreThreshold;       // Gold以上のスコア
    [SerializeField] private int platinumScoreThreshold;   // Platinum のスコア

    [Header("報酬")]
    [SerializeField] private int currencyReward;
    [SerializeField] private string itemRewardId;

    // Properties
    public string ChallengeId => challengeId;
    public string ChallengeName => challengeName;
    public string Description => description;
    public ChallengeType Type => challengeType;
    public float TimeLimit => timeLimit;
    public int MaxDeathCount => maxDeathCount;
    public string[] BossIds => bossIds;
    public int WaveCount => waveCount;
    public int EnemiesPerWave => enemiesPerWave;
    public int LevelCap => levelCap;
    public float SilverTimeThreshold => silverTimeThreshold;
    public float GoldTimeThreshold => goldTimeThreshold;
    public int GoldScoreThreshold => goldScoreThreshold;
    public int PlatinumScoreThreshold => platinumScoreThreshold;
    public int CurrencyReward => currencyReward;
    public string ItemRewardId => itemRewardId;
}
```

### ChallengeRunner (Pure Logic)
```csharp
public class ChallengeRunner
{
    public ChallengeState State { get; private set; }
    public float ElapsedTime { get; private set; }
    public int CurrentWave { get; private set; }       // Survival用
    public int DeathCount { get; private set; }
    public int BossesDefeated { get; private set; }    // BossRush用
    public int TotalDamageDealt { get; private set; }
    public int TotalDamageTaken { get; private set; }

    /// <summary>チャレンジ開始</summary>
    public void Start(ChallengeDefinition definition);

    /// <summary>毎フレーム更新。制限時間超過時にFailedに遷移</summary>
    public void Tick(float deltaTime);

    /// <summary>
    /// ボス撃破通知。BossControllerLogic.OnBossDefeated から呼ばれる。
    /// BossRush: bossIds配列の順番と照合し、全撃破でCompleted。
    /// </summary>
    public void OnBossDefeated(string bossId);

    /// <summary>
    /// プレイヤー死亡通知。GameEvents.OnCharacterDeath から呼ばれる。
    /// maxDeathCount超過でFailed。
    /// </summary>
    public void OnPlayerDeath();

    /// <summary>Wave完了通知（Survival用）。全Wave完了でCompleted</summary>
    public void OnWaveCleared();

    /// <summary>
    /// ダメージ発生通知。GameEvents.OnDamageDealt から呼ばれる。
    /// プレイヤー側のダメージを集計する。
    /// </summary>
    public void OnDamageDealt(DamageResult result, int attackerHash, int defenderHash);

    /// <summary>結果を生成（State が Completed/Failed の時のみ有効）</summary>
    public ChallengeResult GetResult();
}
```

### ChallengeScoreCalculator (Static Pure Logic)
```csharp
public static class ChallengeScoreCalculator
{
    /// <summary>
    /// スコア = (baseScore / clearTime) × hpRatio × deathPenalty
    /// baseScore: 10000（固定）
    /// hpRatio: プレイヤー残HP%（0.0-1.0）× 200（ボーナス）
    /// deathPenalty: max(0, 1.0 - deathCount × 0.1)
    /// </summary>
    public static int CalculateScore(ChallengeResult result, ChallengeDefinition definition);

    /// <summary>
    /// ランク評価:
    /// Platinum: score >= platinumScoreThreshold AND clearTime <= goldTimeThreshold AND deathCount == 0
    /// Gold: score >= goldScoreThreshold OR clearTime <= goldTimeThreshold
    /// Silver: clearTime <= silverTimeThreshold
    /// Bronze: クリアしていればBronze
    /// None: 未クリア
    /// </summary>
    public static ChallengeRank EvaluateRank(ChallengeResult result, ChallengeDefinition definition);
}
```

### BossRushLogic (Pure Logic)
```csharp
/// <summary>
/// ボスラッシュ固有ロジック。
/// ChallengeDefinition.BossIds[] の順番にボスを出現させ、
/// 各 BossControllerLogic.StartEncounter() を呼ぶ。
/// </summary>
public class BossRushLogic
{
    public int CurrentBossIndex { get; private set; }
    public int TotalBossCount { get; }
    public bool IsAllDefeated { get; }

    public BossRushLogic(string[] bossIds);

    /// <summary>次のボスID を返す。全撃破済みなら null</summary>
    public string GetNextBossId();

    /// <summary>ボス撃破を記録し、次に進む</summary>
    public void MarkDefeated(string bossId);
}
```

### SurvivalLogic (Pure Logic)
```csharp
/// <summary>
/// 耐久戦固有ロジック。
/// Wave数とWaveごとの敵数を管理する。
/// </summary>
public class SurvivalLogic
{
    public int CurrentWave { get; private set; }
    public int TotalWaves { get; }
    public int EnemiesRemainingInWave { get; private set; }
    public bool IsAllWavesCleared { get; }

    public SurvivalLogic(int totalWaves, int enemiesPerWave);

    /// <summary>敵撃破を記録。Wave内の敵が全滅したら true を返す</summary>
    public bool OnEnemyDefeated();

    /// <summary>次の Wave に進む</summary>
    public void AdvanceWave();
}
```

### ChallengeManager (Pure Logic, ISaveable)
```csharp
/// <summary>
/// チャレンジの一覧管理・アンロック状態・記録保持。
/// SaveManager.Register() で永続化。
/// </summary>
public class ChallengeManager : ISaveable
{
    public string SaveId => "ChallengeManager";

    /// <summary>アンロック済みチャレンジID一覧</summary>
    public string[] GetUnlockedChallengeIds();

    /// <summary>チャレンジをアンロック</summary>
    public void UnlockChallenge(string challengeId);

    /// <summary>アンロック済みか</summary>
    public bool IsUnlocked(string challengeId);

    // ISaveable
    public object Serialize();
    public void Deserialize(object data);
}
```

## インタフェース

### システム間接続点

| 接続先 | 方式 | 用途 |
|--------|------|------|
| GameEvents.OnCharacterDeath | R3 Observable購読 | プレイヤー死亡→ChallengeRunner.OnPlayerDeath() |
| GameEvents.OnDamageDealt | R3 Observable購読 | ダメージ集計→ChallengeRunner.OnDamageDealt() |
| GameEvents.OnEnemyDefeated | R3 Observable購読 | 敵撃破→SurvivalLogic.OnEnemyDefeated() |
| BossControllerLogic.OnBossDefeated | C# event購読 | ボス撃破→BossRushLogic.MarkDefeated() |
| BossControllerLogic.StartEncounter() | メソッド呼び出し | ボスラッシュで次のボス戦を開始 |
| SaveManager.Register() | メソッド呼び出し | ChallengeManager永続化 |
| LeaderboardManager.UpdateRecord() | メソッド呼び出し | チャレンジ完了時に記録更新 |

## 機能分解

| 機能名 | 説明 | テスト種別 | 優先度 |
|--------|------|-----------|--------|
| ChallengeMode_Runner | チャレンジ進行管理（開始/Tick/終了/失敗判定/ダメージ集計） | EditMode | High |
| ChallengeMode_Score | スコア計算（複合式）・ランク評価（4段階閾値） | EditMode | High |
| ChallengeMode_Manager | チャレンジ一覧・アンロック管理・ISaveable | EditMode | Medium |
| ChallengeMode_BossRush | ボスラッシュ固有ロジック（BossControllerLogic連携、連戦進行） | EditMode | Medium |
| ChallengeMode_Survival | 耐久戦固有ロジック（Wave管理、敵数カウント） | EditMode | Low |

## 設計メモ
- Section 1-3の既存システムを再利用。新しい戦闘ロジックは不要
- ボスラッシュは `BossControllerLogic.StartEncounter()` を順番に呼ぶだけ。BossPhaseData[] は既存の BossDefinition から取得
- タイムアタックは ChallengeRunner の timeLimit で制御
- 制限プレイは CharacterInfo のステータスを LevelCap で制限（ChallengeManager が一時制限を適用）
- スコア計算式は ChallengeScoreCalculator に集約。調整しやすいよう定数を分離
- ChallengeManager は ISaveable でアンロック状態のみ永続化。スコア記録は LeaderboardManager が担当
