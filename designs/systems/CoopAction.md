# System: CoopAction
Section: 2 — AI・仲間・連携

## 責務
プレイヤーが連携ボタンで発動する「仲間への指示スキル」システム。コンボ対応、ターゲット条件、行動割り込み、クールタイム報酬を統括する。

## 依存
- 入力: CompanionAI_Basic（仲間の状態・行動中断/再開）、InputSystem（連携ボタン）、AICore（TargetSelector・ConditionEvaluator）
- 出力: 仲間の連携行動実行、ターゲット選択結果

## コンポーネント構成
| コンポーネント | 責務 | MonoBehaviour? |
|--------------|------|---------------|
| CoopActionManager | 連携全体の管理（発動判定、コンボ管理） | No |
| CoopActionBase | 連携アクション基底クラス（効果をオーバーライド） | No (abstract) |
| CoopActionSlot | 装備中の連携アクション管理（メニューでセット） | No |
| CoopCooldownTracker | アクション別クールタイム管理 | No |
| CoopComboState | コンボ段数・入力猶予の状態管理 | No |

## 3D遠征の連携スロット

通常遠征と暁鐘遠征では、シスターと騎士の体の中心を結ぶ線が `Default` または `Ground` の壁や閉じた門を横切ると防御支援を発動できない。門が開き、視線が通れば高低差があっても連携できる。

遠征メニューの「装備」→「連携」で、所持品の仲間用魔法から1つを装備する。「ステータス」→「連携」→「連携を設定」からも同じ画面を開ける。移動中も Z／十字キー左で所持済みの技を順に選べる。有効な技が装備されていない場合は「連携が未装備です」と表示し、所持している技を選べる。V／十字キー右で発動し、シスターと騎士の所属、距離、遮蔽を確認する。装備した連携はセーブスロットに記録し、選択を持たない旧セーブにはシーンに設定した初期の支援を割り当てる。旧セーブの所持品が満杯なら、初期の支援を受け取れる空きができるまで従来の防御支援を使える。[戦闘準備](../../Assets/MyAsset/Runtime/UI/ExpeditionLoadoutPanel3D.cs)・[セーブデータ](../../Assets/MyAsset/Core/Inventory/PlayerCombatLoadoutSelection.cs)

戦闘準備と店の説明では、支援の対象を「選択した味方」と表記する。対象を設定していない場合は騎士に付与する。攻撃・防御の種類、効果時間、倍率（1 ＋ modifier）は装備する技の定義から取得する。遠征モックの防御支援は2秒間1.4倍、攻撃支援は2秒間1.25倍。[連携の説明](../../Assets/MyAsset/Runtime/UI/ExpeditionEquipmentDescription.cs)

いったん手放した連携技も、各段の対象設定はセーブに残る。再入手すると同じ設定で装備できる。

遠征では防御支援、攻撃支援、反射盾、連携ワープ、連携火球を装備できる。初回とクールタイム明けは無料で、再使用時はシスターの共有MPを使う。装備を切り替えても技ごとのクールタイムを保持する。[3D連携の実行](../../Assets/MyAsset/Runtime/AI/CompanionController3D.cs)

**連携火球（4245）** は初期所持。連携を初期化済みのセーブでは坑道拠点の商人から20で購入できる。V／十字キー右を押したまま狙い、離した地点を保持する。確定前の回避・装備変更・操作マップ切替では発動しない。詠唱はシスターだけが行い、騎士は行動を続けられる。詠唱が完了するとシスターの射出口から確定地点へ発射する。指定距離は騎士から18 mまで、弾速は14 m/s、炎の基礎威力は30、効果半径は2 m。壁・敵・樽に先に当たればその地点で炸裂する。壁の向こうへ範囲攻撃は届かない。火薬には既存の起爆・連鎖処理を使う。[着弾処理](../../Assets/MyAsset/Runtime/Combat/Projectile/ProjectileManager3D.PointImpact.cs)

騎士の `CharacterActor3D` が入力と装備の参照を持つ。入力は有効化で登録し、無効化で外す。装備は初期化と破棄で参照を更新し、入力側に変更を通知する。シスターは直接の支援要求とクールタイム表示のどちらでも、現在の騎士に登録された部品を使う。連携ごとの部品検索は行わない。

