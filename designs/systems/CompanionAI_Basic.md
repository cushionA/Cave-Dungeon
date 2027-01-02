# System: CompanionAI_Basic
Section: 2 — AI・仲間・連携

## 責務

3D遠征でのシスターの追従、戦術の切り替え、連携とMP管理を扱う。召喚魔物の編成と指揮は[召喚システム](SummonSystem.md)を参照。

## コンポーネント構成

| 担当 | 実装 |
|---|---|
| 固定更新、追従、連携、消滅と復帰 | [CompanionController3D](../../Assets/MyAsset/Runtime/AI/CompanionController3D.cs) |
| 観測、モード変更、標的・行動の選択と実行 | [CompanionTactics3D](../../Assets/MyAsset/Runtime/AI/CompanionTactics3D.cs)・[戦術のルール](AIRuleBuilder.md) |
| 予備MPからの補充、バリアの消費、消滅と復帰の判定 | [CompanionMpManager](../../Assets/MyAsset/Core/AI/Companion/CompanionMpManager.cs)・[加護の補正](SisterProgression.md) |

## 仲間MPシステム

### 実装の共有データ契約（2026-10-26 / DF-00）

現在MPは全キャラ共通の `CharacterVitals.currentMp`、最大MPは `CharacterVitals.maxMp` が正本。`CompanionMpManager` は現在値・最大値を複製せず、共通行動エンジンと同じ `IExecutionWorld` を読む。Runtimeの `CompanionController3D` は `SoAExecutionWorld` を注入する。

現在MPと予備MPの参照値には float、予備MPの計算と[遠征スロットへの保存](SaveSystem.md)には double を使う。最大MP・予備MP上限と技やアイテムの設定値は整数を使う。自然回復は速度×経過時間・予備残量・現在MPの不足量の最小値を同量加減する。小数のバリアコスト後も、最大値を超えずMP総量を保存する。

魔法などが共有MPを0にした場合も、次のMP更新で回復より先に消滅を観測する。プール返却時に旧管理を破棄し、再取得時は登録済みの現在値を読む新管理を作り、表示を同期する。

3Dのシスターは全方向で常時ガードし、盾で受けた時は受け値で軽減したガード削りだけを `ApplyBarrierDamage` に渡す。ジャストガードはMPを消費しない。MPが尽きると身体を消滅させ、受理済みの魔法・連携は共通実行器で進める。回復後は消滅地点で復帰する。[被弾からMPへの接続](../../Assets/MyAsset/Runtime/Combat/DamageReceiver.cs)

### 概要

シスターはバリアで攻撃を受け、HPを減らさずMPを消費して防ぐ。
MPが0になると撤退し、最大MPを撤退中の毎秒回復量で割った時間が経つと復帰する。シスターは通常毎秒2、撤退中は1.2倍の毎秒2.4。最大MP50なら約20.8秒待つ。総MP（予備MP）が途中で尽きても、最初から空でも待ち時間は同じ。連携や行動による消費で0になった場合も同じ扱いとする。

[加護](SisterProgression.md)のLv1で現在MP上限50、予備MP上限175。最大MP50を3回と半分補充できる。固定更新ごとに現在MPが実際に増えた量を総MPから差し引き、4回目の復帰でMP25に端数が残らないようにする。総MPが尽きて最大MPの10%（`exhaustedReturnRatio`）に満たない場合は、その分だけ同じ速度で無償回復する。たとえば最大MP50で撤退時の総MPが30ならMP30、総MPが0ならMP5で復帰する。[遠征HUD](../../Assets/MyAsset/Runtime/UI/ExpeditionHud3D.cs) は現在MPと総MPを別の数値とゲージで示し、撤退中も残量と復帰までの秒数を表示する。

```
[reserveMP] ──自然補充──→ [currentMP (max: maxMP)] ──消費──→ 魔法/連携/バリア
     ↑                          ↑
 アイテム/CP のみ          自然回復（常時じわじわ）
                          MP回復行動（停止、怯みで中断）
                          消滅中（×1.2倍、設定可変）
```

### [CompanionMpSettings](../../Assets/MyAsset/Core/AI/Companion/CompanionMpSettings.cs)

