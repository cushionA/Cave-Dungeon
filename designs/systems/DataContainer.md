# System: DataContainer
Section: 1 — MVP

## 責務
`SoACharaDataDic` はキャラクターデータを管理する。SourceGenerator が密な列を生成し、`SoACharaDataDic` がアクセスと更新を公開する。

## 依存
- 入力は `CharacterInfo`（ScriptableObject）と3Dのキャラクター登録。
- アクターキーから行を引き、用途に応じて列の参照か値のスナップショットを取得する。

## アクターキー

`ActorObjectKeys` は生存中の `GameObject` の `EntityId` 全体を辞書のキーに使い、最初の取得時に `-1` から降順に整数を割り当てる。同じオブジェクト上の `CharacterActor3D` と `DamageReceiver` はその整数を共有する。最後の保持コンポーネントの破棄時に対応を解除する。[ActorObjectKeys](../../Assets/MyAsset/Runtime/Character/ActorObjectKeys.cs)

同じオブジェクトを無効化して再有効化すると、整数キーを保ったまま `ActorRef.Generation` が新しくなる。`ActorRef.Hash` とアクセサの `int hash` にはこの整数キーが入る。アクターキーの有効範囲は実行中のセッション内で、登録をまたぐ参照には世代付きの `ActorRef` を使う。[ActorRef](../../Assets/MyAsset/Core/Common/ActorRef.cs)

## コンポーネント構成
| コンポーネント | 責務 | MonoBehaviour? |
|--------------|------|---------------|
| SoACharaDataDic | 生成ストレージへのアクセスと素体値の保管 | No |
| SoACharaDataStorage | キャラデータを列に並べる生成ストレージ | No |
| ContainerSettingAttribute | SourceGenerator用マーカー属性 | No |
| SoASourceGenerator | コンテナ・アクセサ自動生成 | No (Analyzer DLL) |

## インタフェース
```csharp
ref CharacterResources GetResources(int hash);
ref CharacterVitalLimits GetVitalLimits(int hash);
ref CharacterStaminaRecovery GetStaminaRecovery(int hash);
CharacterVitals GetVitals(int hash);
void SetVitals(int hash, in CharacterVitals vitals);
ref readonly CombatValues GetCombatValues(int hash);
ref readonly StatusEffectDefenseProfile GetStatusDefense(int hash);
CombatStats GetCombatStats(int hash);
void SetCombatStats(int hash, in CombatStats combat);
ActorCombatSummary GetActorCombatSummary(int hash);
ref CharacterFlags GetFlags(int hash);
ref MoveParams GetMoveParams(int hash);
ref EquipmentStatus GetEquipmentStatus(int hash);
bool TryGetValue(int hash, out int index);
```

`SoACharaDataDic.Compat.cs` には3Dでも使う資源・装備・状態の読み書きがある。`GetPlanarPosition` は [CharacterSpatialTable](../../Assets/MyAsset/Core/Spatial/CharacterSpatialTable.cs) に採取済みの足元の XZ を返す。遭遇の観測で参加者だけを再採取した場合、非参加者の行は次の固定更新まで前の値を維持する。[観測と位置の同期試験](../../Assets/Tests/PlayMode/CharacterSpatialSync3DPlayTests.cs)

呼び出し側は `GameManager.Data` から [SoACharaDataDic のアクセサ](../../Assets/MyAsset/Core/DataContainer/SoACharaDataDic.Compat.cs) を使う。登録・解除の入口は [GameManager](../../Assets/MyAsset/Runtime/GameManager.cs) を参照する。

`CharacterResources` は現在のHP・MP・スタミナ・アーマーを持つ。上限とレベルは `CharacterVitalLimits`、スタミナ回復の設定は `CharacterStaminaRecovery` に分ける。被弾や行動の消費は現在値を変更する。装備や成長で複数の列を更新する場合は `SetVitals` を使う。保存と再計算では従来の `CharacterVitals` の値を受け渡す。

`SetCombatStats` は戦闘値、状態異常耐性、AI向けの要約を同じ行に確定する。攻撃とガードは戦闘値、状態異常の適用は耐性、AIの観測は戦闘要約を読む。

素体の `CharacterBaseStats` は、アクターキーを使って SoA の外の `Dictionary<int, CharacterBaseStats>` へ保管する。登録・装備変更・成長で素体全体を参照し、その後の攻撃や道具の計算には、登録時と素体更新時に列へ確定した攻撃値・能力値を使う。素体の更新後、行の詰め替えと同じキーでの再登録を経ても両方の値を正しい個体から取得できることを確認する。[行の詰め替えと同じキーでの再登録のテスト](../../Assets/Tests/EditMode/DataContainerSoACoreTests.cs)

## 列のサイズ

