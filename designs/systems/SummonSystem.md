# System: SummonSystem
Section: 3 — 世界の広がり

## 責務
3D遠征では召喚した魔物を個体ごとに管理し、編成・出撃・指揮・解除を扱う。寿命で交代する固定2枠は[旧召喚魔法](#召喚魔法の固定枠)の仕様。

## 召喚と編成の設計方針

- 骸骨騎士とシスターが3Dダンジョンで出会ったNPC魔物の依頼や物語を進めると、シスターがその本人や仲間を召喚できる。解放する種類はイベントが指定する。マップの野生の魔物は通常の戦闘相手。
- 召喚魔物の行動は作者が定義する。プレイヤーは指揮官を通じて簡単な指示を出す。プレイヤーによる詳細なAI設定はシスター専用とする。
- 編成コストは呼び出した1体ごとに数える。同じ種類の魔物を2体呼ぶと、その魔物2体分のコストを使う。
- 通常探索は行き先に合わせて編成する。追加枠を持つ遭遇では、通常編成に加えて一時的に増援を呼べる。戦闘終了・撤退・退出時に増援を解除する。[南門の封印戦](TotalWarPurification.md#暁鐘遠征の南門)は通常編成だけで戦う。二周目以降は、条件を満たした一部のボスも召喚候補に加わる。
- 個体ごとのコスト、通常時と増援時の上限、戦闘中に呼び直せるタイミングや補充方法は試作で決める。

## 坑道で仲間になる魔物

遠征モックの通常編成には最大2体、合計コスト2まで入れられる。種別ID、表示名、コスト、役割（`SummonRole`）、役割補足を[編成設定](../../Assets/MyAsset/Data/PLACEHOLDER_ExpeditionMockSquadRules3D.asset)で管理する。表示名が空の設定では種別IDを表示し、役割が未指定または補足が空の場合は[編成画面](../../Assets/MyAsset/Runtime/UI/ExpeditionSquadPanel.cs)で該当ラベルを省略する。保存する編成の各行に種別ID・体数・隊番号を記録する。

| 仲間 | 解放条件 | 1体のコスト | 役割区分 | 役割・特徴 |
|---|---|---|---|---|
| ゴブリン工兵 | 工兵長の測量依頼を報告 | 1 | 探索・ギミック (`Exploration`) | 2体まで編成できる。解放後は坑道奥で通用口の巻き上げ機を使うと脇道が開く |
| 坑道の番人 | 二周目以降に坑道の番人を撃破 | 2 | 切り札 (`Apex`) | 1体で予算を使う。接近して構え、同じ床にいる敵を半径1.15mの火術で攻撃する |

初周に工兵を仲間にした場合は解放状況と確定編成を次周へ引き継ぐ。測量を後回しにした場合も、番人を仲間にした後で工兵長の依頼を受けられる。旧スロットで解放済みの工兵も維持する。番人を再度倒しても解放済みの種は重複しない。[周回・加入・編成・出撃試験](../../Assets/Tests/PlayMode/ExpeditionMock3DScenePlayTests.SentinelAid.cs)

撃破報酬は各シーンの `BossEncounter3D.aidRules` で指定する。[遠征モック](../../Assets/Scenes/ExpeditionMock3DScene.unity)では `cave-sentinel`、[単独のボス試験](../../Assets/Scenes/BossArena3DTestScene.unity)ではテスト用の `goblin-engineer` を解放する。旧スロットには工兵を解放した経緯が残っていないため、番人は二周目以降に改めて撃破した際に解放する。

## 暁鐘遠征の通常召喚

1. 工兵長の測量依頼を報告すると「ゴブリン工兵」が召喚候補に加わる。加入で解放するのは種。野営地でシスターに頼み、解放済みの種ごとに第1〜4隊へ呼ぶ数を入力する。同じ種を複数の隊に分けたり、同じ隊に別の種を混ぜたりできる。
2. [暁鐘用の設定](../../Assets/MyAsset/Data/LongExpedition/DawnSquadRules.asset)では `sisterSummoning` を有効にする。単価は正の整数。全隊を合算し、[シスターの加護](SisterProgression.md)で決まる予算だけで編成を判定する。工兵は1、坑道の番人は2。Lv.1なら工兵16体か、工兵8体と番人4体などを選べる。Lv.5で両種を解放済みなら、工兵40体、番人20体、工兵24体と番人8体のいずれも予算40を使い切る。シスターの現在MPや騎士の所持金は減らない。
3. 通常編成を確定してから、会話で「確定した編成を呼ぶ」を選ぶ。野営地には工兵40体分と予備2か所の召喚地点がある。床上の空きや登録容量が足りなければ全体を取り消す。祭壇で成長しても出撃済みの隊を自動で再編しない。区画移動時はシスターと召喚個体で[合流先](../../Assets/MyAsset/Runtime/AI/CoopWarpLanding3D.cs)を共有する。召喚が24体以上なら3周目まで探し、壁・足場・他の個体との重なりを検査する。
4. 編成とプリセットは種・隊番号・体数を保存する。隊番号は0〜3、旧データは0（第1隊）。同じ隊の同じ種の重複は拒否する。補充も元の隊に戻す。指定遭遇の一時増援は独立した人数・コスト枠を使い、プリセット読込時に同種を合算する。[指揮操作](InputSystem.md)と[隊別表示](BattlefieldVisibility.md)も参照。

## 召喚魔物の役割（ロール）体系とコスト基準

本編の召喚魔物が「HPや攻撃力の数値差」だけに収束しないよう、地形・敵構成・探索ギミックに対する**役割（ロール）**を軸に差別化する。本節の7ロールと初期ベースラインは**拡張可能な基準**として置き、今後の新エリア・新魔物・専用ギミックの追加に合わせて役割タグや候補枠を段階的に広げる。

### 7つの基本ロール

中核の回復とプレイヤーによる詳細なAI調整はシスターの責務として残しつつ、召喚魔物は以下の7ロールで役割を分ける。

| `SummonRole` | 編成画面ラベル | 主な戦術的役割 | 得意な地形・敵構成 |
|---|---|---|---|
| `Vanguard` | 盾・足止め | 狭い通路や側道の封鎖、突進・群れの受け止めと時間稼ぎ | 狭路、増援合流口、近接突進型の群れ |
| `Marksman` | 遠距離・対高台 | 射線や段差越しに敵を狙い、高台の砲台や飛行・遠距離敵を処理 | 高台・段差マップ、遠距離狙撃が多い広間 |
| `Disruptor` | 崩し・状態異常 | 強靭・盾持ちの体勢崩し、ノックバック、属性弱点や状態異常の付与 | 重装盾持ち、狭い密集陣形、弱点属性を持つ強敵 |
| `Trickster` | 撹乱・陽動 | 陽動・デコイ・遊撃・陣形分断で敵の注意や隊列を乱し、シスターや騎士への集中砲火を逸らす | 広間での包囲戦、複数体が一斉に押し寄せる魔物溜まり、連携して動く敵部隊 |
| `Support` | 支援・補助 | 陣地バフ・結界・属性付与・連携補助など局所的な戦術支援を担い、騎士・シスター・他召喚の回転率を上げる | 長期戦の拠点防衛、属性対策が効くボス戦、他ロールとの併用編成 |
| `Exploration` | 探索・ギミック | 仕掛け作動・障害破壊・隠し経路開拓・光源など、戦闘以外の探索価値を提供 | 巻き上げ機・崩落壁・暗所・脇道ギミックがある区画 |
| `Apex` | 切り札 | 二周目以降の解放ボス等。高いコストと引き換えに戦局を一変させる範囲制圧・大火力 | 魔物溜まりの最終波、高難度ボス戦の短期決戦 |

- 既存データ互換のため、`SummonRole.Unspecified`（0）は役割バッジ非表示として扱う。[ExpeditionSquad](../../Assets/MyAsset/Core/AI/Summon/ExpeditionSquad.cs)
- 編成画面では種族名の横に役割バッジ（`expedition-species-role`）、下段に得意状況の短い補足（`expedition-species-summary`）を表示し、初見でも地形に応じた入れ替え判断ができるようにする。[編成画面](../../Assets/MyAsset/Runtime/UI/ExpeditionSquadPanel.cs)

### コスト基準と編成予算の目安

| コスト | 枠の位置づけ | 代表的な運用 |
|---|---|---|
| コスト 1 | 軽装・複数体・探索特化・軽量撹乱/支援枠 | 2体以上の同時展開、探索ギミック要員、陽動や補助を重ねる編成 |
| コスト 2 | 中核ロール枠（盾・遠距離・崩し・本格撹乱/支援） | 地形や敵構成のメタ枠。通常探索の主力として1〜2体を使い分ける |
| コスト 3（または通常予算占有） | 切り札・ボス召喚枠 | 通常探索の予算をほぼ単体で消費する切り札。増援予算が大きい魔物溜まり・ボス戦で真価を発揮 |

- 遠征モックの通常編成（`maxCount: 2, maxCost: 2`）では、コスト1（工兵×2）とコスト2（番人×1）の二択で役割差を成立させている。
- 暁鐘遠征では `sisterSummoning: 1`、`maxCount: 0`、`maxCost: 16`。`maxCount` による人数制限はなく、全隊で基礎コスト16と加護の補正を共有する。レベル別の実数は[成長表](SisterProgression.md#成長)を参照。
- 通常探索を2〜3体・コスト3から始める案は今後の調整候補。[遭遇中の増援](../../Assets/MyAsset/Runtime/World/ExpeditionEncounterBudget3D.cs)を使う場合は体数とコストを別途設定する。

### 本編ロール別ベースライン（既存2体＋拡張5枠）

| 枠 | 役割区分 | 目安コスト | 想定ポジション・差別化ポイント | 状態 |
|---|---|---|---|---|
| ゴブリン工兵 (`goblin-engineer`) | 探索・ギミック | 1 | 低コスト2体展開と巻き上げ機等の坑道ギミック担当 | 実装済（仮素材） |
| 坑道の番人 (`cave-sentinel`) | 切り札 | 2〜3 | 二周目ボス報酬。同床の範囲火術で密集を一掃 | 実装済（仮素材） |
| 盾役（仮枠） | 盾・足止め | 2 | 狭路・側道で騎士の背後を守り、高耐久とヘイト維持で前線を支える | 設計枠（エリア拡張時に具体化） |
| 遠距離役（仮枠） | 遠距離・対高台 | 1〜2 | 高台・段差上の敵へ射線を通し、騎士が近づきにくい砲台を排除 | 設計枠（エリア拡張時に具体化） |
| 崩し役（仮枠） | 崩し・状態異常 | 2 | 盾持ちや強靭敵のガードを割り、騎士の追撃・連携の起点を作る | 設計枠（エリア拡張時に具体化） |
| 撹乱役（仮枠） | 撹乱・陽動 | 1〜2 | 素早い遊撃やデコイで敵陣を分断し、包囲・集中砲火を崩す | 設計枠（エリア拡張時に具体化） |
| 支援役（仮枠） | 支援・補助 | 1〜2 | 結界・陣地バフ・属性補助など局所支援で騎士や他召喚の性能を底上げする | 設計枠（エリア拡張時に具体化） |

- 探索・ギミック枠は坑道の「巻き上げ機」に限らず、今後のエリアごとに「破壊・光源・足場・感知・運搬」など多様な探索特化魔物へ横展開できる前提とする。

## 3D遠征での同行

`ExpeditionSummonDeployment3D` の `Exploration Leader` に騎士を設定すると、通常編成で出撃した魔物が同じ物理空間で騎士に歩いて追従する。停止距離は `Follow Distance` で設定する。集団戦の固定更新で移動した個体は、そのステップの追従を省く。遭遇が固定ステップの途中で始まるか終わる場合も、移動と重力はモーターで一度だけ適用する。戦闘専用の増援は遭遇側で管理する。[遠征の出撃と同行](../../Assets/MyAsset/Runtime/AI/ExpeditionSummonDeployment3D.cs)・[3D移動](../../Assets/MyAsset/Runtime/Character/CharacterMotor3D.cs)

遠征モックの種族欄にはアクター本体と外見の `AssetReferenceGameObject` を設定する。プレハブは遠征開始時に `combat-presentation` ラベルで取得し、出撃先のシーンで同期生成する。[戦闘素材の先読み](../../Assets/MyAsset/Runtime/Streaming/AddressableCombatPrefabs3D.cs)

読み込みが成功すると、臨時増援を解除する。出撃中の通常召喚は、読み込んだスロット・周回と、確定編成の種・隊番号・体数が出撃時と一致すれば、探索中の号令を解除して同行を続ける。同じ工兵2体でも、第1隊に2体と第1・第2隊に1体ずつでは別の編成になる。これらが変わった場合は以前の実体を解除し、復元した確定編成を出撃操作で呼べる。読み込みに失敗した場合は、出撃中の個体と遭遇を保持する。[遠征の出撃と同行](../../Assets/MyAsset/Runtime/AI/ExpeditionSummonDeployment3D.cs)

暁鐘遠征の野営地は `refillCasualties` が無効。以下は依頼試験シーンなどで `Refill Casualties` を有効にした場合の補充手順。出撃会話を選ぶと、同じスロット・周回・確定編成で生存個体が残る通常部隊の死亡分だけを既存の出現地点へ呼び出せる。出現地点の不足や進行中の遭遇では補充を拒否する。残存個体、確定編成、取得済みの種はそのまま使う。個別に解除した召喚は死亡数に含まれない。

## 召喚モデルの取り付けと再利用

- [ひな形](../../.claude/rules/template-usage.md#3d-キャラクターのひな形)の本体は出撃ごとに生成し、AI、移動、被弾、個体識別子を持つ。見た目の Prefab は選択した種族に応じて本体の登録前に取り付ける。静止モデルを使う工兵では、既存クリップが動かす `Visual/Body` となる。
- 見た目に Animator があるときは、本体の仮の表示を無効にし、モデル側の Animator と CharacterAnimationController で攻撃・被弾を再生する。制御部品が未配置なら取り付け時に追加する。発射点は選択中の見た目ルート直下の `ShotAnchor` で指定する。静止モデル自身に発射点があればひな形より優先し、どちらにもなければ技の発射位置を使う。
- 解除時は表示の実行と個体の紐付けを解く。シーン内で出現地点数を上限に、同種で同じ見た目の Prefab だけを次に渡す。メッシュ、共有マテリアル、骨の対応、階層と表示用部品を照合し、再出撃時は位置、回転、拡縮とブレンドシェイプを元の値に戻す。個体の実行フェーズ、トリガーや Animator パラメータは引き継がない。
- 複数の Animator、追加の Collider、任意のスクリプト、変更されたマテリアルを含むモデルは再利用対象から外す。[モデルの管理](../../Assets/MyAsset/Runtime/AI/ExpeditionSummonDeployment3D.Visuals.cs)・[骨入りモデルの実行検証](../../Assets/Tests/PlayMode/ExpeditionSummonDeployment3DPlayTests.SkinnedVisual.cs)・[ひな形の差し替え検証](../../Assets/Tests/EditMode/CharacterPrefabTemplate3DTests.cs)

## 固定枠から遠征編成へ

仲間ごとに登場と退場を管理する考え方を残す。3Dでは [ExpeditionSquad](../../Assets/MyAsset/Core/AI/Summon/ExpeditionSquad.cs) が解放済みの種・体数・コストを照合し、[出撃処理](../../Assets/MyAsset/Runtime/AI/ExpeditionSummonDeployment3D.cs) が通常隊と遭遇中の増援を分ける。[試験](../../Assets/Tests/PlayMode/ExpeditionSummonDeployment3DPlayTests.cs) でも両者を区別する。

## 召喚魔法の固定枠

`SummonManager` は同時召喚2体、`PartyManager` はパーティ上限4人を定義する。満員時は `TrySummon` が失敗し、`TrySummonWithReplace` では残り時間が最も短い1体を解除して入れ替える。以下はこの固定枠を前提にしたセクション3の設計。[SummonManager](../../Assets/MyAsset/Core/AI/Summon/SummonManager.cs) · [PartyManager](../../Assets/MyAsset/Core/Common/Section3Utilities.cs) · [SummonMagicBridge](../../Assets/MyAsset/Core/AI/Summon/SummonMagicBridge.cs)

## 履歴｜固定枠と2Dの出現位置を使う設計例

### 依存
- 入力: MagicSystem（MagicCaster, MagicDefinition）、CompanionAI_Basic（FollowBehavior再利用）、AICore（AIBrain）、PartyManager
- 出力: OnSummonCreated, OnSummonDismissed イベント → UISystem（召喚枠表示）、AICore（召喚獣AI）

### コンポーネント構成

| コンポーネント | 責務 | MonoBehaviour? |
|--------------|------|---------------|
| SummonManager | 召喚枠管理（最大2枠）、寿命Tick、全解除 | No |
| SummonedCharacterController | 召喚されたキャラのAI制御。AIBrainベース+寿命制限 | Yes |
| SummonDefinition | 召喚獣のデータ定義（AIMode、寿命、タイプ等） | No (ScriptableObject) |
| SummonSpawner | 召喚獣のインスタンス生成・初期化・プール管理 | No |

### インタフェース

#### MagicCaster → SummonManager
- MagicType.Summon のMagicDefinition発動時にSummonManager.TrySummon()を呼ぶ
- 既存MagicCasterのCast()フローに乗る（MP消費、キャスト時間、クールダウン）

#### SummonManager → PartyManager
- 召喚前にPartyManager.CanSummon()で枠チェック
- 枠満杯時は最も古い召喚獣を解除して新しいものと入れ替え

#### SummonedCharacterController → CompanionAI FollowBehavior
- 追従ロジックはFollowBehaviorを再利用（コンポジション）
- 追従対象はデフォルトでプレイヤー、SummonType.Combatは敵へ向かう

#### SummonManager → GameManager.Events
```csharp
GameManager.Events.OnSummonCreated?.Invoke(summonerHash, summonHash);
GameManager.Events.OnSummonDismissed?.Invoke(summonerHash, summonHash);
```

### データフロー

```
プレイヤー/仲間が召喚魔法を発動
    → MagicCaster.Cast(MagicDefinition[type=Summon])
    → MP消費 + キャスト時間
    → SummonManager.TrySummon(summonDefinition, casterHash, position)
        → PartyManager.CanSummon() チェック
            → 枠満杯 → 最古の召喚獣を Dismiss()
        → SummonSpawner.Spawn(summonDefinition, position)
        → SummonedCharacterController.Initialize(casterHash, duration, definition)
        → SoAコンテナにデータ登録（HP/MP/CombatStats等）
        → GameManager.Events.OnSummonCreated

召喚中（毎フレーム）:
    → SummonManager.Tick(deltaTime)
    → 各召喚枠の remainingTime 減算
    → remainingTime <= 0 → Dismiss()

召喚獣HP=0:
    → DamageSystem → OnCharacterDeath
    → SummonManager.OnSummonDeath(hash) → 枠解放

プレイヤー死亡/エリア遷移:
    → SummonManager.DismissAll()
```

### データ構造

#### SummonDefinition (ScriptableObject)
```csharp
[CreateAssetMenu(menuName = "Game/Summon/SummonDefinition")]
public class SummonDefinition : ScriptableObject
{
    [Header("基本情報")]
    public string summonName;
    public SummonType summonType;     // Combat, Utility, Decoy

    [Header("ステータス")]
    public CharacterInfo characterInfo;  // 既存の情報クラスScriptableObject
    public AIInfo aiInfo;                // AI行動定義（既存）

    [Header("召喚パラメータ")]
    public float duration;            // 召喚持続時間（秒）。0 = 無制限（手動解除のみ）
    public float spawnOffset;         // 召喚者からの出現距離

    [Header("追従")]
    public float followDistance;      // 追従距離（FollowBehavior用）
    public float maxLeashDistance;    // テレポート距離
}
```

#### SummonManager (Pure Logic)
```csharp
public class SummonManager
{
    private SummonSlot[] _slots;  // 固定長2枠

    // 召喚試行（枠チェック→生成→登録）
    public bool TrySummon(SummonDefinition definition, int casterHash, Vector2 position);

    // 毎フレーム寿命更新
    public void Tick(float deltaTime);

    // 指定召喚獣を解除
    public void Dismiss(int summonHash);

    // 全解除
    public void DismissAll();

    // 現在の召喚枠情報
    public ReadOnlySpan<SummonSlot> GetActiveSlots();

    // 枠に空きがあるか
    public bool HasEmptySlot();

    // 召喚獣死亡時の枠解放
    public void OnSummonDeath(int summonHash);
}
```

#### SummonedCharacterController (MonoBehaviour)
```csharp
public class SummonedCharacterController : MonoBehaviour, ISummonable
{
    [SerializeField] private FollowBehavior _followBehavior;  // 再利用

    private int _summonerHash;
    private float _remainingDuration;
    private SummonDefinition _definition;

    // ISummonable実装
    public int SummonerId => _summonerHash;
    public float RemainingDuration => _remainingDuration;

    public void Initialize(int summonerHash, float duration, SummonDefinition definition);
    public void Dismiss();
    public event System.Action<ISummonable> OnDismissed;
}
```

#### SummonSpawner (Pure Logic)
```csharp
public class SummonSpawner
{
    // プレハブからインスタンス生成（将来的にはAddressable + プール）
    public SummonedCharacterController Spawn(SummonDefinition definition, Vector2 position);

    // インスタンス回収
    public void Despawn(SummonedCharacterController controller);
}
```

### MagicType拡張

既存の `MagicType` enum に `Summon` を追加:
```csharp
public enum MagicType : byte
{
    Attack,    // 攻撃魔法
    Recover,   // 回復魔法
    Support,   // バフ魔法
    Summon     // 召喚魔法 ← 追加
}
```

MagicCasterでMagicType.Summon分岐を追加:
- Projectile生成の代わりにSummonManager.TrySummon()を呼ぶ

### 機能分解

| 機能名 | 説明 | テスト種別 | 優先度 |
|--------|------|-----------|--------|
| SummonSystem_Manager | 召喚枠管理（2枠制限、追加/解除/全解除） | EditMode | High |
| SummonSystem_Lifetime | 寿命Tick、時間切れ自動解除、死亡時枠解放 | EditMode | High |
| SummonSystem_Controller | SummonedCharacterControllerの初期化とAI制御 | EditMode | High |
| SummonSystem_MagicIntegration | MagicCasterからの召喚フロー統合 | EditMode | Medium |
| SummonSystem_PartyLimit | パーティサイズ制限（最古置換ロジック） | EditMode | Medium |

### 設計メモ
- 召喚獣のAIは既存AIBrainをそのまま使用。SummonDefinitionのAIInfoにAIMode配列が定義されている
- 召喚獣はSoAコンテナに通常キャラクターと同じ方法で登録される。ハッシュアクセスでO(1)データ取得
- セクション3の初期構成はプレイヤー1人、常駐仲間1人、一時召喚0〜2体。
- Decoyタイプの召喚獣はDamageScoreTrackerのスコアを高く設定して敵ヘイトを集める
- Utilityタイプは足場や照明として機能（ISummonableのDismiss()で消滅時に足場も消える）
