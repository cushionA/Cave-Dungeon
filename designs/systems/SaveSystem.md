# System: SaveSystem
Section: 1 — MVP

## 責務
セーブポイントでのデータ永続化、回復、ファストトラベル。ISaveableインタフェースにより各システムが独立してシリアライズ/デシリアライズする。

## 依存
- 入力: ISaveable実装システム群、MapSystem（ファストトラベル先）
- 出力: セーブデータファイル、回復処理、ファストトラベル実行

## コンポーネント構成
| コンポーネント | 責務 | MonoBehaviour? |
|--------------|------|---------------|
| SaveManager | セーブ/ロード統括 | No (GameManager保持) |
| SavePoint | セーブポイントオブジェクト | Yes (IInteractable) |
| SaveDataStore | セーブデータの構造・シリアライズ | No |

## スロットの読み込み

登録済みの保存項目を復元できた時点で、アクティブスロットとロード世代を確定する。物語データの形式や復元に必要なQuest Machineの準備状態は、ゲーム内の状態を変更する前に確認する。途中で例外が発生した場合は、変更を試みた項目を直前の保存可能な状態へ戻す。`Loaded` は確定後に購読先ごとに通知し、例外はログに記録する。通知中は保存・ロード・スロット変更を拒否する。通知を受けてこれらの操作が必要な場合は、通知終了後に実行する。

古いセーブや空のスロットに `FlagManager` の項目がなければ、グローバル・マップローカルの両フラグを初期化する。これにより別スロットで進めた物語や探索のフラグが混ざらない。保存項目がある場合はフラグの形式を事前検証し、不正なら他の項目を復元する前にロードを中止する。保存時のクリア記録は対象スロットに対応するものを使う。[セーブ管理](../../Assets/MyAsset/Core/Save/SaveManager.cs)・[フラグ保存](../../Assets/MyAsset/Core/Save/FlagManager.cs)

周回番号の保存項目がない旧セーブは初周として復元する。保存項目がある場合は、1以上かつ `int` の範囲内の整数を受け付ける。値が不正な場合は他の保存項目を復元する前にロードを中止し、現在の周回とスロットを保持する。[周回番号の復元](../../Assets/MyAsset/Core/Save/ExpeditionPlaythrough.cs)

## 3D区画の進行フラグ

`ExpeditionFlagState3D` を区画内の有効なオブジェクトに置く。各条件でフラグID、`Global` または `Map Local`、真偽を指定し、全条件の成立には `All`、いずれかの成立には `Any` を選ぶ。未設定のフラグは偽として扱い、`Expects False` で判定を反転する。条件が空の `All` は常に成立する。成立時と不成立時に有効にする対象を、それぞれ `Active When Met` と `Active When Unmet` に設定する。例えば、閉扉のメッシュとコライダーは不成立側に、条件達成後に出現する敵や宝箱は成立側に置く。状態を管理するコンポーネントは切替対象の外に置く。[条件の評価](../../Assets/MyAsset/Core/Save/FlagConditionSet.cs) [シーンへの反映](../../Assets/MyAsset/Runtime/World/ExpeditionFlagState3D.cs)

マップ条件はフラグを読む物体の区画を参照する。区画IDにはシーンのアセットパスを使い、生成したシーンではシーン名を使う。既存の `SetLocalFlag` が参照する活動区画は到着が成立した時点で更新される。先読みでは出発側の選択を保ち、スロットの復元後は活動中の区画の保存状態を反映する。シーンの再読込時は再配置された物体に同じ条件を適用する。[ストリーミング連携](../../Assets/MyAsset/Runtime/Streaming/LevelStreamingController.cs)

旧版のゲーム内には区画ローカルフラグを書き込む経路がなく、保存済みのシーン名をアセットパスへ割り当てる処理は設けない。同名のシーンにも別々のアセットパスを使用する。

依頼やイベントで既に保存する進行フラグを条件に指定できる。ボス戦の `On Completed` などの確定通知は `Mark Global Flag` または `Mark Local Flag` へつなげる。宝箱を一度だけ受け取れるようにするには、取得成功後に取得済みのフラグを立て、宝箱の出現条件にそのフラグの偽を追加する。条件反映は対象の有効状態を設定する。商品の行単位の出現条件は3Dショップの取引画面から同じ `FlagConditionSet` を評価する経路で扱う。

