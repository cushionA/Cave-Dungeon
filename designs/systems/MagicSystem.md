# System: MagicSystem
Section: 2 — AI・仲間・連携

## 責務
2つのサブシステムから構成:

1. **ProjectileSystem（飛翔体基盤）**: 魔法弾、スキル衝撃波、チャージ攻撃弾、敵の遠距離攻撃を扱う。3Dの発射、飛翔、命中を処理し、攻撃入力の保持と命中対象の契約を近接攻撃などと共有する。
2. **MagicAction（魔法アクション）**: 詠唱→発動モーション→ProjectileSystemで弾丸生成、という魔法固有のフローを管理する。プレイヤー・NPC共通。

WeaponSystemのスキル・チャージ攻撃もProjectileSystemを使う。魔法以外の飛翔体発射元はProjectileSystemを直接呼ぶ。

## 騎士の武器と詠唱

遠征では右手武器とコアから `WeaponActions` を決める。旧セーブの魔法枠は読み込み用に残す。魔法の攻撃力は技の基礎値と `attributeScaling.intelligence` から計算する。別の魔法選択画面は使わない。

| 武器 | 弱 | 強 / 溜め強 | スキル短押し | 構え＋弱 / 強 |
|---|---|---|---|---|
| 光波剣 | 剣の三連撃 | 月光斬り / 月刃を追加 | 剣技 | 弧月 5 MP / 満月 10 MP |
| 炎の魔導書 | 近距離の炎三段 | 炎の扇 / 連鎖爆炎 | 火遁で後退 6 MP | 火球 4 MP / 大火球 9 MP |

構えと攻撃を同時に押しても、構えを先に押した場合と同じ魔法を選ぶ。炎の魔導書ではL2＋R1で火球、L2＋R2で大火球を一度だけ詠唱し、L2を離しても火遁は追加で出ない。[構えの入力と消費MPの試験](../../Assets/Tests/PlayMode/ExpeditionActionAnimationMockPlayTests.InputTiming.cs)

光波剣は武器スキルを押したまま弱攻撃で弧月、強攻撃で満月を放つ。どちらも技の知力係数を使う。

両武器とも強攻撃を溜め切ったときだけ追加弾に4 MPを使う。途中で離すと通常の強攻撃になり、追加弾のMP消費はない。MPが足りなければ近距離の判定だけを出す。通常の弱・強と両立する魔法は武器の一部とし、構えからの火球には毎回MPを必要とする。コアで個別の技を上書きできる。魔導書に熾火のコアを付けると構え強が三連射になる。

検証シーンは訓練用の固定武器の `WeaponActions.heavy` に追尾弾を設定する。詠唱時間・消費MP・回復量・状態異常の持続時間は技の設定を使う。シスターと敵の魔法も各自の設定から決まる。

## 依存
- 入力: DataContainer（CharacterVitals: MP消費、CombatStats: 発射時の攻撃入力捕捉）、DamageSystem（ダメージ計算）、InputSystem（魔法入力）
- 出力: 弾丸生成・飛翔・ヒット判定、ダメージ/回復/バフの適用

## アーキテクチャ準拠
- SoAコンテナ経由でキャラクターデータにアクセス（GetComponent排除）
- `ProjectileManager3D` が固定tickで弾の移動・寿命・接触を管理する
- 作者入力は `AttackInfo` / `ActionDefinition`。登録時に `ActionCatalog` が値を捕捉し、発射用の値型 `MagicDefinition` を作る

### 技の登録と追加弾のデータ（#562）

[ActionCatalog](../../Assets/MyAsset/Runtime/Combat/ActionCatalog.cs) は技名、倍率、属性、攻撃特性、ガードとアーマーへのダメージ、ジャストガード耐性、ノックバックを [AttackMotionData](../../Assets/MyAsset/Core/Combat/AttackMotionData.cs) にまとめる。装備元は `Entry.equipmentSource` で指定する。[MagicDefinition](../../Assets/MyAsset/Core/Combat/Magic/MagicDefinition.cs) の対応する9欄は公開のシリアライズ形式を保つため残し、登録時には設定しない。追跡中のアセットとスクリプトにこれらの旧欄を読み出す設定や反射による参照は見つからなかった。

消費量は行動定義、入力受付時間は `AttackExecutionSettings`、連続命中は `repeatHits` で決める。`AttackMotionData` の `actionName`、`staminaCost`、`mpCost`、`maxHitCount`、`inputWindow` は [変換のテスト](../../Assets/Tests/EditMode/CombatDataHelperTests.cs) が保証する公開値として維持する。`ActionCatalog.Entry.projectile` も登録時の弾の有無を示す値として維持し、[登録値のテスト](../../Assets/Tests/EditMode/ActionCatalogSnapshotTests.cs) で確認する。