本編の騎士は配置済みの部品を使う。部品を順次追加する試験や装備の差し替えでも、変更前の押下を新しい技に持ち越さない。騎士が同じオブジェクトで再登録された場合は、押下時の `ActorRef` と照合する。装備部品や技の候補を持たない構成では、従来の防御支援を使う。候補があり初期化済みのスロットで未装備の場合は発動を拒否する。

発動の開始通知中に受け手の騎士が登録解除・交代・死亡した場合は、開始した連携を中断する。開始通知から戻ったとき、シスターと騎士の登録世代・実行IDを照合する。支援を付与する直前にも騎士とシスターの所属・距離・射線と選んだ受け手の耐性を確認する。開始通知で対象が失効した詠唱は中断し、効果を付与した時点でクールタイムを開始する。[3D連携の実行](../../Assets/MyAsset/Runtime/AI/CompanionController3D.cs)

シスターの `Cooperation Cast Pose` は無料・MP消費のどちらの連携でも、術者本人の表示リグで実行時間に合わせて再生する。完了・中断か、シスターが消失して身体を非表示にした時点で姿勢を解放する。[術者の連携設定](../../Assets/MyAsset/Runtime/AI/CompanionController3D.cs)

対象の耐性で支援が無効なら、行動を開始する前に発動を拒否する。開始後に付与が失敗した場合は、その連携を中断する。クールタイムは効果を付与できた時点で始まり、MPは行動の受理時に共通の実行処理で消費する。[3D連携の実行](../../Assets/MyAsset/Runtime/AI/CompanionController3D.cs)

---

## 連携アクション基底クラス

```csharp
/// <summary>
/// 連携アクションの基底クラス。
/// 各連携は継承してExecuteCombo()をオーバーライドし、
/// 個別の設定項目をサブクラスで定義する。
/// </summary>
public abstract class CoopActionBase
{
    // === 共通設定（全連携共通） ===
    public string actionName;          // 表示名
    public int mpCost;                 // MP消費量（初回のみ）
    public float cooldownDuration;     // クールタイム（秒）
    public int maxComboCount;          // 最大コンボ回数
    public float comboInputWindow;     // コンボ入力猶予（秒）

    // === コンボ段ごとのターゲット条件 ===
    public CoopComboStep[] comboSteps; // 各段のターゲット設定

    /// <summary>
    /// 連携効果の実行。サブクラスでオーバーライドする。
    /// </summary>
    /// <param name="comboIndex">現在のコンボ段（0始まり）</param>
    /// <param name="companion">仲間の参照</param>
    /// <param name="targetHash">ターゲットのハッシュ</param>
    public abstract void ExecuteCombo(int comboIndex, int companionHash, int targetHash);

    /// <summary>
    /// 連携終了時のクリーンアップ。サブクラスで必要に応じてオーバーライド。
    /// </summary>
    public virtual void OnComboEnd(int companionHash) { }
}

/// <summary>
/// コンボ1段分のターゲット設定。
/// </summary>
[Serializable]
public struct CoopComboStep
{
    /// <summary>この段のターゲット選択方法</summary>
    public AITargetSelect targetSelect;

    /// <summary>ターゲットが見つからない場合にコンボを中断するか</summary>
    public bool abortIfNoTarget;
}
```

---

## 連携アクションの具体例

### ワープ連携

連携でワープするのは騎士だけ。シスターが術を発動し、選んだ対象の位置と向きから騎士の着地点を決める。

元の参考実装は、コンボの各段で装備した連携の主対象、予備対象の順に候補を選び、どちらも見つからなければ術者自身を基準にする。対象条件には「シスターさん」がある。ワープ時には対象の向きと地面を調べ、対象から少しずらした位置にプレイヤーを移す。現行の3D実装は[連携対象の選択](../../Assets/MyAsset/Runtime/AI/CompanionController3D.CooperationTargets.cs)と[着地位置の決定](../../Assets/MyAsset/Runtime/AI/CoopWarpLanding3D.cs)を参照。

坑道拠点の商人から「連携ワープ」を20通貨で購入し、「装備」の連携枠で選択する。未購入の時は連携一覧に購入先の案内を表示する。装備すると「ワープ先」に次の2項目が表示される。行き先はセーブスロットごとに保存し、他の連携へ持ち替えても保持する。初期値と、行き先を持たない旧セーブは「シスターのそば」。段を追加していない場合は、この行き先を使用する。[戦闘準備の画面](../../Assets/MyAsset/Runtime/UI/ExpeditionLoadoutPanel3D.cs)・[拠点の品ぞろえ](../../Assets/MyAsset/Data/PLACEHOLDER_ExpeditionMockShopCatalog3D.asset)

