# System: Leaderboard
Section: 4 — エンドコンテンツ

## 責務
チャレンジモードのスコア・タイム記録をローカル管理する。
自己ベスト更新、チャレンジ別記録、統計情報を提供する。

## 依存
- 入力:
  - `ChallengeResult` (Section 4 Common) — チャレンジ完了時の結果データ
  - `EncounterSession3D.Ended` — 選択した試行の終了通知
  - `GameManagerCore` の `SaveManager.RegisterDetached` — 記録永続化
- 出力:
  - `UpdateRecord` の戻り値と `GetBestRecord` — 結果画面と次の選択画面に反映

## コンポーネント構成

| コンポーネント | 責務 | MonoBehaviour? |
|--------------|------|---------------|
| LeaderboardManager | 記録の保存・読込・ランキング生成（ISaveable） | No |

## データ構造

### LeaderboardEntry (Common_Section4 で定義)

実装は`Assets/MyAsset/Core/World/Challenge/LeaderboardEntry.cs`。入力の`ChallengeResult`は同ディレクトリの`ChallengeResult.cs`にある。型別ファイルへの移動後も、型名・`Game.Core` namespace・データ定義は維持する。

```csharp
// Core/World/Challenge/LeaderboardEntry.cs に定義済み
[Serializable]
public struct LeaderboardEntry
{
    public string challengeId;
    public ChallengeRank rank;       // 最高ランク
    public float bestTime;           // 最速クリアタイム
    public int bestScore;            // 最高スコア
    public int attemptCount;         // 挑戦回数
    public int clearCount;           // クリア回数
    public string dateAchieved;      // 最高記録達成日（ISO 8601）
}
```

### LeaderboardManager (Pure Logic, ISaveable)
```csharp
/// <summary>
/// チャレンジ記録管理。Dictionary<string, LeaderboardEntry> で challengeId → 記録を保持。
/// ISaveable 実装で SaveManager 経由で永続化する。
/// </summary>
public class LeaderboardManager : ISaveable
{
    public string SaveId => "LeaderboardManager";

    /// <summary>
    /// 記録を更新する。
    /// - 完了・失敗・退出時に attemptCount を増やす
    /// - クリア時だけ clearCount を増やし、自己ベストを評価する
    /// - bestScore/bestTime/rank は最高値を保持
    /// - 新記録なら true を返し、呼び出し側が ChallengeResult.isNewRecord に反映する
    /// </summary>
    public bool UpdateRecord(ChallengeResult result);

    /// <summary>チャレンジ別ベスト記録を取得。未挑戦なら default LeaderboardEntry</summary>
    public LeaderboardEntry GetBestRecord(string challengeId);

    /// <summary>全記録を配列で取得</summary>
    public LeaderboardEntry[] GetAllRecords();

    /// <summary>
    /// 統計情報:
    /// attempts: 全チャレンジの総挑戦回数
    /// clears: 全チャレンジの総クリア回数
    /// platinums: Platinum ランク獲得数
    /// </summary>
    public (int attempts, int clears, int platinums) GetStatistics();

    /// <summary>特定チャレンジの挑戦回数</summary>
    public int GetAttemptCount(string challengeId);

    /// <summary>特定チャレンジのクリア済みか</summary>
    public bool HasCleared(string challengeId);

    // ISaveable
    public object Serialize();
    public void Deserialize(object data);
}
```

## インタフェース

### システム間接続点

| 接続先 | 方式 | 用途 |
|--------|------|------|
| ExpeditionReinforcementDrill3D.OnEncounterEnded | 遭遇の終了通知 | 同じスロットの計時挑戦だけを一度記録 |
| DrillChallengeView | メソッド呼び出し | 今回の結果、記録、更新の表示 |
| SaveManager.RegisterDetached() | メソッド呼び出し | 解放状態と種目別記録の保存・復元 |

## データフロー

```
ChallengeRunner.GetResult()
    ↓ ChallengeResult
ChallengeScoreCalculator.CalculateScore() → score設定
ChallengeScoreCalculator.EvaluateRank()  → rank設定
    ↓ ChallengeResult（score/rank設定済み）
LeaderboardManager.UpdateRecord()
    ├─ attemptCount++
    ├─ 失敗・退出ならここで終了
    ├─ clearCount++
    ├─ bestScore = max(bestScore, score)
    ├─ bestTime = min(bestTime, clearTime)
    ├─ rank = max(rank, newRank)
    └─ isNewRecord → DrillChallengeView.ShowResult()
```

## 機能分解

| 機能名 | 説明 | テスト種別 | 優先度 |
|--------|------|-----------|--------|
| Leaderboard_RecordUpdate | 記録更新・新記録判定・ISaveable | EditMode | High |
| Leaderboard_Statistics | 統計集計（総挑戦/クリア/Platinum数）・ソート済み一覧 | EditMode | Medium |

## 設計メモ
- ローカルのみ（オンラインランキングは将来検討）
- ISaveable 実装パターンは SaveManager.cs（Section 1）の既存パターンに準拠
- Serialize() は `LeaderboardEntry[]` を返す。記録のないスロットへの切替で前の解放状態と記録を空に戻す。
- UIはチャレンジ選択画面で自己ベストとランクを表示（UISystem は別設計）
- bestTime の初期値は float.MaxValue（未クリア状態を表現）