[追加弾の発射](../../Assets/MyAsset/Runtime/Combat/Projectile/ProjectileManager3D.cs) では、基本弾と同じ魔法定義と攻撃データを読み取り専用で渡し、各弾の `BulletProfile` だけを選んで発射時に固定する。登録後の編集や別の詠唱と干渉しないよう、カタログと実行時の追加弾配列、状態付与の配列は別に複製する。

## 3D攻撃弾の子弾（#666）

方向を指定する攻撃技の [ProjectileInfo](../../Assets/MyAsset/Core/ScriptableObjects/AttackInfo.cs) で `childBullet` を設定する。基本弾・追加弾ごとに、親弾の進行方向を基準として `count` 発を水平の全角 `spreadAngle` に等分する。子弾は [BulletProfile](../../Assets/MyAsset/Core/Combat/Projectile/BulletProfile.cs) の直進・追尾・速度・寿命・貫通・接触爆発を使う。出現と移動の待ちは0、`spawnAtTarget` は無効とする。地面着弾・回復・支援には設定しない。

| trigger | 発射の条件 |
|---|---|
| `None` | 子弾なし。既存の技の初期値 |
| `OnActivate` | 親弾が待機を終えて飛び始める時に1回 |
| `OnTimer` | 飛行開始から `seconds` 秒後に1回 |
| `OnInterval` | 飛行開始から `seconds` 秒ごと。最小間隔は0.01秒。1更新で複数回をまたいでも各時刻の位置から出す |
| `OnHit` | 貫通中も直撃ごと。ダメージ0のガードを含む。回避・無敵・爆風の巻き込み・壁・寿命切れは除く |
| `OnFinalHit` | 上記の直撃で親弾の残り命中数が0になった時だけ |
| `OnDestroy` | 親弾が直撃・障害物との接触・寿命切れで消える時。シーン退場や一括回収は除く |

[発射の判定](../../Assets/MyAsset/Runtime/Combat/Projectile/ProjectileManager3D.Contact.cs) は各親弾につき1種類。子弾は親の表示・攻撃入力・対象条件・報酬帰属を使い、反射後は反射側の攻撃になる。命中通知中に射手や被弾者の世代が失効した場合は生成を中止する。起点になった被弾者の枠には再命中せず、孫弾も発射しない。飛翔体の更新中に生まれた子弾は次の固定更新から進む。[時間の境界](../../Assets/Tests/EditMode/ChildBulletConfigTests.cs) と [接触・反射の試験](../../Assets/Tests/PlayMode/SpatialCombat3DPlayTests.ProjectileContact.cs) を参照。

## 現行実装

