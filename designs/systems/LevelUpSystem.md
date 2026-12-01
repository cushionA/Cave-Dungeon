# System: LevelUpSystem
Section: 1 — MVP

## 責務
経験値蓄積、レベルアップ判定、能力値振り分けUI。レベルアップ時にステータスポイントを獲得し、プレイヤーがビルド方向を決定する。

## 依存
- 入力: EnemySystem（経験値獲得）、DataContainer
- 出力: レベルアップ、能力値更新、OnLevelUp/OnExpGainedイベント

## 共通能力値の契約（DF-01）

プレイヤー・敵・仲間・召喚キャラは、同じ登録入力から共有データを生成する。

| データ | 意味 | 更新責任 |
|--------|------|----------|
| CharacterBaseStats | 素体の最大HP/MP/SP/アーマー、回復設定、属性攻防、移動設定、素の能力フラグ、基礎6能力 | CharacterInfoから登録時に転記する再計算原本 |
| CharacterGrowth | レベルと追加配分した6能力 | 成長処理・読み込み・敵設定などの入力元が共通更新APIへ渡す |
| CharacterVitals / CombatStats / MoveParams / CharacterFlags | 行動・被弾・移動・UI・AIが使う値 | 登録・導出処理と各ゲーム処理 |

基礎6能力と配分6能力は別々に保持し、合計は共有データの `GetAttributes` から取得する。基礎最大HP/MPは、素体の基礎VIT/MNDを含めて作者が設定する値であり、基礎6能力を追加しただけで再加算しない。既存実装の成長式「配分VIT×10を最大HPへ、配分MND×5を最大MPへ」を共通計算へ移す。STR/DEX/INT/ENDによる攻防・重量・回復等の式はDF-02/03で扱う。

新規登録は導出した最大値まで満タンにし、基礎値・成長入力・利用値・各システムの登録を済ませてから登録通知を発行する。成長の再反映は毎回基礎値から計算し、現在HP/MP/SP/アーマーと位置を維持する。最大値を下げた場合だけ現在値を新上限へ制限し、増加による無料回復は行わない。成長入力と利用値の書き込み後に能力値変更を通知する。

プール再取得はCharacterInfoから同じ初期値を作り直す。成長を保持して再生成する呼び出し元は、保存した成長入力を明示して登録する。敵に経験値・ポイント配分を必須にせず、共通の成長入力だけを受け付ける。

`LevelUpLogic` は経験値・未配分ポイント・配分操作・保存を担当し、`Growth` で共通入力を公開する。3Dの騎士は `PlayerProgression3D` が保存済みの成長を `GameManager.ApplyCharacterGrowth` に渡し、プレイヤーの再登録とセーブ読み込み時にも反映する。`statCaps` は追加配分値に適用する。[成長の接続](../../Assets/MyAsset/Runtime/Character/PlayerProgression3D.cs)

## 恒久能力の保存

`PlayerProgression3D` が付いた遠征の騎士は、`CharacterStatsSystem.GrantAbilityFlags` で得た恒久能力を進行中のセーブ状態に記録する。現在の騎士が再登録されると、保存から復元した恒久能力を素体と装備の能力に合成する。旧スロットには恒久能力の記録がないため、空として読み込む。スロットのロードを確定してから現在の騎士に反映する。[恒久能力の保存](../../Assets/MyAsset/Core/Save/PermanentPlayerAbilities.cs)

## コンポーネント構成
| コンポーネント | 責務 | MonoBehaviour? |
|--------------|------|---------------|
| LevelUpLogic | 経験値・レベル・ポイント配分をセーブスロットごとに管理 | No（GameManager保持） |
| PlayerProgression3D | 発見と撃破の報酬を受け、騎士に成長を反映 | Yes |
| ExpeditionLoadoutPanel3D | 経験値・残りポイントの確認と能力値配分 | Yes |

## レベルアップフロー
発見地点に固有のIDと経験値を設定する。最初に通過したときに加算し、受け取り済みのIDを保存する。敵の経験値は倒された個体の登録世代ごとに一度、騎士または指定した同行者・召喚の撃破に付与する。必要経験値に達したらレベルが上がり、1レベルにつき3ポイントを獲得する。経験値と配分を次周へ持ち越し、発見地点の受け取りは次周で再開する。[探索報酬](../../Assets/MyAsset/Runtime/World/ExplorationExperience3D.cs)・[撃破報酬](../../Assets/MyAsset/Runtime/World/DefeatExperience3D.cs)

## 能力値振り分け
3Dのプレイヤー操作中に Tab／LT で「戦闘準備」を開き、「能力値」で残りポイントを確認する。配分ボタンを押すたびに1ポイントを使用し、騎士の有効能力値を再計算する。[成長画面](../../Assets/MyAsset/Runtime/UI/ExpeditionLoadoutPanel3D.cs)

### 能力値→ステータス影響（Common_Section1 §6準拠）
- STR → 物理攻撃力, 光攻撃力(部分), 最大重量上限
- DEX → 物理攻撃力(部分), 闇攻撃力(部分)
- INT → 火攻撃力, 雷攻撃力, 光(部分), 闇(部分), 最大MP
- VIT → 最大HP, 物理防御
- MND → 最大MP(部分), 魔法防御, 状態異常耐性
- END → 最大スタミナ, スタミナ回復速度, 最大重量上限(部分)

## 経験値テーブル
- 現在の次レベル必要量は `現在レベル × 100`。
- 最大レベルは `LevelUpConfig.maxLevel` で設定する。

## 機能分解
| 機能名 | 説明 | テスト種別 | 優先度 |
|--------|------|-----------|--------|
| 経験値蓄積 | 発見・敵撃破からのEXP加算と二重受け取り防止 | PlayMode | High |
| レベルアップ判定 | 累計EXP vs テーブル | EditMode | High |
| 能力値振り分け | ポイント割り当てとステータス再計算 | EditMode | High |
| 振り分けUI | 3D戦闘準備パネルでポイント配分 | PlayMode | Medium |
| ステータス再計算 | 能力値変更→全ステータス更新 | EditMode | Medium |

## 設計メモ
- リスペック（振り直し）は対象外（Section3以降で検討）
- 仲間AIの成長同期は別途設計する。