```csharp
[Serializable]
public struct CompanionMpSettings
{
    public float baseRecoveryRate;        // MP自然回復速度（/秒）
    public float mpRecoverActionRate;     // 祈り中に加える速度（/秒）
    public float vanishRecoveryMultiplier; // 消滅中の回復倍率（シスターは1.2）
    public int maxReserveMp;              // reserveMP最大値
    public float exhaustedReturnRatio;    // 総MP枯渇時の最低復帰MP比率（0以下は0.1）
}
```

### CompanionMpManager（Pure Logic）

```csharp
public class CompanionMpManager
{
    // 状態
    public float CurrentMp { get; }
    public float MaxMp { get; }
    public float ReserveMp { get; }
    public int MaxReserveMp { get; }
    public bool IsVanished { get; }
    public bool IsRecovering { get; }  // MP回復行動中か

    // MP消費（魔法/連携/バリア共通）
    // 戻り値: 実際の消費量。MP不足なら残MP全消費
    public float ConsumeMp(float amount);

    // バリアダメージ処理（盾判定後のMP消費量を受け取る）
    // MP 0になったら消滅トリガー
    public float ApplyBarrierDamage(float mpCost);

    // 自然回復Tick（固定更新ごとに呼び出し）
    // reserveMP → currentMP 補充 + 消滅中の倍率適用
    public void Tick(float deltaTime);

    // MP回復行動の開始/中断
    public void StartMpRecovery(float timeout = 0f);
    public void StopMpRecovery();

    // 消滅→復帰判定（Tick内で自動チェック）
    // 復帰時にイベント発火
    public event Action OnVanish;
    public event Action OnReturn;

    // reserveMP回復（アイテム/チェックポイント）
    public void RestoreReserveMp(int amount);
}
```

### 消滅/復帰フロー

```
通常状態
    ↓ 魔法/連携/バリア消費でMP 0到達
消滅状態（OnVanish発火）
    - 連携ボタン使用不可
    - AI判定停止（Tickは回復のみ）
    - 回復倍率 × vanishRecoveryMultiplier
    ↓ 総MPの残量にかかわらず、撤退中の毎秒回復量 × 経過秒数が最大MPに到達
復帰状態（OnReturn発火）
    - 消滅地点で復帰する
    - AI判定再開
```

### バリア（被ダメージ処理）