Unity 6000.6.8f1 の Linux Editor で `UnsafeUtility.SizeOf<T>()` を実行し、構造体の型サイズを測った。対象は `DataContainerSoACoreTests.CharacterColumns_SizeOf_KeepsCurrentResourcesAndCombatValuesSmallerThanSnapshots`。同じ全 EditMode 実行では2,260件が成功し、失敗0件、明示スキップ1件だった。 [計測テスト](../../Assets/Tests/EditMode/DataContainerSoACoreTests.cs)

| 受け渡しに使う型 | 生成列に置く型 |
|---|---|
| `CharacterVitals` 44 B | 現在値 `CharacterResources` 16 B、上限とレベル `CharacterVitalLimits` 20 B、回復設定 `CharacterStaminaRecovery` 8 B |
| `CombatStats` 292 B | 戦闘値 `CombatValues` 104 B、状態異常耐性 `StatusEffectDefenseProfile` 188 B |
| `CharacterBaseStats` 428 B | 素体の攻撃値・能力値 `CharacterInnateCombatInputs` 52 B |

## データフロー
```
CharacterInfo (SO) → GameManager.RegisterCharacter → GameManagerCore → SoACharaDataDic
                                                                         ↓
各システム → アクターキーで GameManager.Data のアクセサを呼ぶ → ref return
```

## 機能分解
| 機能名 | 説明 | テスト種別 | 優先度 |
|--------|------|-----------|--------|
| SoAコンテナ生成 | SourceGeneratorでコンテナクラス自動生成 | EditMode | High |
| アクター行の登録・削除 | Add/Remove + swap-back | EditMode | High |
| ref returnアクセス | 各構造体へのO(1)参照取得 | EditMode | High |
| TryGetValue | 存在チェック付きアクセス | EditMode | High |
| Dispose | UnsafeListのメモリ解放 | EditMode | Medium |

## Native データの借用と解放

通常の AI 判断は引き続き同期実行する。生成した列の `ref` と整数インデックスはその場で使い切る。登録、削除、コールバック、次の固定更新をまたぐときは世代付きの `ActorRef` から引き直す。返却済みの C# の `ref` 自体を失効させることはできないため、生成器が公開する列ビューやハッシュ検索をゲームから直接呼ばない。CI の `CS-DATA-002` で生成型の参照を [SoACharaDataDic](../../Assets/MyAsset/Core/DataContainer/SoACharaDataDic.cs) に限定する。

ジョブで同じ観測を読む場合は、メインスレッドで [BorrowObservedActors](../../Assets/MyAsset/Core/DataContainer/SoACharaDataDic.ObservationLease.cs) を使う。借用は同じ固定更新内で1つとし、`using` で返却する。

1. 観測済みで登録世代が一致する個体の `AIActorObservation` を、現在の SoA 行順で `Allocator.TempJob` の専用配列にコピーする。未観測・世代違いの行は無効な `ActorRef` を持つ既定値となる。ジョブはそれらの行を読み飛ばす。観測コンテキスト、GameObject、攻撃定義、効果配列は渡さない。
2. 借用中は追加・同一キーの再設定・削除を登録表や空間表が変わる前に拒否する。既存列の値更新はコピーへ波及しない。複数のジョブは `Schedule` の順につなぎ、読み取り専用配列を渡す。配列をジョブ外に保管せず、結果用配列は借用を返すまで生存させる。
3. 返却時は最後の `JobHandle.Complete()`、専用配列の解放、行の移動許可の順で処理する。所有者の破棄時も先に借用を返し、最後に生成ストレージを解放する。古い借用は再取得後も無効で、参照すると `ObjectDisposedException` になる。[寿命と実ジョブのテスト](../../Assets/Tests/EditMode/NativeObservationLeaseTests.cs)

生成器の固定容量は1〜10,000行。負数やゼロはネイティブメモリを確保する前に拒否する。ロックされた生成器の `MakePrimeSizeBucket` には固定長の素数表を置く `stackalloc` がある。行数に応じて増えるのは列・ハッシュ表・管理配列の容量で、1万行は生成器の上限。この検証はゲーム全体を Jobs や Burst で動かしたという意味ではない。

## 設計メモ
- 生成対象の定義は [SoACharaDataDic の ContainerSetting](../../Assets/MyAsset/Core/DataContainer/SoACharaDataDic.cs) を参照する。SourceGenerator は [manifest](../../Packages/manifest.json) の `com.zabuton.container-pack` に同梱される。解決済みのリビジョンは [packages-lock.json](../../Packages/packages-lock.json)、ゲーム側の `ODC.ContainerPack.Runtime` 参照は [Game.Core.asmdef](../../Assets/MyAsset/Core/Game.Core.asmdef) で確認する。
- UnsafeList<T>を使用するためUnity.Collections依存
- swap-back削除は同じフレーム内でも既存の行番号を変更する。