| 行き先 | 騎士の着地点 |
|---|---|
| シスターのそば | シスターの現在位置を基準に、騎士が立てる隣接位置へ移す。敵のロックは不要。 |
| ロック中の敵の背後 | 騎士がロックした敵の現在の水平向きから背後を求め、騎士が立てる位置へ移す。 |

着地時に騎士は対象のキャラを向く。攻撃の溜め時間を引き継ぎ、踏み込みも対象へ向ける。転移と同時にボタンを離した場合は着地先で振る。最大まで溜めるとそのまま自動で振る。[転移中の強攻撃の試験](../../Assets/Tests/PlayMode/ExpeditionActionAnimationMockPlayTests.LockOn.cs)

着地点は通常、対象の足元から水平方向に1.5 m離す。途中に壁や閉じた扉があれば、騎士の体がぶつかる位置の2.5 cm手前まで距離を縮める。縮めた位置でも対象と騎士の間に10 cmの余裕を取り、床の傾き、足場の幅、体の入る空間を確認する。シスターのそばでは右、左、後ろ、前の順で最初に立てる位置を選ぶ。敵の背後では後ろだけを試す。どこにも立てないときは移動せず、MP消費もクールタイムの更新も行わない。[着地点の計算](../../Assets/MyAsset/Runtime/AI/CoopWarpLanding3D.cs)・[壁と扉の試験](../../Assets/Tests/PlayMode/CoopWarpLanding3DPlayTests.cs)

発動は既存の連携と同じ V／十字キー右。敵の背後を選んだ場合は敵をロックオンして連携を押す。マルチロックの攻撃を保持している場合は、その印のうち最初の有効な敵が優先される。発動時に対象とロックの継続を再確認し、カメラロックの遮蔽猶予中も壁越しのワープはできない。ロック解除、対象の死亡・交代、足場の欠落、着地点の閉塞で移動できない場合はMPとクールタイムを消費しない。シスターは発動位置に留まる。シスターの戦術卓では「騎士がロックオン中の敵」を対象フィルターに指定できる。マークした敵が複数いるときは、その中から戦術ルールに設定した優先順で選ぶ。[シスターの標的選定](AIDataFlow3D.md)

「装備」の連携枠で、防御支援・攻撃支援・反射盾・連携ワープは技ごとに最大3段まで対象を保存できる。[地点を指定する連携火球では段の編集を表示しない](../../Assets/MyAsset/Runtime/UI/ExpeditionLoadoutPanel3D.cs)。各段の主対象と予備対象を選び、両方とも見つからなければ術者のシスターを基準にする。支援と反射盾の対象は騎士・シスター、ワープの基準はシスター・ロック中の敵・最寄りの敵・残りHP割合が最も低い敵から選べる。敵へのワープでは騎士が敵の背後に移動する。発動に成功し、詠唱終了から0.8秒以内に再入力すると次の段へ進む。最後の段、時間切れ、装備変更、設定編集、ロードの後は1段目から始まる。1段目に既存の連携のMP・クールタイム判定を行い、継続する段はMPを追加消費せず、クールタイムを延長しない。段をすべて外すと元の単発設定に戻る。