[シスターの常時ガード #439](https://github.com/cushionA/Cave-Dungeon/issues/439) は受け手に有効なMPバリアがある場合に限る。盾を構える行動とは別に、移動、攻撃、連携の間も前後左右を防ぐ。攻撃用の行動枠を占有せず、ガード開始直後の受付も自動では開かない。ジャストガードは能動的なガードで判定する。

| 受け方 | 共有MPの消費 | 例 |
| --- | --- | --- |
| ガード | `ガード削り × (1 − 受け値)` | 削り10、受け値0.7ならMPを3消費。軽減後のダメージが10でも加算しない |
| ジャストガード | 0 | 能動的な防御の成立時のみ |
| ガード不能で防げなかった攻撃 | 従来の被ダメージ | HPは減らさない |
| 毒などの周期ダメージ | その周期のダメージ | 盾の判定を通さない |

ガード消費はスタミナを参照しない。残りMPと同額なら防御が成立し、足りなければ通常はガード崩れになる。どちらもMPが0になれば消滅し、受理済みの詠唱・連携を被弾反応で中断しない。実際の精算は [CompanionMpManager](../../Assets/MyAsset/Core/AI/Companion/CompanionMpManager.cs) に集約する。騎士とバリアのない味方・敵は従来のスタミナを使う。

[東橋の技の設定](AIDataFlow3D.md) は近接で6、射撃で4を削る。[遠征の防御テスト](../../Assets/Tests/PlayMode/ExpeditionMock3DScenePlayTests.BridgeGuard.cs)で背後から訓練相手の近接・橋の近接・橋の弾を順に受けたLv1のシスター（受け値30%）のMPは50→50→45.8→43。1秒の回復でMP45、予備MP173。連携の初回は無料で45、8秒の待ち時間内の再使用は12を払い33になる。騎士の試作盾と両手持ちのガード強度はいずれも0。

3Dのシスターが毒などで受ける周期ダメージも、状態異常が算出した量を同じMPバリアへ渡す。消滅中は残り時間が進み、周期ダメージによるMP消費・被弾通知は発生しない。復帰の時点で効果が残っていれば、次の周期から再びMPを消費する。通常の3D個体は周期ダメージをHPに受ける。被弾通知の `DamageResult.totalDamage` はバリアへの要求量を整数で表す（端数は切り上げ）。残量不足でも要求量を通知する。ガードで実際に削った量は `guardDamage`、精算用の要求量は `HitResolution.barrierDamage` に小数のまま保持する。 [状態異常の周期処理](../../Assets/MyAsset/Core/Damage/StatusEffectSystem.cs)・[3Dシスターの受け側](../../Assets/MyAsset/Runtime/Combat/DamageReceiver.cs)

## 追従ロジック

[遠征モック](../../Assets/Scenes/ExpeditionMock3DScene.unity)と[暁鐘遠征](../../Assets/Scenes/LongExpedition3D.unity)のシスターは `followDistance` が1.35 m。探索中に戦術からの移動指定がない場合、[FollowKnight](../../Assets/MyAsset/Runtime/AI/CompanionTactics3D.cs) が騎士との水平距離を調べる。両者の体が重ならない距離と設定値の大きい方まで近づく。騎士が折り返して接近したら、壁や足場の切れ目を避けて横へよける。集合中は号令の距離を使い、集団戦では[遭遇側](AIDataFlow3D.md)が移動を担当する。

[暁鐘遠征の合流](LevelStreaming.md#暁鐘遠征の連続試験)は歩行での追従とは別に判定する。騎士から36 mを超えて離れるか、足場を失って騎士の足元より3 mを超えて落ちると、安全に合流できる床を探す。

### 履歴｜距離で転送する初期案
```csharp
followDistance = 2.0f       // この距離以内なら追従停止
maxLeashDistance = 15.0f    // これ以上離れたらテレポート
supportHpThreshold = 0.5f  // プレイヤーHP50%以下で回復優先
```

## スタンス切替

3D遠征では[戦術に保存したモード](AIRuleBuilder.md#モード切替)を切り替える。以下の4スタンスと確率補正は初期案。

| スタンス | 効果 | actionRules重み調整 |
|---------|------|-------------------|
| Aggressive | 積極攻撃、敵に接近 | 攻撃系×2.0、回復系×0.5 |
| Defensive | プレイヤー防衛、ガード多用 | 防御系×2.0、接近距離を縮小 |
| Supportive | 回復・バフ優先、攻撃控え | 回復系×3.0、攻撃系×0.3 |
| Passive | 戦闘しない、追従のみ | 全戦闘actionのprobability→0 |

スタンスごとにAIModeを丸ごと切り替えるのではなく、同じAIModeのactionRules内のprobabilityを動的に調整する。これによりスタンス設定はシンプルな倍率テーブルで表現できる。

## 連携ボタンシステム

[連携の入力](CoopAction.md#3d遠征の連携スロット)を受けた `CompanionController3D.TryCooperate` は、操作中の騎士、受け手、装備と発動条件を確認する。消滅中やすでに連携を実行している間は新たに発動できない。祈り中に連携が始まれば祈りを中断する。

## MP回復行動

[加護の初回成長](SisterProgression.md)で、設定済みの「何もしない」が「祈る」に変わる。旧「MP回復専念」も同じ1枠として扱う。満タン、予備切れ、消滅中、追加速度が0のときはこの候補を飛ばす。

遠征モックと暁鐘の遠征では、通常は毎秒2、祈り中は毎秒4を加えた計6を予備MPから現在MPへ移す。祈り中はその場に留まり、別の自律行動を始めない。MPが満タンになるか、予備が尽きるか、指定した時間が過ぎると終了する。継続時間を0にすると時間制限を設けない。

祈る時間も[標的と行動の判定間隔](AICore.md#標的と行動の判定間隔)に含める。例えば「スタンが1秒を超えて残る敵」を狙う場合、祈り中に標的の判定期限が来たら、攻撃に移る前に最新の残り時間で選び直す。

被弾、行動不能、連携、集合、戦術の変更、消滅で祈りを中断する。消滅中は通常速度の1.2倍で復帰を待つ。復帰時に祈りの残り時間は引き継がず、次の戦術判定で条件がそろえば新たに開始する。[戦術の実行](../../Assets/MyAsset/Runtime/AI/CompanionTactics3D.cs)・[MPの管理](../../Assets/MyAsset/Core/AI/Companion/CompanionMpManager.cs)・[中断と復帰の試験](../../Assets/Tests/PlayMode/CompanionController3DPlayTests.cs)

消耗品は騎士が[ベルトから使う](InventorySystem.md#消耗品使用)。旧戦術の「アイテム使用」は行動番号と品目を残して無効と表示し、判定では飛ばして次の候補を調べる。シスターが所持品を消費することはない。[戦術編集の試験](../../Assets/Tests/PlayMode/CompanionAISettings3DPlayTests.cs)

## 仲間AIの3層判定例（MPシステム統合版）
```
AIMode "通常":
  targetRules:
    [0] conditions: [HpRatio < 30, filter=味方]
        → targetSelects[0] = HpRatio昇順(味方) → HP最低の味方を回復対象に
    [1] conditions: [Count(敵) >= 1]
        → targetSelects[1] = Distance昇順(敵) → 最寄りの敵を攻撃対象に

  actionRules:
    [0] conditions: [SelfMpRatio < 20, Count(敵InRange3) == 0]
        → actions[0] = ActionSlot(Sustained, paramId=Idle)  // Lv2から「祈る」
    [1] conditions: [ターゲット=味方, Distance < 5, SelfMpRatio > 20]
        → actions[1] = ActionSlot(Cast, paramId=ヒールID)
    [2] conditions: [Distance InRange(0, 3)]
        → actions[2] = ActionSlot(Attack, paramId=0)
    [3] conditions: [Distance InRange(3, 8)]
        → actions[3] = ActionSlot(Sustained, paramId=MoveToTarget)

  defaultActionIndex: 4 → actions[4] = ActionSlot(Sustained, paramId=Follow, paramValue=0)
```

## 履歴｜初期のインタフェースと機能分解

以下は `StanceManager` などを使う当初の構成。3D遠征での接続先は[コンポーネント構成](#コンポーネント構成)を参照。

### インタフェース
- `InputSystem.cooperationPressed` → CoopActionManager.TryActivate()（CoopAction.md参照）
- `CoopActionManager` → CompanionController.InterruptForCoop() / ResumeFromCoop()
- `GameManager.Events.OnCompanionStanceChanged` → StanceManager が重み調整
- 3D では [CompanionController3D](../../Assets/MyAsset/Runtime/AI/CompanionController3D.cs) が `CompanionMpManager.OnVanish` と `OnReturn` を直接購読し、消滅時と復帰時の表示を切り替える。
- CompanionBehaviorSetting（ScriptableObject）: 追従距離、スタンス倍率テーブル
- CompanionMpSettings: MP回復速度、消滅倍率等

### 機能分解
| 機能名 | 説明 | テスト種別 | 優先度 |
|--------|------|-----------|--------|
| Companion_FollowBehavior | 距離ベースの追従・テレポート判定 | EditMode | High |
| Companion_StanceManager | 4スタンス切替、actionRules重み調整 | EditMode | High |
| Companion_CoopInterruption | 連携発動時の行動割り込み・再開 | EditMode | High |
| Companion_MpManager | 二重MPプール管理・自然回復・消費 | EditMode | High |
| Companion_BarrierDamage | バリア（盾判定）→ MP消費変換 | EditMode | High |
| Companion_VanishReturn | 消滅/復帰フロー・イベント発火 | EditMode | High |
| Companion_MpRecoveryAction | MP回復行動（Sustained）・怯み中断 | EditMode | Medium |
| Companion_HpMonitoring | プレイヤーHP監視 → 回復優先ターゲット切替 | EditMode | Medium |

### 設計メモ
- AICore基盤の上で動作。CompanionControllerはAIBrainのロジックを統合
- スタンスはAIModeのprobability倍率調整で実現（モード丸ごと切替ではない）
- 連携ボタンの発動・コンボ・クールタイムはCoopActionシステムが管理
- CompanionAI_Basicは連携の「受け手」（割り込み/再開）のみ担当
- 仲間はHPを使用しない。HPフィールドは存在するが参照しない
- バリアは盾のダメージ計算式準拠。仲間専用のIDamageable実装で変換
- reserveMPの回復はアイテムとチェックポイントに限定（探索のリスクリワード）
- 将来のCompanionAIBrain（CommandQueue対応）は、Evaluate()前に指示キューをチェックする形で拡張
