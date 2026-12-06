# System: DataContainer
Section: 1 — MVP

## 責務
SoACharaDataDicを中核とするキャラクターデータの一元管理。SourceGeneratorにより情報クラスからSoAコンテナ・アクセサを自動生成する。

## 依存
- 入力は `CharacterInfo`（ScriptableObject）と 2D・3D 共通のキャラクター登録。
- 出力: ハッシュベースO(1)データアクセス（ref return）

## コンポーネント構成
| コンポーネント | 責務 | MonoBehaviour? |
|--------------|------|---------------|
| SoACharaDataDic | キャラデータのSoAコンテナ（自動生成） | No |
| ContainerSettingAttribute | SourceGenerator用マーカー属性 | No |
| SoASourceGenerator | コンテナ・アクセサ自動生成 | No (Analyzer DLL) |

## インタフェース
```csharp
ref CharacterVitals GetVitals(int hash);
ref readonly CombatStats GetCombatStats(int hash);
void SetCombatStats(int hash, in CombatStats combat);
ActorCombatSummary GetActorCombatSummary(int hash);
ref CharacterFlags GetFlags(int hash);
ref MoveParams GetMoveParams(int hash);
ref EquipmentStatus GetEquipmentStatus(int hash);
bool TryGetValue(int hash, out int index);
```

呼び出し側は `GameManager.Data` から [SoACharaDataDic のアクセサ](../../Assets/MyAsset/Core/DataContainer/SoACharaDataDic.Compat.cs) を使う。登録・解除の入口は [GameManager](../../Assets/MyAsset/Runtime/GameManager.cs) を参照する。

`SetCombatStats` は戦闘値とAI向けの要約を同時に確定する。装備や成長の再計算はこの経路を使う。AIは登録済み個体の要約を取得し、観測に必要な値を保持する。

## データフロー
```
CharacterInfo (SO) → GameManager.RegisterCharacter → GameManagerCore → SoACharaDataDic
                                                                         ↓
各システム → GameManager.Data のハッシュベースアクセサ → ref return
```

## 機能分解
| 機能名 | 説明 | テスト種別 | 優先度 |
|--------|------|-----------|--------|
| SoAコンテナ生成 | SourceGeneratorでコンテナクラス自動生成 | EditMode | High |
| ハッシュ登録・削除 | Add/Remove + swap-back | EditMode | High |
| ref returnアクセス | 各構造体へのO(1)参照取得 | EditMode | High |
| TryGetValue | 存在チェック付きアクセス | EditMode | High |
| Dispose | UnsafeListのメモリ解放 | EditMode | Medium |

## 設計メモ
- 生成対象の定義は [SoACharaDataDic の ContainerSetting](../../Assets/MyAsset/Core/DataContainer/SoACharaDataDic.cs) を参照する。SourceGenerator は [manifest](../../Packages/manifest.json) の `com.zabuton.container-pack` に同梱される。解決済みのリビジョンは [packages-lock.json](../../Packages/packages-lock.json)、ゲーム側の `ODC.ContainerPack.Runtime` 参照は [Game.Core.asmdef](../../Assets/MyAsset/Core/Game.Core.asmdef) で確認する。
- UnsafeList<T>を使用するためUnity.Collections依存
- swap-back削除のため、indexはフレーム内でのみ有効（キャッシュ禁止）