- **3D** [ProjectileManager3D](../../Assets/MyAsset/Runtime/Combat/Projectile/ProjectileManager3D.cs) が移動、追尾、3Dの衝突判定と命中処理を行う。
- **3D通常弾の発射** `AttackInfo` の `projectileCount` が未設定なら1発を向いている方向へ放つ。単体を指定した場合は発動時に射程と射線を確認し、照準が有効ならその方向を基準にする。複数弾は `spreadAngle` の全角に収まるよう初期方向を水平に等分し、照準の仰角は保つ。0度では指定数を同じ方向へ放ち、各弾が個別に命中する。ちょうど360度では同じ方向を重ねず全周を等分する。登録時は0〜360度の有限値を受け付ける。単体照準の追尾弾はそれぞれの初期方向から同じ標的へ旋回し、マルチロックでは有効な対象へ1発ずつ割り当てる。[3D実行と発射](../../Assets/MyAsset/Runtime/Combat/GameActionRuntime.SpatialCombat.cs)
- **詠唱と発射** `Execute3D` で共通アクションを開始する。`GameActionRuntime` は行動の `Active` 到達を受け取り、実行IDを付けて3Dのマネージャーへ発射を渡す。魔法入力では `PlayerCharacterInput3D` が選択中の魔法と入力時の `ActorRef` を保持して固定更新に渡す。
- **固定術者の詠唱開始**　[固定術者](../../Assets/MyAsset/Runtime/Combat/ProximityAttack3D.cs)は通常時と混乱解除後、指定した騎士との水平距離を使う。混乱中は同じ物理世界で現在敵対している、生存中かつ消失していない個体のうち、水平距離が最短の相手を選ぶ。同距離なら個体番号が小さい方を優先する。発動距離以内に相手がいなければ詠唱しない。暁鐘の発動距離7.5 mの術者は、騎士が10 m、元の味方が3 mなら混乱中だけ詠唱する。両者を入れ替えると通常時と解除後だけ詠唱する。
- **固定術者のロック**　飛翔体の主標的には詠唱の基準にした個体を世代付きで渡す。[複数ロックの選定](../../Assets/MyAsset/Runtime/Combat/MultiLockTargeting3D.cs)では主標的を優先し、射程・対象レイヤー・現在の敵対関係で適否を判定する。発射前に混乱を解除した場合と発射済みの弾を区別する。[距離と実際のロックの試験](../../Assets/Tests/PlayMode/SpatialCombat3DPlayTests.Confusion.cs)
- **飛翔体の撃破報酬**　攻撃の帰属は発射時に記録し、反射時は反射した術者に移す。待機時間がある弾は、実際に飛び始めるときに所属を確認する。[報酬の受領条件](LevelUpSystem.md#レベルアップフロー)
- **発射位置** キャラクターの `VisualRoot` 直下に `ShotAnchor` を置く。見た目を分けないキャラクターは本体直下を使う。アンカー未設置時は `attack3D.localCenter` を使い、旧2Dの `spawnOffset` は重ねない。照準・マルチロックと発射位置を揃えるため、[発射位置の解決](../../Assets/MyAsset/Runtime/Combat/MultiLockTargeting3D.cs) を共有する。`spawnAtTarget` の弾は有効な標的の中心に出現する。標的を取得できない場合や待機中に標的が消えた場合は射手の発射位置に戻す。無効になった世代から同じハッシュの別個体へロックを引き継がない。地面着弾弾は予告した床を固定したまま発射位置だけを変える。
- **二段階の待機** `appearDelay` 秒は非表示、続く `moveStartDelay` 秒は表示して待つ。両方とも固定更新で発射位置に追従し、寿命・加速・接触・反射・ロック警告・AIの接近弾数は飛び始めてから有効にする。待機が終わった更新は残り時間だけ進む。旧 `spawnDelay` の値は非表示時間として引き継ぐ。待機中の射手の死亡・登録解除・世代交代では弾と着弾予告を回収する。
- **個別の追加弾** `AttackInfo.projectileInfo.additionalShots` に直進・追尾の `BulletProfile` を並べると、基本の `projectileCount` 発に各設定が1発ずつ加わる。追加弾の `spreadAngle` は照準からの水平角度で、負が左、正が右。各弾の速度・加速・寿命・追尾・発射位置・待機時間を個別に指定できる。マルチロックでは標的ごとに基本弾1発と追加弾1組を放つ。床を予告する地面着弾弾は引き続き単発。MP消費と入力受付は共通アクション1回分で、`Active` 到達時に全弾を登録し、その後に行動が中断しても登録済みの弾は残る。連射を中断した直後も、最後の待機弾が射出口を離れるまでは次の射撃を受け付けない。[登録時の検査と複製](../../Assets/Tests/EditMode/ActionCatalogSnapshotTests.cs) と [待機・位置・命中の検証](../../Assets/Tests/PlayMode/SpatialCombat3DPlayTests.ProjectileLaunch.cs) を参照。
- **貫通と接触爆発** `projectileInfo.pierceCount` は直撃後に貫通できる人数で、直撃は最大 `pierceCount + 1` 人。地面着弾を使わずに `aoeRadius` を正にすると、攻撃弾が人に当たるたび接触時の弾の中心から遮蔽のない範囲に同じ攻撃を適用する。追加弾は `hitLimit`（総直撃人数、未設定は1）と `explodeRadius` で個別に設定する。1発につき各対象の世代ごとに1回だけ命中する。爆風を受けた相手への再直撃はなく、爆風の人数は貫通回数を消費しない。壁や装置は貫通しない。地面着弾は直進単発で貫通なし、回復・支援弾は爆発なし。[重弩](../../Assets/MyAsset/Data/PLACEHOLDER_ExpeditionHeavyBolt3D.asset) は1人を貫通し、重弩と熾火の[三連火矢](../../Assets/MyAsset/Data/PLACEHOLDER_ExpeditionCinderVolley.asset) は初弾だけ半径1.4mの爆風を起こす。[命中の検証](../../Assets/Tests/PlayMode/SpatialCombat3DPlayTests.ProjectileContact.cs)

- **接触の順序**　同じ固定更新内では各弾の発射待ち時間と接触までの距離・速度から到達時刻を求め、早い順に処理する。時刻が等しい場合だけ発射登録順を使う。表示と発射もそれぞれの待機が終わる時刻で射手を確認する。先に寿命が尽きた弾は再判定しない。直撃・反射・起爆・地面着弾の後は他の弾を含めて残った区間を再検査し、貫通後の接触も同じ規則で比較する。
- **回避中の貫通**　貫通可能な攻撃弾が回避無敵の個体に触れたら、同じ個体への再接触を除外し、直撃人数を減らさずに進む。無効な直撃にはダメージ・状態異常・命中演出・命中派生がない。接触爆発は従来の接触位置を使い、周囲への効果を個別に判定する。通常ガード、非貫通弾、回避以外の無敵による接触は従来どおり扱う。[到達時刻と回避の試験](../../Assets/Tests/PlayMode/SpatialCombat3DPlayTests.ProjectileTiming.cs)
- **回復弾と支援弾** 通常の直進・追尾弾に `MagicType.Recover` と正の `healAmount` を指定すると、命中した生存中の対象のHPを最大値まで回復する。装備の攻撃力、ガード、怯み、武器の攻撃時効果は使わない。状態効果を持たない純回復弾では、HP満タンの個体を自動追尾と接触の対象から外す。`MagicType.Support` は技の `statusEffects` だけを適用する。対象の陣営は `targetPolicy` で設定し、味方への支援は `Friendly` を明示する。通常は射手本人を通過する。対象を `Self` のみに限定した場合や、`Self` を許可して射手本人を明示指定した場合は、回復・支援弾を本人に当てられる。回復・支援では危険弾の警告、反射、爆発物の起爆を行わない。[癒やしの矢](../../Assets/MyAsset/Data/PLACEHOLDER_ExpeditionHealingArrow3D.asset) はMP8で負傷した味方1人のHPを24回復する。予備動作の中断では発射を止め、開始時のMP消費は維持する。[支援の実行テスト](../../Assets/Tests/PlayMode/SpatialCombat3DPlayTests.Restoration.cs)
- **共通契約** [AttackContext](../../Assets/MyAsset/Core/Damage/AttackContext.cs) は攻撃値・倍率・陣営・対象条件・命中時効果を世代付きの [ActorRef](../../Assets/MyAsset/Core/Common/ActorRef.cs) とともに保持する。発射済みの弾は射手の消失や同じhashの再登録後も、元の攻撃入力と発生元を使う。命中時は対象の登録世代と現在の陣営を照合する。[対象条件の共通契約](DamageSystem.md#対象条件の共通契約2026-10-27)
- **回帰テスト** [魔法入力からの発射](../../Assets/Tests/PlayMode/PlayerCombatLoadout3DPlayTests.cs)、[射手消失後に保持する攻撃入力](../../Assets/Tests/EditMode/ActorReferenceSnapshotTests.cs)、[3Dの命中・射手消失](../../Assets/Tests/PlayMode/SpatialCombat3DPlayTests.cs)。

3D追尾弾は `AttackInfo.projectileInfo.homingSearchRadius3D` を正に設定すると、飛翔の固定tickで弾の現在位置から自動索敵する。明示ロックが有効な間はその標的を追う。明示ロックの失効後や初めから指定がないときは、同じ物理空間で射線が通り、範囲・陣営・個体世代の条件を満たす候補を進行方向との角度、距離、個体ハッシュの順で選ぶ。自動標的が射線・範囲・対象条件を外れたら再探索し、候補がなければ現在の方向へ飛ぶ。未設定や0では従来どおり明示ロックだけを追尾する。自動索敵では明示ロックの警告を表示しない。明示ロックのリースを手動で解除した弾と、盾で反射された弾は、自動索敵を終了してその時点の方向へ進む。標的が失効して自動索敵に移った後も、飛翔中の弾に対して発行済みの明示ロックのリースを一度だけ解除できる。最初から自動索敵だけの弾には明示ロックのリースを発行しない。[3D追尾弾の索敵](../../Assets/MyAsset/Runtime/Combat/Projectile/ProjectileManager3D.Homing.cs)

## コンポーネント構成

### ProjectileSystem（旧2D試作の構成）
| コンポーネント | 責務 | MonoBehaviour? |
|--------------|------|---------------|
| ProjectileManager | 発射、固定tick、Coreと表示の同時回収、Prefab別表示プール | Yes |
| ProjectileController | 1弾のUnity表示・Physics2D接触と移動区間の判定 | Yes |
| Projectile | 個別弾の状態・寿命・射手/対象の世代 | No |
| ProjectileMovement | 移動・遅延・寿命・重力を同じ時間幅で計算 | No |
| ProjectilePool | 世代付き貸出とCore状態のプール | No |
| BulletProfile | 弾丸挙動定義（速度・追尾・寿命・特性） | No (Serializable) |

### MagicAction（魔法固有フロー）
| コンポーネント | 責務 | MonoBehaviour? |
|--------------|------|---------------|
| GameActionRuntime / ActionExecutionSystem | 共通アクションの詠唱→Active発射 | No |
| ActionCatalog | 作者入力の検証と登録時snapshot | No |
| MagicDefinition | 発射用の値データ（BulletProfile・AttackContext含む） | No (struct) |

### 旧2Dでの利用関係
```
AttackInfo / ActionDefinition → ActionCatalog → GameActionRuntime
                                              ↓ Active時に1回
                                      ProjectileManager
                                      ↙               ↘
                            Core Projectile      Unity Controller
```

---

## 旧2D実装の管理契約（2026-10-26）

- `GameManager` の固定tickから更新する。tick開始時点の貸出世代を対象にし、その途中で生まれた子弾は次のtickから更新する。
- Core状態とControllerの返却はManagerの同じ経路で行う。返却予約とtick作業は貸出世代を照合し、以前の予約が再利用後の弾に作用しない。Core poolも二重返却・別poolへの返却を受け付けない。
- 遅延を跨ぐtickでは残り時間だけ移動・寿命を進める。RainとGravityの併用で重力を二重適用しない。
- Physics2Dを引き続き衝突境界に使う。移動区間のshape sweepと接触通知を同じ命中経路へ渡す。弾の表示Prefabは登録時に捕捉し、Prefabごとに再利用する。
- `pierceCount` は有限の追加ヒット数（総数は `pierceCount + 1`）。旧 `BulletFeature.Pierce` は寿命まで総数を無視する別の指定として維持する。キャラ別ヒット数は世代単位で数える。
- `aoeRadius > 0` の作者入力は爆発機能へ接続する。範囲対象は被弾通知前に世代付きで捕捉し、通知中の別爆発・全回収から保護する。
- 発射時の攻撃入力と既に受理したアクションの発射保証を維持する。新規発射は消失した射手から受け付けない。発射済み弾とその子弾は元の捕捉済み入力を使う。
- 2026-10-27: `AttackTargetPolicy` と共通 `AttackTargetRules` を近接・弾の接触/sweep・爆発・明示/自動追尾へ接続した。発射元から見た敵対・友好・自分・中立を指定し、発射元の陣営と対象条件は発射時に捕捉、相手の陣営は命中時に確認する。対象外は命中数の消費や爆発・子弾発動より前に除く。詳細と旧直接APIの互換境界は `DamageSystem.md` の「対象条件の共通契約」を参照。

旧2D試作では ShotAnchor と待機時間の二分化、複数Profile は継続項目だった。3D側の [#329](https://github.com/cushionA/Cave-Dungeon/issues/329) の内容は [現行実装](#現行実装) を参照。

## 初期設計案（旧2D試作の履歴）

以下の型定義、Job例、魔法専用フロー、機能分解は2D試作の初期案。修正や機能追加では [現行実装](#現行実装) の契約、コード、テストを参照する。

### 魔法データ定義（MagicDefinition）

```csharp
/// <summary>
/// 魔法1つの全データ。ScriptableObjectとしてエディタで設定。
/// </summary>
public class MagicDefinition : ScriptableObject
{
    [Header("基本")]
    public string magicName;
    public MagicType magicType;         // Attack, Recover, Support
    public int mpCost;
    public float cooldownDuration;

    [Header("詠唱・発動")]
    public CastType castType;           // None, Short, Normal, Long
    public float castTime;              // 詠唱時間（秒）
    public FireType fireType;           // None, Short, Normal, Swing, Special

    [Header("弾丸")]
    public int bulletCount;             // 一度に生成する弾丸数
    public BulletProfile bulletProfile; // 弾丸の挙動プロファイル

    [Header("攻撃")]
    public float motionValue;           // ダメージ倍率
    public Element attackElement;       // 攻撃属性
    public StatusEffectInfo statusEffect;  // 状態異常

    [Header("回復・支援")]
    public int healAmount;              // 回復量（Recover用）
    public StatModifier buffModifier;   // バフ効果（Support用）
    public float buffDuration;          // バフ持続時間

    [Header("サウンド")]
    public string castSfxAddress;       // 詠唱SE（Addressable）
    public string fireSfxAddress;       // 発動SE
    public string hitSfxAddress;        // ヒットSE
}
```

#### Enum定義

```csharp
public enum MagicType : byte
{
    Attack,     // 攻撃魔法
    Recover,    // 回復魔法
    Support,    // バフ・デバフ
}

public enum CastType : byte
{
    None,       // 詠唱なし（即発動）
    Short,      // 短詠唱（0.3秒程度）
    Normal,     // 通常詠唱（1秒程度）
    Long,       // 長詠唱（2秒以上）
}

public enum FireType : byte
{
    None,       // 発動モーションなし
    Short,      // 短発動モーション
    Normal,     // 通常発動モーション
    Swing,      // 振り下ろし（近接魔法）
    Special,    // 専用モーション
}
```

---

### BulletProfile（弾丸挙動プロファイル）

```csharp
/// <summary>
/// 弾丸の移動挙動を定義する。MagicDefinitionに埋め込み。
/// </summary>
[Serializable]
public class BulletProfile
{
    [Header("移動")]
    public BulletMoveType moveType;     // 直進, 追尾, 放物線, 設置, 停止
    public float speed;                 // 初速
    public float acceleration;          // 加速度（正=加速、負=減速）
    public float spreadAngle;           // 複数弾のばらけ角度
    public float homingStrength;        // 追尾強度（0=直進、1=即追尾）

    [Header("寿命")]
    public float lifeTime;              // 生存時間（秒）
    public int hitLimit;                // 最大ヒット数（-1=無限/貫通）

    [Header("特性")]
    public BulletFeature feature;       // 貫通, 爆発, 設置, 反射等

    [Header("子弾")]
    public ChildBulletTrigger childTrigger;  // 子弾発生タイミング
    public BulletProfile childProfile;       // 子弾のプロファイル（再帰的）
    public int childCount;                   // 子弾の数

    [Header("エフェクト")]
    public string bulletVfxAddress;     // 弾丸本体VFX（Addressable）
    public string hitVfxAddress;        // ヒットVFX
    public float bulletScale;           // 弾丸スケール
}

public enum BulletMoveType : byte
{
    Straight,   // 直進
    Homing,     // ターゲット追尾
    Angle,      // 指定角度直進（ターゲット方向から）
    Rain,       // 放物線（上空から降らす）
    Set,        // 設置（動かない）
    Stop,       // 一定時間後に停止
}

[Flags]
public enum BulletFeature : ushort
{
    None          = 0,
    Pierce        = 1 << 0,   // 貫通（ヒットしても消えない）
    Explode       = 1 << 1,   // 着弾時に爆発（範囲ダメージ）
    Reflect       = 1 << 2,   // 壁で反射
    Gravity       = 1 << 3,   // 重力の影響を受ける
    Platform      = 1 << 4,   // 足場として機能
    Shield        = 1 << 5,   // 飛び道具を反射する盾
    AreaEffect    = 1 << 6,   // 設置型の持続範囲効果
    Knockback     = 1 << 7,   // 強ノックバック
}

public enum ChildBulletTrigger : byte
{
    None,           // 子弾なし
    OnActivate,     // 生成時に即子弾
    OnTimer,        // 一定時間後に子弾
    OnHit,          // ヒット時に子弾
    OnDestroy,      // 消滅時に子弾
}
```

---

### 魔法発動フロー

```
┌─────────────────────────────────────────────────────────────┐
│ 1. 発動要求                                                  │
│    MagicCaster.Cast(MagicDefinition, targetHash)            │
│    - MP残量チェック → 不足なら中断                            │
│    - クールタイムチェック → 未消化なら中断                     │
│    - MP消費                                                  │
│    - クールタイム開始                                         │
└─────────────────────────────────────────────────────────────┘
        ↓
┌─────────────────────────────────────────────────────────────┐
│ 2. 詠唱フェーズ                                              │
│    - CastType に応じた詠唱アニメーション再生                  │
│    - castTime 秒待機（async/コルーチン）                      │
│    - 詠唱中にダメージを受けると中断（怯み時）                 │
│    - 詠唱SE再生                                              │
└─────────────────────────────────────────────────────────────┘
        ↓
┌─────────────────────────────────────────────────────────────┐
│ 3. 発動モーション                                            │
│    - FireType に応じた発動アニメーション再生                  │
│    - 発動SE再生                                              │
│    - アニメーションイベントで弾丸生成タイミングを通知          │
└─────────────────────────────────────────────────────────────┘
        ↓
┌─────────────────────────────────────────────────────────────┐
│ 4. 弾丸生成（ProjectileController.Initialize）                   │
│    - ProjectilePool から弾丸オブジェクトを取得                    │
│    - 弾丸数分のBulletを初期化                                │
│    - Job用NativeArray確保                                    │
│    - 初期角度計算（ターゲット方向 + spreadAngle）             │
│    - 複数弾は同時に発射する（angle・emitInterval は #312 で削除）│
└─────────────────────────────────────────────────────────────┘
        ↓
┌─────────────────────────────────────────────────────────────┐
│ 5. 弾丸飛翔（毎FixedUpdate）                                 │
│    ProjectileController.UpdateBullets()                          │
│    - ProjectileMoveJob をスケジュール                            │
│      → moveType別の移動計算（直進/追尾/放物線等）            │
│      → 速度・加速度・回転計算                                │
│    - Job完了後、各BulletのRigidbody2D.velocityに反映        │
└─────────────────────────────────────────────────────────────┘
        ↓
┌─────────────────────────────────────────────────────────────┐
│ 6. ヒット判定（Bullet.OnTriggerEnter2D）                     │
│    - 自分自身除外                                            │
│    - 衝突リスト重複チェック（多段ヒット防止）                 │
│    - MagicType別の処理:                                      │
│      Attack  → DamageSystem.ApplyDamage(DamageData)         │
│      Recover → CharacterVitals.currentHp += healAmount      │
│      Support → StatModifier適用（バフ/デバフ）               │
│    - ヒットVFX・SE再生                                       │
│    - hitLimit-- → 0でBullet消滅（Pierce除く）               │
│    - 子弾トリガーチェック（OnHit）                            │
└─────────────────────────────────────────────────────────────┘
        ↓
┌─────────────────────────────────────────────────────────────┐
│ 7. 弾丸消滅                                                  │
│    - lifeTime経過 or hitLimit到達                            │
│    - 子弾トリガーチェック（OnDestroy）                        │
│    - ProjectilePool に返却                                       │
│    - 全弾丸消滅時: ProjectileController → NativeArray解放       │
└─────────────────────────────────────────────────────────────┘
```

---

### MagicCaster

```csharp
/// <summary>
/// キャラクターに付くMonoBehaviour。魔法の発動を統括する。
/// プレイヤー・NPC・仲間全員が持つ。
/// </summary>
public class MagicCaster : MonoBehaviour
{
    private int _objectHash;
    private CancellationTokenSource _castToken;

    /// <summary>魔法を詠唱→発動する</summary>
    public async UniTask<bool> Cast(MagicDefinition magic, int targetHash)
    {
        ref CharacterVitals vitals = ref GameManager.Data.GetVitals(_objectHash);

        // MP・クールタイムチェック
        if (vitals.currentMp < magic.mpCost) return false;
        if (!CooldownManager.IsReady(magic)) return false;

        // MP消費・クールタイム開始
        vitals.currentMp -= (short)magic.mpCost;
        CooldownManager.Start(magic);

        // 詠唱
        _castToken = new CancellationTokenSource();
        if (magic.castTime > 0f)
        {
            // 詠唱アニメーション開始
            AnimationBridge.PlayCast(magic.castType);
            bool completed = await WaitCast(magic.castTime, _castToken.Token);
            if (!completed) return false; // 詠唱中断（怯み等）
        }

        // 発動モーション
        AnimationBridge.PlayFire(magic.fireType);

        // 弾丸生成（アニメーションイベントから呼ばれることもある）
        SpawnBullets(magic, targetHash);
        return true;
    }

    /// <summary>詠唱中断（怯み時に呼ぶ）</summary>
    public void InterruptCast()
    {
        _castToken?.Cancel();
    }

    private void SpawnBullets(MagicDefinition magic, int targetHash)
    {
        ProjectileController controller = ProjectilePool.GetController();
        controller.Initialize(magic, _objectHash, targetHash);
    }
}
```

---

### ProjectileController

```csharp
/// <summary>
/// 1回の魔法発動で生成される弾丸群を統括する。
/// Job Systemで複数弾丸の移動を並列計算。
/// </summary>
public class ProjectileController : MonoBehaviour
{
    private Bullet[] _bullets;
    private TransformAccessArray _transforms;
    private NativeArray<float3> _velocities;
    private NativeArray<bool> _active;
    private MagicDefinition _magic;
    private int _casterHash;
    private int _targetHash;
    private int _activeBulletCount;

    public void Initialize(MagicDefinition magic, int casterHash, int targetHash)
    {
        _magic = magic;
        _casterHash = casterHash;
        _targetHash = targetHash;

        int count = magic.bulletCount;
        _bullets = new Bullet[count];
        _transforms = new TransformAccessArray(count);
        _velocities = new NativeArray<float3>(count, Allocator.Persistent);
        _active = new NativeArray<bool>(count, Allocator.Persistent);
        _activeBulletCount = count;

        // 初期角度計算
        float baseAngle = CalculateBaseAngle(casterHash, targetHash, magic.bulletProfile);

        // 弾丸生成
        for (int i = 0; i < count; i++)
        {
            float angle = baseAngle + CalculateSpreadAngle(i, count, magic.bulletProfile);
            SpawnBulletAsync(i, angle, magic.bulletProfile).Forget();
        }
    }

    void FixedUpdate()
    {
        if (_activeBulletCount <= 0) return;

        // ターゲット位置更新
        float2 targetPos = float2.zero;
        if (GameManager.Data.TryGetValue(_targetHash, out int _))
        {
            targetPos = GameManager.Data.GetVitals(_targetHash).position;
        }

        // Job実行
        ProjectileMoveJob job = new ProjectileMoveJob
        {
            profile = _magic.bulletProfile.ToNative(),
            targetPosition = targetPos,
            deltaTime = Time.fixedDeltaTime,
            active = _active,
            velocities = _velocities,
        };
        JobHandle handle = job.Schedule(_transforms);
        handle.Complete();

        // 速度反映
        for (int i = 0; i < _bullets.Length; i++)
        {
            if (_active[i])
            {
                _bullets[i].SetVelocity(_velocities[i]);
            }
        }
    }

    public void OnBulletDestroyed(int index)
    {
        _active[index] = false;
        _activeBulletCount--;
        if (_activeBulletCount <= 0)
        {
            Release();
        }
    }

    private void Release()
    {
        if (_transforms.isCreated) _transforms.Dispose();
        if (_velocities.IsCreated) _velocities.Dispose();
        if (_active.IsCreated) _active.Dispose();
        ProjectilePool.ReturnController(this);
    }
}
```

---

### Projectile（個別弾丸）

初期案では命中時に射手の状態を読み、射手の登録解除に合わせて弾を回収する構成を検討した。現行の攻撃入力・命中対象・更新経路は [現行実装](#現行実装) を参照。

### ProjectileMoveJob

```csharp
/// <summary>
/// 弾丸移動のJob System実装。
/// 複数弾丸の速度を並列計算し、メインスレッドでRigidbodyに反映する。
/// </summary>
[BurstCompile]
public struct ProjectileMoveJob : IJobParallelForTransform
{
    [ReadOnly] public NativeBulletProfile profile;
    [ReadOnly] public float2 targetPosition;
    [ReadOnly] public float deltaTime;
    [ReadOnly] public NativeArray<bool> active;

    public NativeArray<float3> velocities;

    public void Execute(int index, TransformAccess transform)
    {
        if (!active[index]) return;

        float2 currentPos = new float2(transform.position.x, transform.position.y);
        float2 velocity;

        switch (profile.moveType)
        {
            case BulletMoveType.Straight:
                velocity = CalculateStraight(transform, profile);
                break;

            case BulletMoveType.Homing:
                velocity = CalculateHoming(currentPos, targetPosition, transform, profile);
                break;

            case BulletMoveType.Rain:
                velocity = CalculateRain(currentPos, targetPosition, profile, deltaTime);
                break;

            case BulletMoveType.Angle:
                velocity = CalculateAngle(currentPos, targetPosition, transform, profile);
                break;

            default:
                velocity = float2.zero;
                break;
        }

        // 加速度適用
        float currentSpeed = math.length(velocity);
        float newSpeed = currentSpeed + profile.acceleration * deltaTime;
        if (newSpeed > 0 && currentSpeed > 0)
        {
            velocity = math.normalize(velocity) * newSpeed;
        }

        velocities[index] = new float3(velocity.x, velocity.y, 0);
    }
}
```

---

### 連携アクションとの統合

CoopAction で使う支援魔法もMagicSystemを通じて発動する:

```
CoopActionManager.TryActivate()
    → CoopActionBase.ExecuteCombo()
    → MagicCaster.Cast(healMagic, targetHash)  // 回復魔法の場合
    or
    → 独自処理（ワープ等、MagicSystem不使用のものもある）
```

連携が魔法を使う場合:
- MP消費はCoopAction側で管理（無料判定あり）
- MagicCaster.CastにはMP消費をスキップするオプションを用意

```csharp
public async UniTask<bool> Cast(MagicDefinition magic, int targetHash,
                                 bool skipMpCost = false)
```

---

### インタフェース
- `MagicCaster.Cast()` → 外部からの魔法発動要求
- `MagicCaster.InterruptCast()` → 怯み時の詠唱中断
- `DamageSystem.ApplyDamage()` → 攻撃魔法のダメージ処理
- `GameManager.Events.OnMagicCast` → UIフィードバック（MP減少表示等）
- `ProjectilePool` → 弾丸オブジェクトのプーリング

### 機能分解

#### ProjectileSystem（飛翔体基盤 — 全発射元共通）
| 機能名 | 説明 | テスト種別 | 優先度 |
|--------|------|-----------|--------|
| Projectile_Movement | BulletMoveType別の移動計算（直進/追尾/放物線） | EditMode | High |
| Projectile_HitDetection | 命中判定とremainingHits管理 | EditMode | High |
| Projectile_Lifecycle | 弾丸の生成・消滅 | EditMode | High |
| Projectile_MoveJob | Job Systemでの並列移動計算 | EditMode | Medium |
| Projectile_ChildSpawn | 子弾の再帰的生成 | EditMode | Medium |
| Projectile_Pool | 弾丸オブジェクトのプーリング | EditMode | Medium |

#### MagicAction（魔法固有フロー）
| 機能名 | 説明 | テスト種別 | 優先度 |
|--------|------|-----------|--------|
| Magic_CastFlow | 詠唱→発動モーション→ProjectileSystem呼び出し | EditMode | High |
| Magic_HitProcessing | MagicType別のヒット処理（攻撃/回復/バフ） | EditMode | High |
| Magic_CastInterruption | 詠唱中断（怯み時） | EditMode | Medium |

### 設計メモ
- **ProjectileSystemは全飛翔体の共通基盤**。魔法弾、スキル衝撃波、チャージ弾、敵遠距離攻撃が全て同じ仕組み
- 参考コードの責務分離を継承しつつリネーム（BulletController→ProjectileController等）
- プレイヤーもNPCも同じMagicCasterを使う（発動トリガーが入力かAI判定かの違いだけ）
- WeaponSystemのスキル・チャージ攻撃はMagicCasterを経由せずProjectileControllerを直接呼ぶ
- BulletProfileの子弾は再帰的定義（子弾のプロファイルが子弾を持てる）
- 連携アクションはskipMpCostオプションでMagicCasterを再利用可能
- Section1のAttackMotionDataは近接攻撃モーション用。飛翔体を伴う攻撃はBulletProfile経由