遠征モックの石碑では、イベントの通常終了とスキップで保存する既存の完了フラグを、頭上の操作案内にも適用する。完了前のスロットでは案内を表示し、完了済みのスロットでは非表示にする。[遠征モック](../../Assets/Scenes/ExpeditionMock3DScene.unity)・[石碑のPlayMode試験](../../Assets/Tests/PlayMode/ExpeditionEvent3DScenePlayTests.cs)

加算ロード試験の区画Bでは、通路脇の試験用宝箱を測量報告の全体フラグと区画Bの試験フラグの両方で表示する。箱の回復薬には配置IDを持つ既存の取得記録を使い、取得済みのスロットでは区画を読み直しても再取得できない。[区画Bの試験シーン](../../Assets/Scenes/StreamingAreaB3DTestScene.unity)

区画Bの任意の脇道では、同じ複合条件で閉扉のコライダーと試験用の前衛を切り替える。条件が揃うと扉が消え、その区画内に前衛が登録される。区画の解放や未達成スロットの復元で古い個体の登録世代を失効する。区画Bの試験フラグは区画のPlayModeで設定する。遠征モックの番人のフラグは遠征モックの区画に保存する。

## 次の周回を始める

指定したクリアイベントを `ExpeditionNextPlaythroughPanel.MarkCampaignCleared` へつなぐ。遭遇を指定する場合は `Completed` でクリアを記録する。パネルで「次の周回へ」を選んで確認すると、次周回の状態を適用し、現在のスロットへディスク保存できた時点で確定してシーンを切り替える。適用または書き込みに失敗した場合は直前の周回とクリア状態に戻る。確認後にスロットやロード状態が変わった場合は、もう一度選び直す。[パネルの実装](../../Assets/MyAsset/Runtime/UI/ExpeditionNextPlaythroughPanel.cs)

試作では、解放済みの召喚種、通常編成、デッキを引き継ぐ。Quest Machine の進捗と Dialogue System の変数は、同じ依頼や会話を次周でやり直せるよう両方とも初期化する。周回をまたぐ物語の条件は、作者が `carryGlobalFlags` に指定したゲーム側のグローバルフラグに記録する。マップローカルフラグも初期化する。周回ごとに初期化する保存項目は `IResetOnNextPlaythrough` を実装する。[保存処理](../../Assets/MyAsset/Core/Save/ExpeditionNextPlaythrough.cs)・[物語データの連携](../../Assets/Integration/PixelCrushersSaveSlotBridge.cs)

「坑道の番人」の試作シーンは、撃破後に同じ部屋を次の周回の開始地点として開き直す。本編ではエンディングのクリア通知と開始シーンを指定する。[試作シーン](../../Assets/Scenes/BossArena3DTestScene.unity)

## セーブポイント機能

遠征の試作シーンでは入口の `SAVE` に近づき、操作ボタン（キーボードの E、ゲームパッドの Y）を長押しして保存する。現在のスロットへの書き込みが成功すると、騎士のHP・MP・スタミナが全回復し、目印が `SAVED` に変わる。保存には通常の遠征編成、物語の進捗、現在の周回と再開地点が含まれる。再開時は同じシーンの同じ `Save Point Id` に対応する `Resume Anchor` に騎士を配置する。[3Dセーブポイント](../../Assets/MyAsset/Runtime/World/ExpeditionSavePoint3D.cs) [試作シーン](../../Assets/Scenes/ExpeditionMock3DScene.unity)

指定区画への到達や指定遭遇の勝利では、同じスロットに現在のHP・MP・スタミナ・アーマーをオートセーブする。戦闘で消耗していれば「つづきから」でもその残量を現在の上限内で引き継ぐ。再開地点には消耗した騎士が安全に行動を始められる場所を指定する。入口で手動保存する場合は、休息による回復後の値を保存する。[オートセーブ](../../Assets/MyAsset/Runtime/World/ExpeditionAutosave3D.cs)

### 3D遠征の敗北からの再挑戦

遠征シーンの `UIDocument` に `ExpeditionDefeat3D` を置き、騎士と同じ遠征の保存地点、タイトルシーンを指定する。登録世代を照合した騎士の死亡で「再挑戦」を表示する。選択すると、敗北時と同じスロットの有効なチェックポイントを読み直す。タイトルを先に開いて行き先を確認し、前回の遠征と管理対象の区画を閉じてから、タイトルの再開経路で新しい遠征を読み込む。騎士、敵、ボス、前試行の召喚は前回と別のシーン個体になる。保存した通常編成の選択を新しい遠征へ復元する。

