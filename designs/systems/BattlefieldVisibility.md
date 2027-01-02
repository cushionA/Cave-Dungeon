# 3D 遠征の部隊戦況視認性・動的 HUD・非レーダー通知（BattlefieldVisibility）

> 対象: 3D 遠征（通常探索 1〜4 体／総力戦 5 体以上）
> 関連 Issue: [#684](https://github.com/cushionA/Cave-Dungeon/issues/684)

## 暁鐘遠征での表示

野営地の[通常召喚](SummonSystem.md#暁鐘遠征の通常召喚)は全隊で総コスト16〜40。複数隊では、隊番号ごとに生存数／出撃数、現在の命令、選択中の宛先を表示する。全滅しても隊番号を詰めない。複数の防衛地点のうち、旗は選択した隊の地点を優先し、敵侵入は各隊で判定する。召喚が0体なら部隊欄を隠す。「全隊」への一度の号令では、受理人数を隊をまたいで合算する。発令後も隊ごとに命令を変更・解除できる。探索号令と集団戦のどちらも入力側と同じ宛先の応答を使い、地点防衛の旗は指定した床の移動に追従する。[南門の封印戦](TotalWarPurification.md#暁鐘遠征の南門)では、上部の目標欄に封印状態と撤退先を示す。敵だけが自陣奥の魔法陣にいる間は封印崩壊までの残り秒数を表示する。崩壊後は自陣奪還で増援を止められることと、核破壊で勝てることを併記する。高台に立っただけで警報は出さない。

## 責務とコア設計思想

3D 空間で骸骨騎士のアクション操作とシスター連携・召喚指揮を同時に行う際、画面外（側道・橋・高台など）に送った召喚部隊の状態変化を **カメラを回さず 1 秒未満で直感的に把握できる** ことを目的とする。

- **通常探索＝個体管理／総力戦＝戦線管理**: 操作体系（騎士の 3D アクション＋4 つの簡易号令）は一切変えず、戦闘規模に応じて情報の粒度だけをシームレスに切り替える。
- **主役の維持（非 RTS 化）**: 総力戦でも RTS 化せず、常に骸骨騎士のアクション・ジャストガード・連携を決定打とする。
- **ミニマップの制約（非レーダー）**: ミニマップ（[地図表示](../../Assets/MyAsset/Runtime/UI/ExpeditionWorldMap3D.Minimap.cs)）は地形・現在地・探索ピンのみに限定し、敵味方の常時レーダー表示は行わない。
- **シスター副官の役割**: シスターを戦闘支援 AI 兼「プレイヤーと召喚部隊をつなぐ副官（戦況伝達インターフェース）」として位置づける。シスター撤退中は話者名なしのシステム戦況通知へフォールバックし、将来の話者追加にも差し替え可能な構造とする。

## 非レーダー 4 層通知と 5 段階の戦線状態

画面外の戦況は「3D 空間オーディオ」「シスター副官報告＋1 行テロップ」「3D 空間シンボル（防衛旗）」「危機限定の画面端シグナル」の 4 層で段階的に伝達する。

戦線状態は単純な HP 割合だけでなく、**直近数秒（既定 4 秒窓）の損耗速度・防衛地点の敵突破（足止め失敗）・シスターの近接援護有無** を総合して 5 段階で判定する。

| 戦線状態 (`FrontlineState`) | 判定イメージ | HUD・3D 空間の表現 | 画面端シグナル | 聴覚（3D 空間音・副官） |
|---|---|---|---|---|
| **安定 (`Stable`)** | 損耗軽微・戦線維持 | 部隊カード通常表示・防衛旗直立 | なし | 通常戦闘音のみ |
| **劣勢 (`Pressured`)** | 損耗加速・押し込まれ | カード枠点滅・防衛旗が傾く | なし | 盾が軋む音・被弾の 3D 立体音 |
| **危機 (`Crisis`)** | 突破発生・壊滅寸前 | カードが琥珀色に脈動 | 琥珀色の丸型旗／盾アイコン（総力戦時・最大 2 件） | 警告 SE＋シスターの短文報告＋テロップ |
| **崩壊 (`Collapsed`)** | 部隊全滅・戦線決壊 | カード暗転・防衛旗が折れる | 崩壊方向へ一瞬の強いフラッシュ | 崩壊 SE＋シスターの悲鳴・報告＋テロップ |
| **回復 (`Recovered`)** | 立て直し完了 | カードが一瞬白／緑に光る | なし | 短い 2D 回復完了 SE |

### 敵の攻撃予告との完全分離ルール

乱戦時の周辺視野で誤認（無意味なジャストガード誘発など）を防ぐため、色・形・動きの 3 要素を完全に分離する。

| 対象 | 色 | 形状 | モーション |
|---|---|---|---|
| **敵の攻撃予告（騎士向け）**（[`ProjectileLockWarningHud3D`](../../Assets/MyAsset/Runtime/UI/ProjectileLockWarningHud3D.cs)） | 赤 | 鋭角なアーク（弧） | 画面外から中心へ迫る（収束） |
| **味方部隊の危機（救援向け）**（`hud-crisis-edges`） | 琥珀色（黄橙） | 丸型の旗／盾アイコン | 画面端で一定リズムで脈動（崩壊時は一瞬のフラッシュ） |

### シスター副官報告の制御ルール

- **優先度 (`AdjutantReportPriority`)**: `シスター自身の危機 ＞ 戦線の崩壊 ＞ 戦線の危機 ＞ ギミック・目標進捗`。
- **連呼防止**: 同一部隊・同一状態の報告にはクールタイム（既定 `10 秒`、設計帯 `8〜12 秒`）を設け、音声飽和を防ぐ。
- **視認性補完**: 聴覚依存を避けるため、報告時は画面上部（`hud-adjutant-report`）に 1 行の短文テロップ（例：「防衛線が崩れます！」）を併記する。

## 部隊規模（1〜40 体）対応の動的 HUD 仕様

```mermaid
flowchart LR
    Explore["通常探索 HUD\n召喚 1〜4体: 個体別ミニHP最大4行\nエッジ危機通知オフ"]
    TotalWar["総力戦 HUD\n召喚 5体以上: 任務カード最大4枚\n＋切り札独立枠＋エッジ危機最大2件"]
    Details["オンデマンド詳細展開\n号令ボタン長押し中のみ表示"]

    Explore -->|"同時召喚 5体以上"| TotalWar
    TotalWar -->|"戦闘中は生存4体以下でも\nレイアウト固定"| TotalWar
    TotalWar -->|"戦闘終了（非交戦）"| Explore
    Explore -.->|"号令長押し"| Details
    TotalWar -.->|"号令長押し"| Details
```

- **任務・戦線カードへの集約（最大 4 枚）**: 7 ロールを 7 枠に並べず、カメラ回転で破綻しやすい左右座標分類も避け、プレイヤーの号令・任務グループ（①防衛組／②攻撃組／③追従組／④支援・探索組）へ自動集約する。
- **カード内常時表示の 3 要素**: 「何の組か（任務名／アイコン）」「生存数（例 `3/5`）」「戦線状態色」の 3 点のみに制限する。
- **切り札（`SummonRole.Apex`）の独立昇格**: 総力戦 HUD で召喚中の切り札は独立枠（`hud-apex-slot`）へ昇格し、通常カード枠から分離して把握しやすくする。
- **レイアウト固定**: 総力戦 HUD へ切り替わった後は、戦闘中に生存数が 4 体以下になっても戦闘終了（非交戦化）まで総力戦レイアウトを維持する。
- **オンデマンド詳細表示**: 号令ボタン長押し中（[`PlayerCharacterInput3D.FieldOrders.cs`](../../Assets/MyAsset/Runtime/Input/PlayerCharacterInput3D.FieldOrders.cs)）のみ `hud-squad-details` を展開し、ロール内訳と個体 HP を表示する。
- **号令受理フィードバック**: `GameEvents.OnFieldOrderReceipt` の騎士発令分（`FieldOrderIssuer.Player`）のみを集計し、号令欄直下（`hud-order-receipt`）に「ここを守れを受理 2体」等を短時間表示する。

## コンポーネント構成

| クラス / アセット | 層 | 責務 |
|---|---|---|
| [`BattlefieldSituationModel.cs`](../../Assets/MyAsset/Core/AI/Summon/BattlefieldSituationModel.cs) | `Game.Core` | `BattlefieldSituationTracker`・5 段階戦線状態・動的 HUD レイアウトロック・エッジ危機通知（最大 2 件）・副官報告キューとクールタイム |
| [`ExpeditionSquad.cs`](../../Assets/MyAsset/Core/AI/Summon/ExpeditionSquad.cs) | `Game.Core` | 種 ID からの `SummonRole` 解決・総力戦切り札判定の補助 |
| [`EncounterCombat3D.cs`](../../Assets/MyAsset/Runtime/AI/EncounterCombat3D.cs) | `Game.Runtime` | 防衛地点・敵突破・号令任務割り当てスナップショットの提供 |
| [`PlayerCharacterInput3D.FieldOrders.cs`](../../Assets/MyAsset/Runtime/Input/PlayerCharacterInput3D.FieldOrders.cs) | `Game.Runtime` | 号令ボタン長押し状態（オンデマンド詳細展開トリガ）の公開 |
| [`ExpeditionHud3D.Battlefield.cs`](../../Assets/MyAsset/Runtime/UI/ExpeditionHud3D.Battlefield.cs) | `Game.Runtime` | `BattlefieldSituationTracker` の毎フレーム更新・UI Toolkit 要素へのゼロアロケーション反映 |
| [`BattlefieldPresentation3D.cs`](../../Assets/MyAsset/Runtime/UI/BattlefieldPresentation3D.cs) | `Game.Runtime` | 3D 防衛旗（直立／傾斜／倒壊）と 2D／3D 分離のミキサー経由オーディオ再生 |
| [`ExpeditionHud.uxml`](../../Assets/MyAsset/UI/HUD/ExpeditionHud.uxml) / [`ExpeditionHud.uss`](../../Assets/MyAsset/UI/HUD/ExpeditionHud.uss) | UI | `hud-squad-panel`・`hud-apex-slot`・`hud-squad-details`・`hud-order-receipt`・`hud-crisis-edges`・`hud-adjutant-report` |

## 定量目標・アンチパターンチェックリスト・テスト

- **UX 定量目標（暫定）**: 危機部隊の特定時間（中央値）`1 秒未満`／危機方向の正答率 `90% 以上`／敵攻撃予告との混同率 `5% 未満`／同時危機通知 `最大 2 件`。
- **禁止アンチパターン**:
  - 全員分の HP バーを常時並べる／7 ロールすべての空枠を常時表示する
  - 味方全員の壁越しシルエットやエッジマーカーを常時表示する
  - 敵の攻撃予告と味方の危機通知を「色だけ」で区別する
  - 総力戦の途中で生存数が減った瞬間に HUD レイアウトを切り替える
- **テスト**:
  - EditMode: [`BattlefieldSituationModelTests.cs`](../../Assets/Tests/EditMode/BattlefieldSituationModelTests.cs)
  - PlayMode: [`ExpeditionBattlefieldHud3DPlayTests.cs`](../../Assets/Tests/PlayMode/ExpeditionBattlefieldHud3DPlayTests.cs)
- **関連仕様**: [基本画面・HUD](UISystem_Basic.md)・[3D の戦闘・個体 AI・指揮のデータフロー](AIDataFlow3D.md)・[召喚 7 ロール体系](SummonSystem.md)・[GDD](../game-design.md)
