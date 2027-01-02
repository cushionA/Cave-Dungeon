# System: UISystem_Basic
Section: 1 — MVP

## 責務
基本HUD（HP/MP/スタミナ/通貨/ミニマップ）とメニュー画面の表示。

遠征の戦闘準備では、同じシーンで現在のセーブを扱える依頼元が一つあるときに「依頼」タブを表示する。依頼元は有効化・無効化時に登録を更新し、依頼の内容はタブを開いたときに読む。準備画面を開いたまま依頼元が切り替わると、タブと表示内容も切り替わる。[戦闘準備画面](../../Assets/MyAsset/Runtime/UI/ExpeditionLoadoutPanel3D.cs)

[HUD](../../Assets/MyAsset/Runtime/UI/ExpeditionHud3D.cs) と [戦闘準備](../../Assets/MyAsset/Runtime/UI/ExpeditionLoadoutPanel3D.cs) はどちらも UI Toolkit の `UIDocument` を使う。HP・MPや連携の待ち時間を戦いながら読めるようにする目的を引き継ぐ。現在の [常時表示](#3d遠征の常時表示) と [メニュー](#3d遠征のメニュー) は下記を参照。

## 履歴｜HUDとメニューを分ける初期案

### 依存
- 入力: DataContainer（HP/MP/スタミナ）、CurrencySystem、MapSystem
- 出力: UI表示更新

### コンポーネント構成
| コンポーネント | 責務 | MonoBehaviour? |
|--------------|------|---------------|
| HUDController | 常時表示UIの管理 | Yes |
| PlayerStatusBar | HP/MP/スタミナバー | Yes |
| CompanionStatusBar | 仲間のHP/MPバー（小型） | Yes |
| CurrencyDisplay | 通貨残高表示 | Yes |
| CooperationCooldown | 連携ボタンのクールダウンインジケータ | Yes |
| PauseMenu | ポーズメニュー | Yes |
| InventoryScreen | インベントリUI | Yes |
| EquipmentScreen | 装備変更UI | Yes |
| ShopScreen | ショップUI | Yes |
| LevelUpScreen | レベルアップ振り分けUI | Yes |

### HUDレイアウト
```
┌─────────────────────────────────────────────────────┐
│ [HP████████░░]  [MP████░░░░]  [STA████████]         │
│ [仲間HP████░░]  [仲間MP██░░]                        │
│                                                      │
│                                           [ミニマップ]│
│                                                      │
│                                                      │
│ [連携CD]  [スタンス:攻撃]              [$12,450]     │
└─────────────────────────────────────────────────────┘
```

### UI Toolkit vs uGUI
- HUD（常時更新）: uGUI（パフォーマンス優先）
- メニュー画面: UI Toolkit（レイアウト柔軟性優先）

### 機能分解
| 機能名 | 説明 | テスト種別 | 優先度 |
|--------|------|-----------|--------|
| HP/MP/スタミナバー | プレイヤー・仲間のステータス表示 | PlayMode | High |
| 通貨表示 | 残高のリアルタイム表示 | PlayMode | High |
| 連携クールダウン | 連携ボタンの使用可否表示 | PlayMode | High |
| ポーズメニュー | ゲーム一時停止+メニュー | PlayMode | Medium |
| インベントリ画面 | アイテム一覧・使用 | PlayMode | Medium |
| 装備変更画面 | 武器/盾/コア変更UI | PlayMode | Medium |
| ダメージ数字表示 | ヒット時のフローティングダメージ | PlayMode | Low |

### 設計メモ
- UIシーンはAdditive Loadでゲームシーンに重畳
- HPバーの更新はイベント駆動（毎フレームポーリングしない）
- スタミナバーは変動が速いため、SmoothDampで滑らかに追従

## 3D遠征のメニュー

タイトルのスロットと設定、ポーズ、消耗品ベルトのボタンは、動的に生成するときも[共通スキン](../../Assets/MyAsset/UI/ExpeditionMenuSkin.uss)の `expedition-menu-panel` の内側で `expedition-menu-button` を使う。文字と背景のコントラスト比は4.5以上とする。[タイトルの検証](../../Assets/Tests/PlayMode/ExpeditionTitle3DPlayTests.cs)と[ポーズ中の検証](../../Assets/Tests/PlayMode/ConsumableBeltPanel3DPlayTests.Pause.cs)は、画面に反映された文字色・背景色を使って判定する。

## 遠征メニュー

Esc／Start のポーズと Tab／View 長押しの戦闘準備は [同じ4ページ](../../Assets/MyAsset/UI/ExpeditionPreparationTabs.uxml) を使う。[操作と採用見本](../ui/DESIGN.md)・[入力の所有者](InputSystem.md)

- 装備で武器・盾・コアの候補にフォーカスすると現在の枠との差を表示する。消耗品ベルトは登録・交換・解除だけ。能力の振り分け、連携、依頼、号令もここから開く。
- アイテムは「すべて」「消耗品」「装備品」「大事なもの」。装備品は武器・盾・コア、大事なものは貴重品。所持数・装備・登録状態は閲覧中も更新する。並び順・お気に入り・説明の表示方式を維持し、消費や付け替えは行わない。
- ステータスは[二人の能力・戦術・連携・魔法と解放](SisterProgression.md)を選ぶ。現在の設定を表示し、変更は各編集画面で行う。設定タブはタイトルと共通の操作・音量・描画設定。
- 全体マップは呼び出した画面へ戻る。現在地セーブは従来の戦闘判定と保存地点に従う。セーブの読み直しや操作主体の交代で古い画面は閉じる。

## 3D遠征の常時表示

騎士の HP とシスターの MP は戦況判定の危険域（上限の30%以下）で、それぞれの欄に警告文と警告色を出す。

- 騎士と同行するシスターのHP・MPと状態効果、騎士のスタミナ、共有の所持金を現在の戦闘・保存データから表示する。シスターの表示は配置された本人を参照する。シスターの現在量は「MP」、補充に使う総MPは「予備」と表示し、紫のゲージと残量・上限で示す。共通テーマに同梱の Noto Sans JP を指定する。撤退中も表示を続け、連携案内を隠し、復帰までの秒数を切り上げて表示する。
- 探索号令は次に発令する命令名を表示する。装備中の連携は、無料で発動できる状態と、再び無料になるまでの残り秒数を表示する。
- 坑道の番人が参加している遭遇で騎士が闘技場に入ると、番人本人のHPと現在のフェーズ名を表示する。場外へ出たとき、撃破・中断・ロードで試行が終了したときに消える。[遠征HUD](../../Assets/MyAsset/Runtime/UI/ExpeditionHud3D.cs)
- 暁鐘遠征で番人を倒した後、同じ戦闘の敵が発射し、騎士に命中し得る弾が残っている間は、ボス欄のHPバーを隠して「番人撃破　残る攻撃に注意」と表示する。[危険の判定](../../Assets/MyAsset/Runtime/Combat/Projectile/ProjectileManager3D.Pending.cs)は着弾・消滅・反射や騎士の死亡で更新し、味方や別の戦闘の弾で表示を延長しない。

### 3D遠征の戦闘表示

[遠征シーン](../../Assets/Scenes/ExpeditionMock3DScene.unity)の騎士は、基礎の Animator で待機・歩行・空中・回避・ガードを切り替える。[身体ごとの技設定](../../Assets/MyAsset/Runtime/Character/CharacterActor3D.ActionMotions.cs)を優先し、指定のない技には技自身の設定を使う。[再生処理](../../Assets/MyAsset/Runtime/Animation/CharacterAnimationController.cs)が実行中の技の進み具合に合わせて基本姿勢に重ねる。以下は[仮素材](../../Assets/Animations/ExpeditionMock3D)の割り当て。時間は予備動作・攻撃判定または発動・硬直の順で秒単位。飛翔体は発射の後に着弾する。

| 操作・技 | 時間 | 画面上の区別と仮素材の制約 |
| --- | --- | --- |
| 剣の弱攻撃一段・二段 | 0.10 / 0.20 / 0.15 | 両段とも SwordAnticipation → SwordActive → SwordRecovery。段ごとの専用の振りは未設定 |
| 剣の弱攻撃三段 | 0.08 / 0.25 / 0.20 | 同じ剣の動きで判定と硬直が長い |
| 剣の強攻撃・溜め解放 | 0.30 / 0.25 / 0.30 | 剣の予備動作が長く、解放後に踏み込む。長押し中は予備動作の終端を保つ。専用の溜めループは未設定 |
| 盾を構えて弱攻撃 | 0.10 / 0.20 / 0.15 | 剣の動きを共用。ガードによる保護は予備動作から判定終了まで |
| 試作盾の固有技 | 0.10 / 0.20 / 0.15 | Guard → ShieldBashActive → Guard。左腕と上体を前へ出す。ガードを続けただけでは発生しない |
| 剣の固有技「踏み込み斬り」 | 0.08 / 0.25 / 0.20 | 両手持ちなどで剣の技を選んだときに発動。剣の振りを共用し、予備動作から踏み込む |
| 坑道の弩・追尾弾 | 0.55 / 0.10 / 0.35 | 弩は Crossbow、追尾弾は MagicBolt の予備動作・発射・復帰 |
| 火輪 | 0.85 / 0.15 / 0.45 | MagicCircle の詠唱・地面の範囲発動・復帰 |

- 剣を引いた姿勢と武器の光で溜めを示す。ゲージや溜めの文字は表示しない。最大になるとそのまま振り抜く。
- 騎士が受けた直近の防御結果を0.75秒表示する。通常ガードは水色の「ガード」、直前の防御に成功したときは金色の「ジャストガード」、崩れたときは赤い「ガード崩れ」。別のキャラの防御では上書きせず、溜め中も表示を続ける。
- 騎士の被弾姿勢は Flinch・GuardBreak・Knockback・WakeUp・Death の5種。入口の訓練相手と東橋の前衛には専用の被弾姿勢がない。騎士が攻撃して反応の出た敵は最大3体まで、頭上に「怯み」「ガード崩れ」「吹き飛び」「起き上がり」を行動状態に合わせて表示する。状態が終われば消し、撃破時だけ最後の位置に「撃破」を0.75秒残す。アーマーで耐えた相手に怯み表示は出さない。
- [技の再生テスト](../../Assets/Tests/PlayMode/ExpeditionActionAnimationMockPlayTests.cs)では試作盾の攻撃判定前後の左腕の角度、硬直時の復帰と命中回数を照合する。[戦闘表示テスト](../../Assets/Tests/PlayMode/ExpeditionMock3DScenePlayTests.NavigationHud.cs)では防御結果の切り替え、溜め中の防御結果の表示、訓練相手と前衛が同時に異なる被弾状態にある場合を扱う。

### 3D遠征の案内と転移

- ボス名・フェーズ・HP とバーは周回欄の下に配置する。暁鐘の後に次周ボタンや保存案内が出た場合も、周回欄の下端に合わせて位置を調整する。ミニマップが表示されている間はその幅と余白を空ける。詳細は[地図設計](MapSystem.md)を参照。
- シスターへの会話操作と近くの進行条件が重なる場合、上段に進行条件、下段に現在の操作対象と割り当てを表示する。操作対象の判定と長押し開始時の対象は変えない。
- 転移先と閉じるボタンには共通のメニュー配色を使う。選択行は左の太い枠と太字で示し、移動中は選択できない転移先を暗くする。

## 3D遠征の部隊戦況・動的HUDと非レーダー通知（#684）

通常探索（召喚 1〜4体）は「個体管理」、総力戦（召喚 5体以上）は「戦線管理」として、操作体系（騎士の 3D アクション＋4 つの簡易号令）を変えずに情報の粒度だけを自動で切り替える。全体仕様・5 段階判定表・レイアウト遷移図・禁止アンチパターンは専用設計書 [部隊戦況視認性・動的HUD](BattlefieldVisibility.md) を参照。[戦況評価モデル](../../Assets/MyAsset/Core/AI/Summon/BattlefieldSituationModel.cs)・[戦況HUD接続](../../Assets/MyAsset/Runtime/UI/ExpeditionHud3D.Battlefield.cs)・[3D演出と音響](../../Assets/MyAsset/Runtime/UI/BattlefieldPresentation3D.cs)

- **ミニマップ非レーダーの原則**: ミニマップ（[地図表示](../../Assets/MyAsset/Runtime/UI/ExpeditionWorldMap3D.Minimap.cs)）は地形・現在地・探索ピンのみに限定し、敵味方の常時レーダー表示は行わない。
- **動的 HUD レイアウトと戦闘中固定**:
  - 通常探索（1〜4体）: 左上 HUD（[ExpeditionHud.uxml](../../Assets/MyAsset/UI/HUD/ExpeditionHud.uxml)）の `hud-squad-panel` に個体別のミニ HP バー（最大 4 行）を表示する。画面端の危機シグナルは原則オフとし、3D 空間音と副官報告で伝える。
  - 総力戦（5体以上）: 召喚中の「切り札（`SummonRole.Apex`）」を独立枠（`hud-apex-slot`）へ昇格し、部隊枠はプレイヤーの号令・任務グループ（防衛組／攻撃組／追従組／支援・探索組）による最大 4 枚の戦線カードへ集約する。カード内の常時表示は「任務名・生存数（例 `3/5`）・戦線状態色」の 3 点に絞る。
  - **レイアウト固定**: 総力戦 HUD へ切り替わった後は、戦闘中に生存数が 4 体以下になっても戦闘終了まで総力戦レイアウトを維持し、視線迷子を防ぐ。
  - **オンデマンド詳細表示**: 号令ボタン長押し中（[入力判定](../../Assets/MyAsset/Runtime/Input/PlayerCharacterInput3D.FieldOrders.cs)）のみ `hud-squad-details` を展開し、各個体のロール内訳と HP を表示する。
- **戦線状態 5 段階と非レーダー 4 層通知**:
  - 単純な HP 割合だけでなく「直近数秒の損耗速度」「防衛地点への敵突破」「シスターの近接援護有無」を総合して `安定 / 劣勢 / 危機 / 崩壊 / 回復` の 5 段階を判定する。
  - 3D 空間シンボル: 「ここを守れ」発令地点に青い防衛旗を立て、劣勢・危機で傾き、崩壊で倒れる。
  - 3D 空間オーディオ: 劣勢・危機・崩壊は対象戦線の 3D 座標から、号令受理・回復は 2D で [音出力チャンネル](../../Assets/MyAsset/Runtime/Audio/ExpeditionAudioChannelSource.cs)（`Expedition.mixer` の `SoundEffects`）経由で再生する。
  - 号令受理表示: `GameEvents.OnFieldOrderReceipt` の騎士発令分（`FieldOrderIssuer.Player`）のみを集計し、号令欄直下（`hud-order-receipt`）へ「ここを守れを受理 2体」等を短時間表示する。
- **敵攻撃予告との完全分離（色・形・動き）**:
  - 敵の攻撃予告（[ProjectileLockWarningHud3D](../../Assets/MyAsset/Runtime/UI/ProjectileLockWarningHud3D.cs)）は **赤・鋭角アーク・中心へ収束**。
  - 味方部隊の危機通知（`hud-crisis-edges`）は総力戦の危機・崩壊時のみ **同時最大 2 件** 表示し、**琥珀色・丸型の旗／盾アイコン・一定リズム脈動**（崩壊時は一瞬の強いフラッシュ）として誤認を防ぐ。
- **シスター副官報告の制御**:
  - 優先度は `シスター自身の危機 ＞ 戦線の崩壊 ＞ 戦線の危機 ＞ ギミック・目標進捗`。同一部隊・同一状態の報告にはクールタイム（既定 10 秒、8〜12 秒帯）を設け、報告時は画面上部（`hud-adjutant-report`）に 1 行の短文テロップを併記する。シスター撤退中は話者名なしのシステム戦況通知へフォールバックし、将来の他話者差し替えにも対応する。
- **検証**: [戦況評価 EditMode テスト](../../Assets/Tests/EditMode/BattlefieldSituationModelTests.cs)・[戦況HUD PlayMode テスト](../../Assets/Tests/PlayMode/ExpeditionBattlefieldHud3DPlayTests.cs)。定量目標は危機部隊特定 1 秒未満・方向正答率 90% 以上・敵攻撃予告との混同率 5% 未満・同時危機通知最大 2 件。