引き継ぎ前にタイトルが無効になった場合は、元の遠征を保持する。遠征を閉じ始めた後にタイトルが無効になった場合は、遠征を閉じる処理を完了し、タイトルを有効にした後の明示操作で再挑戦する。

通貨は敗北時の所持額から、その5分の1を整数で切り捨てて差し引く。チェックポイントの他の項目は保存時の値を使う。新しい騎士を保存地点へ配置でき、対象スロットの書き込みに成功したときに再挑戦を確定する。配置や書き込みを確定できない場合は保存項目を巻き戻す。仮配置した騎士が同じ登録世代で残っていれば、位置・向きと現在のHP・MP・スタミナ・アーマーを元に戻す。再挑戦画面から同じ処理をやり直せる。読み込み中にスロットが上書きされた場合は、その変更を保護して再挑戦を中止する。[敗北画面](../../Assets/MyAsset/Runtime/UI/ExpeditionDefeat3D.cs)・[再挑戦の保存処理](../../Assets/MyAsset/Core/Save/ExpeditionRetry.cs)

```
セーブポイント使用時:
1. HP/MP/スタミナ全回復
2. セーブデータ書き出し
3. エリア内の敵リスポーン
4. ファストトラベルメニュー表示（開通済みポイント一覧）
```

## セーブデータ構造
```csharp
[Serializable]
public class SaveDataStore
{
    public string currentSavePointId;
    public string currentAreaId;
    public int playerLevel;
    public int[] statAllocation;        // STR, DEX, INT, VIT, MND, END
    public int currency;
    public float playTime;
    public Dictionary<string, SaveData> systemData; // ISaveable.SaveIdをキーに各システムのデータ

    // ISaveable実装例:
    // - EquipmentSystem → 装備中のアイテムID
    // - InventorySystem → 所持アイテムリスト
    // - MapDataManager → 訪問済みエリア・探索率
    // - FlagManager → フラグ状態（Section2以降）
}
```

## ファストトラベル

3D遠征では訪ねた転移地点を、ゲーム全体で一意の地点IDで同じセーブスロットのフラグに記録する。配置を移動したりシーン名を変えたりするときも、既存の地点IDは維持する。保存地点ではチェックポイントと訪問フラグを同じ書き込みで確定する。転移専用の地点では、メニューを開いた時点で訪問を記録し、次に通常保存するまでメモリに保持する。[地点IDと訪問記録](../../Assets/MyAsset/Runtime/World/ExpeditionFastTravel3D.cs)

区画が未ロードなら先に加算ロードし、同じ遠征の区画であることと着地点の床・空きを確認してから、登録世代を保った同じ騎士を配置する。中止した場合はその転移のためにロードした区画を解放する。通常の移動がその区画を要求した場合は、そのまま通常の遷移に利用する。移動した時点の持ち物と能力値を引き継ぐ。[3Dファストトラベル](../../Assets/MyAsset/Runtime/World/ExpeditionFastTravel3D.cs)

先読みした区画への転移が成立し、その区画が活動中のマップになった時点で、通常移動と同じ到達通知を一度送る。オートセーブ対象の区画なら、現在の資源で保存する。先読み中や中断時には通知しない。ロード済みで到達通知を送った区画に戻る場合は、ロード完了通知を再送しない。[区画の到達通知](../../Assets/MyAsset/Core/Streaming/LevelStreamingOrchestrator.cs)・[オートセーブ](../../Assets/MyAsset/Runtime/World/ExpeditionAutosave3D.cs)

```
1. SavePoint使用 → ファストトラベルメニュー表示
2. 開通済みSavePointを一覧表示
3. 選択 → LevelStreamingManager経由でエリア遷移
4. 遷移先SavePointの位置にプレイヤー配置
```

## 機能分解
| 機能名 | 説明 | テスト種別 | 優先度 |
|--------|------|-----------|--------|
| セーブデータ書出 | JSON or Binary でファイル保存 | EditMode | High |
| セーブデータ読込 | ファイルからの復元 | EditMode | High |
| HP/MP/スタミナ回復 | セーブポイント使用時の全回復 | EditMode | High |
| ファストトラベル | 開通済みポイント間の移動 | PlayMode | Medium |
| 敵リスポーン | セーブポイント使用時の敵再配置 | PlayMode | Medium |
| セーブスロット管理 | 複数セーブスロット | EditMode | Low |

## 設計メモ
- セーブ形式: JSON（開発中）→ バイナリ（リリース時）
- セーブデータのバージョニング対応（フィールド追加時の後方互換）
- 暗号化はリリース時に追加（開発中はプレーンテキスト）