旧設計には「最寄りの敵の背後 → 残りHP割合の最も低い敵の背後 → 最寄りの味方のそば」という3段の設定例がある。[旧2Dのワープ（5dc9fc85）](https://github.com/cushionA/Cave-Dungeon/blob/5dc9fc85dd44431edbf7262812aeffff4181ffc3/Assets/MyAsset/Core/AI/Coop/WarpCoopAction.cs) は仲間の共有座標を書き換えた。3Dでは相手を基準に移動する考え方を引き継ぎ、[騎士が安全に立てる場所](../../Assets/MyAsset/Runtime/AI/CoopWarpLanding3D.cs) を探して騎士を移す。

### 盾連携
```csharp
public class ShieldCoopAction : CoopActionBase
{
    // === 個別設定 ===
    public float shieldDuration;       // 盾の持続時間
    public bool reflectsProjectiles;   // 飛び道具反射するか
    public bool isPlatform;            // 足場として機能するか
    public float shieldOffset;         // ターゲットからのオフセット

    public override void ExecuteCombo(int comboIndex, int companionHash, int targetHash)
    {
        ref CharacterVitals targetVitals = ref GameManager.Data.GetVitals(targetHash);
        float2 spawnPos = targetVitals.position + new float2(shieldOffset, 0);

        // 盾オブジェクト生成
        SpawnShield(spawnPos, shieldDuration, reflectsProjectiles, isPlatform);
    }

    public override void OnComboEnd(int companionHash)
    {
        // 古い盾の破棄等
    }
}
```

3Dの連携枠では `ReflectionShield` を選び、`shieldDuration` と `shieldRadius` を設定する。発動時の騎士の正面に円盤を置き、その場で持続させる。正面から届いた敵の直撃弾と追尾弾を、円盤の法線で一度だけ反射する。盾より手前の壁や別の個体への有効な接触を先に解決する。反射した弾の威力や命中時効果、残り寿命を維持し、帰りの弾はシスターの敵だけに命中する。反射時に元のロックと警告は解除する。床への着弾を予約した攻撃は床予告に沿って進む。

---

## 発動フロー

```
連携ボタン押下
    ↓
0. プレイヤー死亡中? → Yes: 無効（入力自体を無視）
   ※ それ以外（スタン・怯み・チャージ中・攻撃中等）→ 受付OK
   ※ プレイヤーの現在行動は一切中断しない（並行発動）
    ↓
1. 仲間が怯み中か? → Yes: 発動不可
    ↓ No
2. コンボ中か?
    ├── Yes: 次のコンボ段へ（MP不要）
    └── No: 新規発動
             ├── クールタイム消化済み? → MP無料
             └── 未消化? → MP消費チェック
                  ├── MP足りる → MP消費して発動（クールタイムタイマーは変えない）
                  └── MP不足 → 発動不可
    ↓
3. 仲間の現在行動を中断（中断前の状態を保存）
    ↓
4. CoopComboStep[comboIndex].targetSelect でターゲット選択
    ↓
5. action.ExecuteCombo(comboIndex, companionHash, targetHash)
    ↓
6. コンボ入力猶予タイマー開始（comboInputWindow秒）
    ├── 猶予内にボタン再押下 → comboIndex++ → 手順4へ
    └── 猶予切れ or maxComboCount到達 → コンボ終了
    ↓
7. action.OnComboEnd() → クリーンアップ
    ↓
8. 仲間の中断前の行動を再開
```

## CoopActionManager

```csharp
public class CoopActionManager
{
    private CoopActionSlot _slot;           // 装備中の連携アクション
    private CoopCooldownTracker _cooldown;  // クールタイム管理
    private CoopComboState _comboState;     // コンボ状態

    // 保存: 中断前のAI行動状態
    private int _interruptedActionIndex;
    private int _interruptedTargetHash;

    public bool TryActivate(int companionHash, ref CharacterFlags companionFlags,
                            ref CharacterVitals companionVitals)
    {
        CoopActionBase action = _slot.GetEquippedAction();
        if (action == null) return false;

        // 怯み中チェック
        if (IsStaggered(companionFlags)) return false;

        if (_comboState.IsInCombo)
        {
            // コンボ継続（MP不要）
            return ContinueCombo(companionHash, action);
        }

        // 新規発動
        bool isFree = _cooldown.IsReady(action);
        if (!isFree)
        {
            // MP消費（クールタイムタイマーは変えない）
            if (companionVitals.currentMp < action.mpCost) return false;
            companionVitals.currentMp -= (short)action.mpCost;
        }
        // クールタイム消化済みならMP無料、かつクールタイム再開始
        if (isFree)
        {
            _cooldown.StartCooldown(action);
        }

        // 現在行動を中断
        InterruptCurrentAction(companionHash);

        // コンボ開始
        _comboState.Start(action.maxComboCount, action.comboInputWindow);
        return ExecuteComboStep(companionHash, action, 0);
    }

    private bool ContinueCombo(int companionHash, CoopActionBase action)
    {
        int nextIndex = _comboState.CurrentIndex + 1;
        if (nextIndex >= action.maxComboCount) return false;

        _comboState.Advance();
        return ExecuteComboStep(companionHash, action, nextIndex);
    }

    private bool ExecuteComboStep(int companionHash, CoopActionBase action, int comboIndex)
    {
        // ターゲット選択
        CoopComboStep step = action.comboSteps[comboIndex];
        int targetHash = TargetSelector.Select(step.targetSelect, companionHash);

        if (targetHash == 0 && step.abortIfNoTarget)
        {
            EndCombo(companionHash, action);
            return false;
        }

        // 効果実行
        action.ExecuteCombo(comboIndex, companionHash, targetHash);
        return true;
    }

    private void EndCombo(int companionHash, CoopActionBase action)
    {
        action.OnComboEnd(companionHash);
        _comboState.Reset();
        // 中断前の行動を再開
        ResumeInterruptedAction(companionHash);
    }
}
```

## クールタイムの挙動

```
タイムライン:
t=0   連携発動（クールタイム消化済み → MP無料、クールタイム15秒開始）
t=5   連携発動（クールタイム未消化 → MP消費、タイマー残り10秒のまま）
t=10  連携発動（クールタイム未消化 → MP消費、タイマー残り5秒のまま）
t=15  クールタイム完了（次回発動はMP無料）
t=16  連携発動（クールタイム消化済み → MP無料、クールタイム15秒再開始）
```

重要: MP消費で発動してもクールタイムタイマーはリセットも一時停止もしない。
クールタイムは前回の「無料発動」時点から常に一定時間で回復する。

## CoopCooldownTracker

[CoopCooldownTracker](../../Assets/MyAsset/Core/AI/Coop/CoopCooldownTracker.cs) は無料発動時に、現在時刻とその技のクールタイムを足して終了時刻を記録する。終了時刻ちょうどから再び無料で発動できる。待ち時間中に別の技をMP消費で使っても終了時刻は変わらない。残り時間は `GetRemaining(currentTime)` で求め、終了後は0にする。

---

## 行動割り込みと再開

```csharp
// CompanionControllerに追加
public class CompanionController : AIBrain
{
    private ActionSlot? _interruptedAction;
    private int _interruptedTargetHash;

    // 現在の行動を中断して連携を優先
    public void InterruptForCoop()
    {
        _interruptedAction = _currentAction;
        _interruptedTargetHash = _currentTargetHash;
        // アニメーション中断等
    }

    // 連携終了後に中断前の行動を再開
    public void ResumeFromCoop()
    {
        if (_interruptedAction.HasValue)
        {
            ExecuteAction(_interruptedAction.Value, _interruptedTargetHash);
            _interruptedAction = null;
        }
        // なければ通常の3層判定に戻る
    }
}
```

---

## インタフェース
- `InputSystem.cooperationPressed` → CoopActionManager.TryActivate()
- `CompanionController.InterruptForCoop()` / `ResumeFromCoop()` → 行動割り込み
- `CoopCooldownTracker` → UIに残りクールタイム表示

## 機能分解
| 機能名 | 説明 | テスト種別 | 優先度 |
|--------|------|-----------|--------|
| Coop_ActionBase | 基底クラスとコンボステップ構造 | EditMode | High |
| Coop_ActivationFlow | 発動判定（怯み/MP/クールタイム） | EditMode | High |
| Coop_ComboSystem | コンボ段数管理・入力猶予・連続発動 | EditMode | High |
| Coop_TargetPerStep | コンボ段ごとのターゲット条件評価 | EditMode | High |
| Coop_Interruption | 行動割り込み・中断前行動の保存・再開 | EditMode | High |
| Coop_CooldownTracker | クールタイム管理（MP消費時はタイマー変更なし） | EditMode | High |
| Coop_WarpAction | 騎士がシスターのそば／ロック中の敵の背後へ移動し、シスターはその場に留まる | PlayMode | Medium |
| Coop_ShieldAction | 盾連携（反射・足場） | EditMode | Medium |

## 設計メモ
- CoopActionBaseの継承で多様な連携を追加可能（ワープ、盾、回復、バフ等）
- 各サブクラスが個別の設定項目を持てる（Inspector設定可能）
- コンボ段ごとのターゲット条件でAITargetSelect/TargetFilterを再利用
- クールタイムは「無料発動」でのみリスタート。MP消費発動はタイマーに影響しない
- Section4でAdvancedAITemplatesと組み合わせた最適連携構築がエンドコンテンツ
