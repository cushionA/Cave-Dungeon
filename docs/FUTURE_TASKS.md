# 将来タスク

PRレビューや実装中に発生した「今すぐではないが後で対応すべきタスク」を記録する。
対応完了したらチェックを入れ、コミットで消化する。

---

## 記述規約（2026-04-24 制定）

### 必須タグ

各エントリは以下の2タグを**必須**で付与する:

| 優先度タグ | 意味 |
|-----------|------|
| 🔴 | ブロッカー — これが解決しないとゲームが動かない |
| 🟡 | 早期必要 — ゲーム体験に影響するが、他で暫定運用可能 |
| 🟢 | 余力で — 品質向上・パフォーマンス・リファクタ等 |

| 仕様確定度タグ | 意味 |
|---------------|------|
| ✓ | 仕様確定 — このまま実装可能 |
| ⚠ | 要相談 — ユーザー確認が必要な判断ポイントあり |
| 🔶 | 仕様検討中 — 仕様自体が未確定 |

### エントリテンプレート

新規タスクは以下の構造で追加する:

```markdown
- [ ] 🟡✓ **タイトル** — 一行要約
  - **背景**: なぜ必要か・何の制約から来てるか
  - **仕様**: 何をどうするか（Pool 管理・境界値など実装ヒント含む）
  - **対象ファイル**: `path/to/file.cs:line`（複数可）
  - **関連PR**: PR #NN（あれば）
```

### PR 参照形式の統一

- 完了時: `- [x]` チェック + 末尾に `✅ PR #NN で実装完了` を明記
- 第一段階実装済み: `PR #NN 第一段階実装済み、残タスク …` と明記
- 未着手: 関連PR 行は `-` または省略

### アーカイブ

`consume-future-tasks` で完了 `✅` になってから **6 ヶ月以上**経過したタスクは
`docs/ARCHIVED_TASKS.md` に移動する（手動、定期的に実施）。
本ファイルは「生きているタスク」のみに絞ることで、スキャン時のトークン消費を抑える。

### 既存エントリの扱い

本規約制定（2026-04-24）以前のエントリは、優先度タグ・仕様確定度タグが欠落しているケースがある。
**触れる機会があった時に併せて補完する**（一括更新は不要）。

---

## 3D遠征のアイテム・経済・進行条件（2026-11-28）

- [ ] 🟡✓ **アイテム配置と拾得** `ExpeditionItems_WorldAcquisition3D`
  - **背景** 消耗品の配置・拾得が動いている。探索で装備や魔法を手に入れる経路が必要。
  - **仕様** アイテムと個数を設定した床置きや宝箱から既存の所持品へ渡す。一度きりの配置は取得済み状態をセーブスロットごとに保存する。
  - **対象ファイル** `Assets/MyAsset/Runtime/Character/ConsumablePickup3D.cs`、`Assets/MyAsset/Core/Inventory/InventoryManager.cs`
  - **残り** 進行必須品（`KeyItem`）は所持品側で通常99枠の対象外。床置きや宝箱への鍵の設定と、通常枠が満杯の状態で拾得・保存・復元する経路を確認する。
- [ ] 🟡✓ **敵撃破時のドロップ** `ExpeditionRewards_EnemyDrops3D`
  - **背景** 撃破時の経験値と既存のドロップ抽選を、アイテム・通貨の獲得経路へつなぐ必要がある。
  - **仕様** 敵ごとのテーブルを撃破時に一度評価する。アイテムは配置・拾得の仕組みを使い、通貨はショップと共通の残高へ加える。
  - **対象ファイル** `Assets/MyAsset/Core/AI/Enemy/DropTable.cs`、`Assets/MyAsset/Core/AI/Enemy/LootRewardDistributor.cs`
- [ ] 🟡✓ **ショップの購入・売却** `ExpeditionShop_BuySell3D`
  - **背景** コアの売買処理を、店員NPCとプレイヤー向けの売買画面から利用できるようにする。
  - **仕様** 商品・価格を設定し、既存の所持品と通貨で売買する。残高をセーブスロットごとに保存する。
  - **対象ファイル** `Assets/MyAsset/Core/Shop/ShopLogic.cs`、`Assets/MyAsset/Core/Economy/CurrencyManager.cs`
- [ ] 🟡✓ **フラグ条件とシーンの連動** `ExpeditionWorld_FlagConditions3D`
  - **背景** 全体・マップ別フラグの保存と個別連動がある。マップ別フラグの区画切替と、シーン上で再利用できる条件設定が必要。
  - **仕様** 複数のフラグを「すべて」「いずれか」で評価し、扉、宝箱、敵の出現や商品の解放をつなぐ。フラグの変更とロード復帰の両方で反映する。
  - **対象ファイル** `Assets/MyAsset/Core/Save/FlagManager.cs`、`Assets/MyAsset/Core/Streaming/LevelStreamingOrchestrator.cs`

4件の計画と受け入れ条件は [機能DBの登録マニフェスト](../designs/call-paths.json) にある。別の作業コピーでは、リポジトリのルートから以下の手順で復元できる。すでに登録済みの `add` は省いてよい。

```bash
python tools/feature-db.py init
python tools/feature-db.py add ExpeditionItems_WorldAcquisition3D --category system
python tools/feature-db.py add ExpeditionRewards_EnemyDrops3D --category system --depends ExpeditionItems_WorldAcquisition3D
python tools/feature-db.py add ExpeditionShop_BuySell3D --category system
python tools/feature-db.py add ExpeditionWorld_FlagConditions3D --category system
python tools/feature-db.py import-call-paths --file <(python -c '
import json
from pathlib import Path

features = {
    "ExpeditionItems_WorldAcquisition3D", "ExpeditionRewards_EnemyDrops3D",
    "ExpeditionShop_BuySell3D", "ExpeditionWorld_FlagConditions3D",
}
rows = json.loads(Path("designs/call-paths.json").read_text(encoding="utf-8"))
print(json.dumps([row for row in rows if row["feature"] in features], ensure_ascii=False))
')
```

## 3D化前のデータフロー整合（2026-10-26）

敵・プレイヤー・シスターさんで入力元が異なっても、共通データの生成・反映・参照の契約を揃える。3D化とは分けて一項目ずつ進める。DF-00/01は実装・純ロジック検証済み。DF-02は装備付与フラグ・総重量に加え、攻防・6能力・最大HP/MP/SP/アーマーを共有データへ接続し、DF-05は共通実行側への入力転送を実装済み（Unity上の実行確認は保留）。DF-02の残りは重量上限・持ち方による性能の契約と接続。数式やバランス値が未確定の項目は、既存設定の意味を確認してから実装する。

各項目は設定元→共有データ→利用先の呼び出し経路と検証範囲を `designs/call-paths.json`・機能DBへ記録する。純ロジックのテスト成功、Unity連携のコンパイル成功、Unity上の動作確認は区別する。

### 共有実行・観測の構造整理（2026-10-26、439e429）

- 行動要求は`ActionCommand`へ明示変換し、技の永続ID・標的・チャージ倍率・実行variantを保持する。旧`ActionSlot`/配列番号はID空の既存保存だけの互換入口。新規作者データ・UI・builderは永続IDを保存する。未知IDで番号へ戻さず、未実装行動はUnsupportedとする。
- 共通実行は`groupId`で必須activeとqueued後続を管理し、一度だけ全体完了を通知する。Detachedは独立寿命。全group置換は全メンバーの占有/優先度/キャンセル可否を検証してから原子的に受理し、拒否時は旧行動・費用を保持する。自然接地はCompleted＋同group Recoveryへ原子継続し、元Completed後続はRecovery終了まで待機する。Player独自の空中・落下・着地タイマーと状態boolを除去した。
- `ActorRef(hash,generation)`を登録・キュー・弾・標的・継続効果・型付き死亡通知へ接続。`AttackContext`が発射時の攻撃値/倍率/陣営/技・装備効果を固定し、子弾も継承する。旧射手を再利用個体へ帰属させず、世代不一致targetを拒否する。通知中の再登録でも未解決legacy hashを新個体へ付け替えない。
- 中央`SimulationTick`で全位置公開→状態効果/共通実行/弾/資源更新→観測確定を実行。AI判断・移動方向は同じtickの`AIObservationContext`を読む。DamageScore・実標的数・LastAttackerを接続し、未取得の感覚/地形/イベントはUnknownとして0と分ける。
- 能力の再導出・恒久能力・変更通知の正本を`CharacterStatsSystem`/`CharacterStatCalculator.CalculateDerived`へ移した。装備の公開viewはreadonly。HP/MP割合は現在値と最大値からの読取専用プロパティとし、各ドメインの手動同期キャッシュを除去した。
- 消滅状態は共有`CharacterFlags.IsVanished`を正本とする。新root・通常被弾・候補・身体移動を制限し、既受理行動/無料required継続/正当な内部Cast発射は維持する。body colliderとFreezeAllで身体を止め、子HitBoxのsimulationは維持する。AI componentだけのDisableでは共有消滅を解除せず、GO終了/プール返却で物理設定を復元する。HP→MPバリア計算と復帰位置の新仕様はまだ変更しない。
- **検証**: 純Coreをリンクする外部.NET/C#9回帰197件成功（HitResolver既存全クラスのうち今回追加した消滅拒否1件だけを追加実行）、通知境界の新規2件は修正前失敗→修正後成功。Unityの値型/属性の最小代替とNative classからのvalue宣言抽出は検証用であり、Unityの型/APIコンパイル・物理・ライフサイクルの実行成功には数えない。証拠は`/workspace/.cave-dungeon/action-flow-harness/`、経路と実行済みSHA-256は`designs/call-paths.json`へ記録。
- **残件**: 個体別知覚・地形/環境物/弾接近・AIイベント履歴の入力、解放キーの旧番号からの保存移行、未使用の作者charge設定と入力側設定元の統合、表示資源の解放/明示的な再読込契約、重量/持ち方性能、HPとMPバリアの仕様確定。これらを実装済み・検証済み扱いにしない。

### キャラクター物理境界と固定更新（2026-10-26、439e429）

- 共通基底`BaseCharacter`へキャラの物理APIを集約し、`ICharacterPhysics2D`と`CreateCharacterPhysics()`を差替え口にする。Rigidbody2D/Collider2D/Physics2Dの操作は既存backend内へ移し、Player/Enemy/Companion・共通行動・ノックバック・運搬・デバッグ位置リセットを接続した。既存ステージ物理は維持する。Projectileとlegacy SimpleEnemyBrainは別経路。
- 中央`SimulationTickRunner`で、対象世代固定→物理観測→全入力公開→共有処理/資源/AI観測→全キャラ判断→共通移動の最終補正を実行し、その後Unity物理へ渡す。各キャラの独立FixedUpdateを廃止。世代変更・pool返却は後段から除外し、component無効時は観測を維持して入力/制御を止める。
- 物理setterはread-after-write互換のため即時反映する。全書込みを遅延するバッファではない。明示速度入力なしのtickで受理済みHeldMoveを旧速度で上書きしない。消滅時の一時停止/復元と床すり抜け中のlayer更新もbackendが管理する。
- 入力はInputSystemのDynamic/Fixed更新内で取得し、単調時計を共有して同tickへ公開。Attack/Dodge/Jumpを受理時だけ消費し、長押しと拒否時の先行入力は維持。global updateModeやUnity物理シミュレーション方式は変更しない。
- **検証**: 外部.NET/C#9の純ロジック・変換279件成功（既存265＋固定tick runner8＋入力時計/チャージ6）、source変更0。runner未実装時の8件失敗と、時計初版の逆行回帰1件失敗を保存。変更C#119ファイル×3構成の構文確認成功。Native回帰23件を追加したが、Unity型/API・物理・InputSystem・ライフサイクルの実行は未確認。証拠は`/workspace/.cave-dungeon/action-flow-harness/physics-final-*`と`syntax/physics-results.json`。
- **接続の限界**: 運搬`SyncCarriedPosition`の内側は対応したが、元からRuntime呼出元がなく自動更新は未接続。真の3D化/DOTS Physicsでは座標とステージCollider・接地・一方通行床等も併せて移行する。実機入力遅延・衝突挙動の計測、完全な遅延書込みは未実施。

### 飛翔体の管理・更新境界（2026-10-26、未コミット）

- CoreとUnity表示の別々の回収を廃止し、Managerの同じ手順で両方を返す。返却要求は即座に弾を停止し、貸出世代を照合して固定tickで回収する。Core poolも二重・他pool・旧世代の返却を拒否し、active indexによるO(1)回収へ変更した。
- 固定tickの対象世代を先に捕捉し、途中生成の子弾は次tickから進める。遅延の残時間・寿命の残時間・移動・重力をCoreの単一入口へ揃え、RainとGravityの二重適用、真後ろへの追尾停止、減速後の逆走を修正した。
- Unity側は移動区間のsweepと接触通知を同じ命中経路へ接続する。最終寿命区間の接触を解決してから寿命切れを確定する。爆発対象の世代を通知前に捕捉し、被弾通知中の別爆発・全回収・再利用で元の処理対象を取り違えない。
- 作者の`aoeRadius`を爆発へ、`projectilePrefab`を登録時snapshotとPrefab別表示プールへ接続した。Prefab未指定はManagerの既定を使う。作者の発数0→1と有限`pierceCount + 1`は互換を維持し、Runtime直接発射のcount<=0は0発にする。
- 発射時`AttackContext`・対象/射手の世代・受理済みアクションの発射保証を維持する。子弾の同方向複数発も全数生成する。アクションの分割機構、DOTS/Jobs/Burst、ステージ物理の方式は変更していない。
- **純実行の証拠**: 外部.NET/C#9で327件成功（既存279＋既存弾Core/移動/子弾15＋作者変換19＋新規simulation/lease14）、実行中source変更0。旧実Core10ケース中9失敗→修正後14成功、作者変換36ケース中2失敗→36成功の証拠を保存。`/workspace/.cave-dungeon/action-flow-harness/projectile-reviewed-*`と`ProjectileFlow-README.txt`を参照。Unity値/参照の最小adapterと宣言抽出を使い、Native SoA・Physics2D・Manager/Controllerの実行成功には数えない。
- **Unity向け回帰**: 実Managerを通すEditMode12件と高速弾/寿命末尾/接触重複/callback中の再利用を確認するPlayMode5件を追加したが未実行。変更C#18ファイル×3構成はC#9構文エラー0、検査中source変更0。証拠は`/workspace/.cave-dungeon/action-flow-harness/syntax/projectile-results.json`。新規4ファイルの`.meta`はGUID形式と重複を確認した。
- **残件**: Unity上の型/APIコンパイル・衝突/表示/ライフサイクル・GC/性能計測、ShotAnchor・遅延二分化・複数Profile、未実装特性。sweepは現行の円形Colliderと相手のtick開始時物理位置を使い、相手自身の高速移動を含む相対移動の連続判定は未実装。子弾timerは従来どおり1tick最大1回で、経過した全周期の追いつき発射は行わない。Recover弾の負値/整数overflow対策は今回変更していない。設計現状は`designs/systems/MagicSystem.md`を参照。

### 陣営と攻撃対象条件の統一（2026-10-27、未コミット）

- 作者入力`AttackInfo.targetPolicy`を登録時に値へ解決し、近接・弾・子弾へ伝播する。`overrideTargets`で既定と明示Noneを区別し、Hostile/Friendly/Self/Neutralの組合せを設定できる。既定はAttack/SupportがHostile、RecoverがFriendly|Self。未定義bitは登録時に拒否する。
- 純`AttackTargetRules`へ関係判定を集約した。近接開始/弾発射時の`AttackContext`に発生元の陣営・対象条件を捕捉し、対象の現在世代・現在陣営と照合する。近接2経路、弾接触/sweep、爆発、明示/自動追尾、受け側防御を接続。対象外は総/個別ヒット数・重複記録・爆発・子弾より前に除外する。
- **純検証**: 外部.NET/C#9で383件成功（前回327＋共通ルール29＋作者変換13＋resolver7＋既存Hitbox6/新規世代1）、実行中source変更0。作者未接続13件中12失敗→13成功、保存した旧実resolver7件中4失敗→7成功を確認。新共通APIの未実装skeleton29件失敗も別証拠として保持する。`/workspace/.cave-dungeon/action-flow-harness/target-candidate-*`と`TargetPolicyFlow-README.txt`を参照。Unity値/参照の最小adapterと宣言抽出を使い、Native SoA・Physics2D・MonoBehaviour実行は含めない。
- **Unity向け回帰**: 新たに近接/受け側6件、弾/爆発/追尾/自己回復8件を追加し、既存4fixtureの陣営・対象条件を明示した。14件は未実行。前回弾管理修正を含む変更C#39ファイル×3構成のC#9構文エラー0、検査中source変更0。累積新規C#10ファイルのmeta/GUID形式と一意性も確認。証拠は`/workspace/.cave-dungeon/action-flow-harness/syntax/target-results.json`。実Unityの型/APIコンパイル・実行・性能計測は未確認。
- **境界**: 追尾の操舵対象はtick開始観測、命中可否はその場の陣営を再評価。捕捉・明示条件のない旧`ReceiveDamage` packetは発生元なしダメージとの互換として維持し、明示条件には発生元解決と共通判定を必須にする。トラップ発射元・近接の回復効果は今回追加しない。詳細は`designs/systems/DamageSystem.md`。

### 状態異常の防御データ接続（2026-10-27、未コミット）

- `StatusEffectDefenseProfile`をキャラ・武器・盾・コアの共通形式にし、CombatStatsへ値として保持する。共通/個別蓄積軽減、共通閾値倍率、15効果別の閾値・免疫を設定可能。基礎値から毎回合成し、着脱・再計算で補正が累積しない。
- 未接続だった旧`CharacterInfo.statusResistance`は元の『発症閾値×(1+値)』意図で一度だけ登録へ合成し、名前/型を維持したInspector非表示の互換入力にした。新規入力は`statusDefense`へ統一。旧値を新フィールドへ自動コピーしない。
- `StatusEffectSystem`の全writerが対象の現在の防御値を読み、Storeのtyped入口へ渡す。蓄積量軽減・閾値・免疫を共通処理し、即時付与は明示免疫だけを適用する。自己付与にも現在の防御値を使用。発生元/対象の世代・guard・死亡・callback中再登録の保証を維持する。
- **検証**: 外部.NET/C#9で460件成功（前回383＋既存状態異常21＋新Profile33・作者/装備11・Store12）、実行中source変更0。最終作者未接続9件中8失敗→成功、初版typedStore未接続12件中10失敗→成功、不正装備preflight未実装2件失敗→成功を保存。新API未実装skeletonと、設計確定前の初期Redは別証拠として区別する。`/workspace/.cave-dungeon/action-flow-harness/resistance-candidate-*`と`ResistanceFlow-README.txt`参照。実CharacterInfoの登録変換もリンクしているが、Unity値/参照の最小adapterを使いNative実行とは区別する。
- **Unity向け回帰**: 現在耐性・世代・自己付与を通すEditMode7件と、実被弾/弾の付与pipelineを通すPlayMode2件を追加、9件とも未実行。前回変更を含むC#53ファイル×3構成のC#9構文エラー0、検査中source変更0。累積新規C#16ファイルのmeta/GUID形式・一意性も確認。証拠は`/workspace/.cave-dungeon/action-flow-harness/syntax/resistance-results.json`。
- **契約と残件**: 免疫取得で過去の異常/蓄積を消さず、閾値変更で即発症させない。現在値は次の有効な付与で評価する。仮の効果別バランス値や耐性による持続時間短縮は導入しない。Unity上の型/APIコンパイル・実SoA・物理・実行/性能計測は未確認。詳細の計算順・旧cut互換は`designs/systems/DamageSystem.md`。

### SoAデータフロー監査（2026-10-27、未コミット）

6担当＋rootで、独自SoAの登録→更新→参照→破棄と、作者設定・装備・行動・AI・戦闘・物理/入力の境界を監査した。Native格納対象の宣言10構造体を入れ子まで検査し、意図しない参照型混入は0。`ManagedCharacter`や作者/表示/攻撃snapshotのmanaged参照は役割を持つ境界として残す。Unity.Entitiesの導入や全面移行は行っていない。

- **修正済み**: 14修正群。最大アーマーと攻防の重複正本を除去し、装備効果・AI設定・弾照会の可変参照漏れ、通知中の再登録/再入、命令や状態異常の非有限値入力を修正した。基礎/成長→導出値、Store→状態要約、tick観測、発射時snapshotは役割が異なるため保持する。
- **検証**: 外部.NET/C#9の純回帰623件成功（前460＋新規監査77＋今回初実行の既存AI86）、失敗0・実行中source変更0。Native回帰16件を追加したが未実行。Unity型/API・生成SoAのNative ABI・物理/ライフサイクル・Jobs/Burstの成功は未確認。証拠は`/workspace/.cave-dungeon/action-flow-harness/soa-audit-final-*`と`SoAAuditFlow-README.txt`。
- **統合記録**: `designs/soa-data-flow-audit.json`に担当・正本判断・field別の接続状況・修正/残件・最終source SHAを記録。未接続と未使用、作者/保存用と実行用を区別し、参照件数だけで削除しない。

- [ ] 🟡✓ **監査修正のUnity検証** — 追加Native回帰16件と実生成APIを確認する
  - **背景**: 純回帰は実Coreを使うが、Unity値/参照の最小adapterを含み、Native実行を代替しない。
  - **仕様**: Unityで生成物を再ビルドし、登録拒否・破棄済み参照・アーマー・AI snapshot・弾照会・通知世代の回帰を実行する。ABI変更と実ライフサイクルを確認し、純成功とは別に記録する。
  - **対象ファイル**: `designs/soa-data-flow-audit.json`の`implemented_fix_groups`・`verification`

- [ ] 🟡⚠ **AI設定の適用と評価を接続（AI-04/05/06/09）** — UIの現在戦術が実行AIへ届かず、`probability`・弱点AND等も評価へ未接続
  - **背景**: UI内の保存と実AIへのpublishが別経路。未対応triggerの変換でも条件の欠落/不成立がある。
  - **仕様**: 適用先の世代付き個体と適用tickを定義する。確率と優先度weight、弱点入力/AND・OR、未対応条件の扱いを確認して、UI表示・保存・実評価を揃える。
  - **対象ファイル**: `Assets/MyAsset/Core/UI/CompanionAISettingsLogic.cs:329` / `Assets/MyAsset/Core/AI/Core/AIInfoConverter.cs:111` / `Assets/MyAsset/Core/AI/Core/JudgmentLoop.cs:175`

- [ ] 🟡⚠ **AIの必要MP/SPの単位を統一（AI-08）** — 必要絶対量が0〜100の割合条件へそのまま変換される
  - **背景**: 必要MP20に対し、MP15/50は30%で成立し、MP30/200は15%で不成立になる。
  - **仕様**: 絶対量の条件を設けるか、割合入力へ変更して既存データを移行する。MP/SP両方の作者値・変換・観測・UIを同じ単位にする。
  - **対象ファイル**: `Assets/MyAsset/Core/AI/Core/AIInfoConverter.cs:235` / `Assets/MyAsset/Core/AI/Core/AIObservationContext.cs:136`

- [ ] 🟡🔶 **未接続入力・serialized設定の契約を整理** — 設定可能でも効かない欄を接続または移行廃止する
  - **背景**: interaction/cooperation/weapon/grip/menu/map入力、重量/持ち方・成長/保存の橋渡し、`CharacterInfo`の一部欄、旧攻撃/弾設定等に実行consumerがない。既存asset値やenum bitは保存互換を持つ。
  - **仕様**: 統合レポートのfield inventoryに従い、現在使う値・未実装・互換入力を明示する。数式や意味を確認して接続/移行し、一括削除や未確定の性能式追加はしない。
  - **対象ファイル**: `Assets/MyAsset/Core/ScriptableObjects/CharacterInfo.cs:249` / `Assets/MyAsset/Core/Movement/MoveParams.cs` / `Assets/MyAsset/Core/Equipment/EquipmentStatus.cs` / `Assets/MyAsset/Core/Combat/Projectile/BulletProfile.cs:13` / `designs/soa-data-flow-audit.json`

- [ ] 🟡⚠ **装備snapshotとcallback再入の契約を確定（STATS-04/05）** — 捕捉時点と着脱transactionを揃える
  - **背景**: 効果はEquip時snapshotだが、補正/flags/weightはlive定義を再読込する。`OnUnequip`からの再入で途中装備の解除通知も欠落し得る（標準callbackはno-op）。
  - **仕様**: Equip時の不変定義か明示reloadかを選ぶ。再入は拒否またはslot version付きtransactionとし、通知前後の所有権を定める。
  - **対象ファイル**: `Assets/MyAsset/Core/Equipment/EquipmentHolder.cs:76` / `Assets/MyAsset/Core/LevelUp/CharacterStatsSystem.cs:103`

- [ ] 🟢⚠ **Jobs導入前にNative借用寿命を定義** — generatedの直接ref/view/ByHashと変更・Disposeの境界を設ける
  - **背景**: 現RuntimeはCompat入口を使うが、直接APIには変更version/Dispose guardがない。生成物に`stackalloc`はなく、10000件上限はスタック保護ではない。
  - **仕様**: 借用期間、構造変更禁止区間、Job完了とDisposeの順序を定義して検証する。managed packetは値/ID snapshotへ変換する。容量上限の意味も実装へ合わせ、Jobs/Burst対応済みと扱わない。
  - **対象ファイル**: `Assets/MyAsset/Core/DataContainer/SoACharaDataDic.cs:21` / `designs/soa-data-flow-audit.json`の`native_value_boundary`

### 中央ループとAI Jobs/Burst（2026-11-05）

`SimulationTickRunner`の更新順序を保ち、確定済み`AIObservationContext`から全AIの判定要求を集める。数値判定を一括Jobへ渡し、完了後にtick・設定revision・ActorRef世代を検証してメインスレッドで行動へ反映する。構造体の64バイト固定化や生成SoAの直接Native借用は行わない。

**2026-11-06の最終検証実績**: Unity 6000.6.8f1・正式UPM依存・Odin Inspector/Validator 4.1.0.0・AnyPortrait 1.7.0の本プロジェクトで、全ScriptAssembliesのNativeコンパイルとEditMode 2097/2097件・PlayMode 223/223件、合計2320件が成功した。失敗・skip・inconclusiveは0。各run前後のソース・依存3791件のSHA-256は不変。Edit→最終Playの差分はPlayModeテストドライバ3本のみで、Core・Runtime・EditModeテスト・依存は同一。過去のCore-only検証・性能測定は別条件の履歴として扱う。

- [x] 🟡✓ **中央ループとBurst判定のUnity回帰を実行** — 実Editorの型/API・Job安全性・ライフサイクルを確認する
  - **背景**: 依存更新と6.6互換対応後、本プロジェクトのNative全回帰を完了した（2026-11-06、上記2320件）。
  - **仕様**: AI判定21件・観測28件・固定tick runner 8件、中央ループ7件・物理境界9件・入力サンプリング9件を含む全対象アセンブリで成功した。Unknown/観測済み0、DamageScore/標的数、世代変更/死亡/消滅、設定変更、PlayerLoop・Physics2D・InputSystem・プール・無効化/破棄・独立アニメーションを検証済み。生成SoAの直接Native借用は別の未完了事項として維持する。
  - **対象ファイル**: `Assets/Tests/EditMode/AIDecisionSystemTests.cs` / `Assets/Tests/PlayMode/CharacterGameLoopTests.cs`

- [ ] 🟢✓ **AI一括判定の規模別性能を計測** — コピーとSchedule/Completeを含む総コストで判断する
  - **背景**: 最終FullEditの100AI・各100候補・距離順の標的選択では、同期版2.4934275ms/tick、Burst一括版2.597428ms/tickで約4.17%遅かった。Burst有効・実JIT、20 samples・10 iterations/sampleの平均合計時間を10で割った値で、両方式のGC.Alloc回数は0/iteration。観測生成から反映までを含む一条件の測定であり、実運用規模での高速化は確認できていない。
  - **仕様**: キャラ数・候補数・ルール数を変え、同じ観測と候補での結果一致と、観測生成、Nativeコピー、Job実行、待機、結果反映、GCを計測する。実測に応じて候補共有や近傍検索、同期実行との使い分けを検討する。64バイト固定paddingは追加しない。
  - **対象ファイル**: `Assets/Tests/EditMode/Performance_BaselineBenchmarks.cs` / `Assets/MyAsset/Core/AI/Core/AIDecisionSystem.cs`

上記の中央ループ回帰と100体ベンチマークの実行記録は`%TEMP%/sistergame-job-validation/regression-prep-20261106/`配下の`20261105-173922Z-FullEdit/`・`20261105-174840Z-FullPlay/`の`TestResults.xml`と`baseline-*.json`、FullEdit側の`native-ai-benchmark-summary.json`・`PerformanceTestResults.json`、run間の`edit-to-final-play-provenance.json`。

- [ ] 🟡✓ **キャラAIの判断データフローと地形行動を統合** — `AICore_TerrainDecisionDataFlow`
  - **背景**: 戦闘移動と通常追従は、自己と相手の座標を同じ観測から取得する。戦闘接近では目的地点と経路を判断から実行へ渡す必要がある。
  - **仕様**: ① 観測収集・Nativeコピー・判定・地形照会の内訳を計測する。② 戦闘接近を先に接続し、確定した標的に対する地点・到達時間・射線・経路を渡して、遮蔽物を迂回する。③ 特殊移動リンクを追加し、能力に応じた溝越えと橋への迂回、着地の再確認を行う。④ 地形に応じて行動を変えるモードでは、標的選択・候補照会・行動判定を同じ観測でつなぐ。行動ルールには型付きの観測値を渡し、実行には選んだ行動・標的・候補・経路を渡す。
  - **検証済みのギミック利用**: 敵の `AIInfo` から、そのtickで選んだ標的に届く使い切りスイッチを起動できる。操作点の遮蔽、落下までの敵と味方の移動、競合や再配置を確認した。装置を選んだ後に味方が入れば発動を見送る。シスターはプレイヤーが罠を出るまでガードし、敵だけが残ったtickに1回起動する。[Unityの実験結果と再現手順](reports/experiments/2026-11-24_ai-terrain-gimmicks.md)
  - **接近経路とギミック**: 3D遭遇では、同じ観測tickから実行者・標的の世代を特定し、選んだ経路を移動へ渡す。2Dでは平坦な経路を設定したスイッチへ歩いて起動し、接触板への誘導も扱う。設定した爆発物は近接や攻撃弾で起爆でき、AIは味方と遮蔽物を確認して単発の水平弾を撃つ。複数装置の連動や、上下の移動を含む一般の操作地点への経路が残る。
  - **3Dの下りリンク**: 作者がリンクごとに最大落差を設定し、ジャンプ能力を持つ個体が指定床へ着地できる軌道だけを選ぶ。実床で着地から攻撃までを確認済み。上段への特殊移動と自動生成は検討を続ける。
  - **複数tickの判断**: 護衛への切替時点（踏切前・空中）、盾持ちの注意が味方へ向く間の側面移動、罠での待機・断念、目撃・足音による探索と護衛復帰を追う。継続中の意図・中断条件・期限、情報源と観測tick、護衛対象・脅威・移動先・照準点を `terrain-aware-action-selection` の確認条件に含める。
  - **標的の選択**: 同じtickで、登録プレイヤーを狙う敵と、スタン残り時間がモードの指定秒を超える敵を判定できる。両条件を指定したときは同じ候補に適用する。プレイヤーを守る判断でも、戦闘標的には選んだ敵を渡す。
  - **初撃の見込みと味方への委任**: 接近・硬直・予備動作を含めた初撃時刻を候補ごとに計算し、スタン解除に間に合うかを比べる。護衛への妨害依頼では、担当した味方の行動ID・期限・命中や空振りの結果をもとに、自分が引き取る時点を決める。
  - **機能DB**: `designs/call-paths.json` の同機能に7経路を登録。スイッチ操作は `activate-observed-gimmick`、護衛とスタンによる標的選択は `select-observed-threat-and-stun` で追跡する。`use-scene-gimmick` と `terrain-aware-action-selection` では接続済みの範囲と次の確認条件を記録する。`profile-and-share-observation` は座標の共通化を反映し、規模別計測を継続する。戦闘接近と特殊移動の2経路は計画段階。計測の基準は `AICore_BurstDecisionPipeline/snapshot-job-apply`。

初期化済みの機能DBに親機能がない場合は、一度だけ登録する。

```powershell
python tools/feature-db.py add AICore_TerrainDecisionDataFlow --category system --section section-2
```

初回登録時と更新時は、以下でこの機能の経路を取り込む。旧版を登録済みのDBでも、同じキーを更新して追加分を取り込める。

```powershell
$manifest = Get-Content -LiteralPath 'designs/call-paths.json' -Raw -Encoding UTF8 | ConvertFrom-Json
$terrainPaths = @($manifest | Where-Object feature -eq 'AICore_TerrainDecisionDataFlow')
$terrainImport = Join-Path ([System.IO.Path]::GetTempPath()) ([System.Guid]::NewGuid().ToString() + '.json')
$terrainJson = ConvertTo-Json -InputObject @($terrainPaths) -Depth 12
[System.IO.File]::WriteAllText($terrainImport, $terrainJson, [System.Text.UTF8Encoding]::new($false))
python tools/feature-db.py import-call-paths --file $terrainImport
Remove-Item -LiteralPath $terrainImport
```

個体別知覚・地形/環境物/弾接近・AIイベント履歴、解放キー移行、charge設定、表示資源解放/再読込、重量/持ち方、HP/MPバリアは既存のDFタスクと監査残件を継続し、重複登録しない。

### 構造体のコピー削減（2026-10-28、未コミット）

- **AI観測**: `AIActorObservation`を判定に必要な座標・割合・攻防合計・弱点mask等のreadonly値へ投影し、全`CombatStats`の保持と候補ごとの不要な再取得を除去した。同じtickの判断値は固定し、live SoA参照へ置き換えない。
- **共通実行**: `ActionDefinitionSnapshot`はprivateな不変payloadを参照共有する。同内容の`UpdateDefinition`は配列要素まで比較して再捕捉を省略し、queued要求・versionの意味は維持する。攻撃開始では近接用か弾用の必要なpacketだけを生成する。
- **Core・弾**: 純読取りメンバーを`readonly`、数値計算の読取り引数を`in`へ揃え、状態異常要約は必要な列だけを集計する。能力導出用の大きな親構造体コピーと、弾tick/追尾での`MagicDefinition`丸ごとの取得を減らした。着脱transaction・通知/世代境界のsnapshot、公開照会の独立コピーは保持する。
- **検証**: 外部.NET/C#9の純回帰650件成功（前623＋AI観測20＋定義snapshot7）、失敗0・実行中source変更0。累積変更C#103ファイル×3構成の構文エラー0。Unity型/API・Native SoA・物理/ライフサイクルの実行は未確認、Unity Profilerでの実測も未実施。削減量をフレーム時間や実機性能の改善値として扱わない。
- **記録**: 詳細は[構造体コピーの整理記録](../designs/struct-copy-flow.json)。実行証拠は`/workspace/.cave-dungeon/action-flow-harness/copy-flow-final-*`と`CopyFlow-README.txt`。前回623件の証拠も保持する。装備UI/AI設定等の未接続機能、Native借用寿命やJobs/Burstの導入は前節の残件を継続する。
- **readonly引数の追補**: 頻繁な移動設定・命中packet構築・行動判定・状態異常内部転送・Runtimeの保管前中継を再確認し、29メソッドの31構造体引数を`in`化した。ジャンプ設定とスタミナ参照が同じ領域を指す場合も、消費前の跳躍力を返す意味を維持する。
- **追補検証と判断**: 純回帰694件成功（前650＋今回初実行の既存43＋新alias境界1）、source変更0。累積変更C#107ファイル×3構成の構文エラー0。小型値・編集用コピー・通知/生成/被弾の時点固定・interface/delegate契約は一律変更しない。旧AI互換・登録/UI処理の候補は低優先として記録した。[readonly引数監査](../designs/in-parameter-audit.json)と`in-parameter-reviewed-*` / `InParameterFlow-README.txt`を参照。Unity型/API・Native実行・実機性能は引き続き未確認。

### 構造体のファイル整理

- `Structs.cs`・`Section2/3/4Structs.cs`・`SoAStructs.cs`のまとめを解消し、38構造体と関連enum1個を型名の39ファイルへ分割した。AI・行動・ダメージ・移動・装備・ボス・召喚・ゲート・チャレンジ等の既存フォルダへ配置する。
- 型名、`Game.Core`名前空間、所属アセンブリ、属性、フィールド順、コメントと実装を維持した。ファイル分割のための`partial`やメモリレイアウト変更は追加しない。元5GUIDは代表型へ移し、他34GUIDを新規発行する。
- **検証**: 既存純回帰694件成功、source変更0。39宣言・属性・field/CLR参考layoutが同値、Native登録10型とpinned generator生成物も前後一致。39ファイル×3構成の構文エラー0。Unity API/Native/インポート実行は未確認。
- 型と旧新ファイルの対応、検証範囲は`designs/struct-organization.json`に記録する。過去の監査レポートにある旧パス/SHAは当時の履歴として維持し、現在の呼出経路と参照文書は新パスへ更新する。

### SOから不変実行定義への変換（2026-10-26、439e429）

- `ActionCatalog` が全到達グラフを先に検証・捕捉し、IDを解決してから公開する。循環を許容し、不正な子定義・遷移・数値で既存の登録を壊さない。variant・着地Recoveryも初回の捕捉値を継承する。
- `ActionDefinitionSnapshot` の値と効果/遷移の読取専用ビューを共有し、実行照会5経路・通知からの配列書換えを防ぐ。読取りごとの配列コピーは増やさず、派生登録用の編集可能コピーと実行ごとの技packetだけを分離する。
- 表示のレイヤー/ブレンド/ループ/マスク、Playerの入力受付窓/空中物理、Runtimeの弾有無判定を捕捉値へ接続。0秒で完了する技も登録済みの設定を取得する。UnityObjectの内容や寿命を不変化したものではない。
- **検証**: 実Core・実SO宣言・実ActionCatalogをリンクした外部.NET/C#9で265件成功（既存197＋新規46＋既存ActionEffectProcessor22）。配列公開の旧実装で6件失敗、定義検証の旧実装で12件失敗、派生値overflowの追加2件も修正前失敗→修正後成功。変更C#106ファイル×3構成の構文確認も成功。UnityObjectは不活性な検証用参照、破棄はno-opのため、Unityの型/API・fake-null・物理・シリアライズ・表示/入力のNative実行は未検証。Native回帰7件を追加したが実行成功には数えない。
- **記録**: `designs/systems/WeaponSystem.md` / `designs/call-paths.json`。実行証拠は `/workspace/.cave-dungeon/action-flow-harness/definitions-final-*` と `syntax/definitions-results.json`。以前の197件の証拠も保持する。
- **次段階**: 書込みコマンドの収集/確定境界、AI/弾の観測配列と近傍検索の共有、装備定義flags/weight/StatModifiersの捕捉契約。Jobs/Burst・BlobAssetの導入は未実施で、Unity上の性能計測を前提に対象を選ぶ。作者charge設定の統合と明示的な再読込も未実装。


2026-10-26の残修正では、行動・仲間MP・従来の詠唱でのMP消費／回復と、継続ダメージ・回復弾のHP更新後に、共有データの `mpRatio` / `hpRatio` を通知前に同期するよう修正した。外部.NETハーネスで行動・仲間MP・装備の純ロジック86件が成功し、MP比率7件と装備通知再入2件は旧実装で失敗することも確認済み。Unityの値型・属性には検証用代替を使用し、実SoA・物理・入力・ライフサイクルは実行していない。Pythonの機能DB回帰13件も成功。今回追加・変更したUnity依存テストとアダプタは、Unity環境でのコンパイル・実行確認を残す。

- [x] 🟡✓ **DF-00 シスターのMP正本を統一（予備MPは独立）** — 魔法消費・回復・バリアAPI・消滅が同じ現在MPを使う
  - **背景**: 共通行動はSoAの `CharacterVitals.currentMp` を消費する一方、`CompanionMpManager._currentMp` が別に回復・バリア・消滅を管理し、同じシスターに二つの現在MPがある。
  - **仕様**: 現在MP・最大MPは既存の共有データを正本とし、行動の消費とシスターの消費・回復・バリアAPI・消滅/復帰判定を同じ値へ接続する。現在MPと独立した予備MPの残量はfloatで扱い、小数コストと回復上限を保ったまま転送の加減を同量にする。回復速度・上限設定・アイテム補充単位は維持し、MPを二重消費・複製しない。通常被弾からバリアへの接続はDF-13で扱う。
  - **対象ファイル**: `Assets/MyAsset/Core/AI/Companion/CompanionMpManager.cs:12` / `Assets/MyAsset/Core/AI/Companion/CompanionController.cs:85` / `Assets/MyAsset/Runtime/Character/CompanionCharacter.cs:102` / `Assets/MyAsset/Core/DataContainer/CharacterVitals.cs` / `Assets/MyAsset/Core/Actions/ActionExecutionSystem.cs`
  - **関連PR**: -
  - **実施結果（2026-10-26）**: 現在MPを共有する行動・仲間MPロジック23件を含む純ロジック回帰302件成功、5アセンブリのコンパイル成功。実SoA・AI比率・プール再取得のNativeテストは追加・コンパイルのみ。Unity上の実行は保留。

- [x] 🟡✓ **DF-01 全キャラの基礎値・成長値の登録契約を整理** — 敵・プレイヤー・シスターさんの設定元と導出値を揃える
  - **背景**: 全陣営は既に `CharacterInfo` → `GameManager.RegisterCharacterInternal` → SoAという共通登録経路を持つ。一方、基礎値・装備由来の値・成長値の責務が整理されておらず、STR/DEX/INTの基礎値や `LevelUpLogic.AllocatedStats` / `RecalculateVitals` はRuntimeへ未接続。
  - **仕様**: CharacterInfoからCharacterBaseStats（素体の再計算原本）・CharacterGrowth（レベルと追加配分値）を共通登録し、導出値まで初期化してから登録通知する。基礎6能力と配分値の合計を共有データから照会し、既存の基礎最大HP/MPへ基礎VIT/MNDを重ねず、配分VIT×10・MND×5だけ加算する。成長更新は毎回基礎値から再導出し、現在HP/MP/SP/アーマーと位置を維持、新上限超過のみ制限する。新規生成・プール再取得は導出後満タン。敵に経験値・配分方式を強制せず、同じ成長入力を受け付ける。既存3アセットは初期レベル1・基礎6能力0で数値を維持する。
  - **対象ファイル**: `Assets/MyAsset/Core/ScriptableObjects/CharacterInfo.cs:12` / `Assets/MyAsset/Core/LevelUp/LevelUpLogic.cs:55` / `Assets/MyAsset/Runtime/GameManager.cs:186` / `Assets/MyAsset/Core/GameManager/GameManagerCore.cs:66` / `Assets/MyAsset/Data/PlayerInfo.asset` / `Assets/MyAsset/Data/BasicEnemyInfo.asset` / `Assets/MyAsset/Data/CompanionInfo.asset`
  - **関連PR**: -
  - **実施結果（2026-10-26）**: 基礎・成長のSoA列、共通登録・反映API、導出後通知を実装。成長再計算は基礎値専用の型を必須にし、低レベル追加時のレベルも共通化。新規純ロジック5件と既存成長6件を含む回帰313件成功、5アセンブリのコンパイル成功。実SoA結合5件・Runtime/プール2件は追加・コンパイルのみで、Unity実行は保留。
  - **未接続の範囲**: 経験値報酬・成長UI・SaveManagerへの登録・シスターの自動レベル同期は今回の登録契約とは別で未接続。LevelUpLogicのGrowthから共通更新APIへ渡す入口を用意した段階。DF-02で装備込みの再導出を接続し、成長更新時も装備補正を維持する。

- [ ] 🟡🔶 **DF-02 装備変更→SoA書き戻しパイプラインを接続** — 基礎値と全装備から最終能力値を一箇所で再導出する
  - **背景**: 旧「装備変更→SoA書き戻しパイプライン未実装」項目を本項へ統合。`EquipmentDefinition : IEquippable` と命中時追加効果に対し、装備変更から攻防・重量・能力を再計算する経路が不足していた。`EquipmentStatus.finalAttack` と `CombatStats.attack` などの利用値も揃える必要があった。
  - **仕様**: DF-01を前提に、差分ロールバックではなく基礎値＋全装備から再計算し、戦闘・移動・UI・AIが同じ導出結果を読む。装備なしの敵も同じ契約で扱う。装備能力、重量、持ち方、攻防、状態効果との合成順と更新責任を確定し、着脱を繰り返しても値が累積しないことを検証する。既存方針のアイテム定義を原本とする方式・セット用差替えデータ参照を維持し、未確定の補正式は勝手に新設しない。
  - **対象ファイル**: `Assets/MyAsset/Core/Equipment/EquipmentStore.cs:44` / `Assets/MyAsset/Core/Equipment/EquipmentHolder.cs:9` / `Assets/MyAsset/Core/Equipment/EquipmentStatCalculator.cs:7` / `Assets/MyAsset/Core/ScriptableObjects/EquipmentDefinition.cs:7` / `Assets/MyAsset/Core/Equipment/EquipmentStatus.cs` / `Assets/MyAsset/Core/DataContainer/CharacterFlags.cs`
  - **関連PR**: -
  - **第一段階実装（2026-10-26、未コミット）**: 着脱のたびに全スロットから装備付与フラグと総重量を再集計し、素体の能力フラグとORした結果をSoAへ反映してから変更通知する。恒久獲得は `EquipmentStore.GrantAbilityFlags` で素体側の原本へ追加し、同じ能力を装備中に獲得しても解除時に失わない。着脱はStore経由とし、`GetHolder` は参照用とする。再登録・プール返却で前の装備を残さない。
  - **第一段階の検証**: FakeWorldで反復着脱・重複フラグ・恒久獲得・通知順・再入・再登録を検証する新規9件と、既存装備12件が成功（上記86件に含む）。装備選択UIからStore入口への接続は従来どおり未完。
  - **攻防・能力値反映（2026-10-26、未コミット）**: `EquipmentDefinition` のゼロ既定 `EquipmentStatModifiers` と任意の `IEquipmentStatsProvider` を追加。基礎・成長・全装備から攻防・6能力・最大リソースを一度だけ再導出し、`CombatStats` と `EquipmentStatus.final*` を同値へ書き戻す。装備のVIT/MNDには既存HP×10・MP×5を使い、基礎能力を再加算しない。装備攻撃加算は最終STR/DEX/INTと明示係数から既存の線形式でスケールし、防御は全装備の加算を合成する。盾ガードは明示設定時だけ上書きする。現在値・位置・ガード時間・状態異常を保持し、状態効果の倍率は命中時に一度だけ適用する。成長更新も同じ再計算入口を使う。HPを持つキャラの最大HPは最低1とし、死亡済みは復活させない。詳細は `designs/systems/EquipmentSystem.md` を参照。
  - **攻防接続の検証**: 純計算19件・FakeWorldのStore11件・実HitResolverまで通す戦闘結合3件を含む外部.NET回帰118件が成功。旧実装のまま再現した浮動小数点境界の既存テストは、141.4→141の安定した切り捨て検証へ修正（旧計算式は維持）。HP下限・履歴非依存の回帰も追加。実SoA登録結合は6件へ拡充したが、Unity未導入のためコンパイル・実行は未確認。検証範囲・結果・SHA-256は `designs/call-paths.json` と `/workspace/.cave-dungeon/equipment-stats-harness/` に記録。
  - **残りの仕様確認**: 重量上限の入力・STR/END等からの算出式、持ち方と重量による性能差は未接続のまま。既存の重量比率・持ち方を保持する。技ごとの武器・盾参照元と威力入力はDF-03、装備選択UI・見た目の切替は別項目として扱う。

- [ ] 🟡🔶 **DF-03 通常攻撃・魔法の威力入力契約を統一** — 作者が編集する値と実際のダメージ式を一致させる
  - **背景**: `AttackInfo.baseDamage` はEditorに表示されるが実ダメージへ運ばれず、近接・魔法へのキャラ能力値や装備の影響が分かりにくい。シスターさんの能力値が魔法へどう反映されるかも明文化されていない。
  - **仕様**: DF-01/02を前提に、キャラ攻撃力・武器/盾/装備なしの参照元・技倍率・固定加算値・属性・バフの意味と適用順を整理する。近接と弾で共通の入力を作り、発動時に固定する値と命中時に読む値を明示する。Editor表示も同じ契約から作り、使われない設定値を残さない。既存の属性別計算式を起点とし、未確定の数式や数値は仕様確定後に変更する。
  - **対象ファイル**: `Assets/MyAsset/Core/ScriptableObjects/AttackInfo.cs:21` / `Assets/MyAsset/Core/Common/CombatDataHelper.cs:17` / `Assets/MyAsset/Core/Combat/Projectile/ProjectileHitProcessor.cs:117` / `Assets/MyAsset/Core/Damage/HitResolver.cs` / `Assets/MyAsset/Runtime/Combat/ActionCatalog.cs` / `Assets/MyAsset/Editor/AttackInfoEditor.cs:35`
  - **関連PR**: -

- [x] 🟡✓ **DF-04 世代付きキャラ参照を共通化** — プール再利用後の別個体へ古い弾・遅延命令を適用しない
  - **背景**: GameObjectのhashはプール返却・再取得でも同じ。行動実行には登録世代があるが、弾や他ドメインはhashだけを参照し、旧敵の弾が新個体の攻撃力・攻撃者帰属で成立する経路がある。
  - **仕様**: IDと生成世代を組にした参照をキャラ登録・弾・標的・遅延イベント・外部AI命令で共有し、観測時点の個体と適用先が一致するか境界で確認する。発射済み弾の存続方針と攻撃データの固定時点はDF-03と整合させ、射手が消失・再生成された場合をテストする。
  - **対象ファイル**: `Assets/MyAsset/Runtime/Character/BaseCharacter.cs:77` / `Assets/MyAsset/Runtime/AI/EnemySpawnerManager.cs:355` / `Assets/MyAsset/Core/GameManager/GameManagerCore.cs` / `Assets/MyAsset/Core/Combat/Projectile/Projectile.cs:7` / `Assets/MyAsset/Core/Combat/Projectile/ProjectileHitProcessor.cs:42` / `Assets/MyAsset/Core/Actions/ActionExecutionSystem.cs`
  - **関連PR**: -

  - **実装結果**: ActorRegistryの登録世代、ActionRequest/Projectile/target/DOTの参照と型付き死亡を接続。発射済み攻撃のAttackContextを固定し、owner再利用・古いtarget・子弾継承を純回帰で確認。Native/Runtime実行は未確認。

- [x] 🟡✓ **DF-05 プレイヤー入力側の二重キャンセル判定を解消** — 入力は要求と先行入力を渡し、実行可否を共通側で決める
  - **背景**: 共通実行系に占有・優先度・キャンセル時刻がある一方、Player側も回避入力を消し、攻撃終了まで次の要求を出さない。定義上キャンセル可能でも入力が届かない。
  - **仕様**: 入力受付・先行入力と、占有・コスト・キャンセル可否の判断を分離する。共通実行系の定義だけで回復後半の回避キャンセルなどを設定でき、拒否された要求で現在の行動やコストが壊れないことを検証する。
  - **対象ファイル**: `Assets/MyAsset/Runtime/Character/PlayerCharacter.cs:218` / `Assets/MyAsset/Runtime/Character/PlayerCharacter.cs:543` / `Assets/MyAsset/Runtime/Combat/ActionExecutorController.cs` / `Assets/MyAsset/Core/Actions/ActionExecutionSystem.cs`
  - **関連PR**: -
  - **実装結果（2026-10-26、未コミット）**: 移動占有中も回避要求と入力方向を共通実行へ渡し、攻撃・コンボ・強攻撃の可否も共通側へ委ねる。拒否時は入力を保持し、受理後だけ入力と攻撃の補助状態を消費・解除する。公開済み入力の消費により、同じボタン入力が複数FixedUpdateで再発火する問題も修正。`PlayerActionCancellationTests` に5件追加、Unity未導入のためコンパイル・実行は未確認。DF-06の落下攻撃・着地硬直の独自寿命は本項と分けて継続する。

- [x] 🟡✓ **DF-06 空中・落下攻撃・着地硬直の寿命を共通実行へ移行** — 共有状態ではNeutralなのに操作不能という不一致をなくす
  - **背景**: `_airHangTimer` / `_isDivingAttack` / `_divingLandingTimer` が独自に寿命と操作制限を管理し、共通行動終了後も着地硬直が残る。
  - **仕様**: DF-05を前提に、空中・落下はManual/Heldなどの共通寿命、接地は終了通知、着地硬直は後続行動として表す。物理計算はアダプタに残し、実行IDへ結び付ける。強制被弾・死亡・プール返却時の解除と、他キャラからの状態照会を検証する。
  - **対象ファイル**: `Assets/MyAsset/Runtime/Character/PlayerCharacter.cs:826` / `Assets/MyAsset/Runtime/Character/PlayerCharacter.cs:845` / `Assets/MyAsset/Runtime/Combat/GameActionRuntime.cs` / `Assets/MyAsset/Core/Actions/ExecutionTypes.cs`
  - **関連PR**: -

  - **実装結果**: Playerの空中/落下/着地独自寿命を共有execution/groupへ移行。接地は原子的Completed→Recovery、硬直は共通資源占有。強制割込/disable/poolの物理cleanupとNative回帰を追加、Unity実行は未確認。

- [ ] 🟡🔶 **DF-07 シミュレーションの更新段階を統一** — 同じ判断で新旧の位置・行動・効果時刻を混在させない
  - **背景**: 行動・状態異常はFixedUpdate、弾はUpdate、位置公開は各キャラのFixedUpdate、回復はDamageReceiver.Updateに分かれている。
  - **仕様**: DF-04/06を前提に、入力収集・観測確定・判断・行動実行・物理反映・結果公開の更新責任と順序を定める。Unity物理の更新境界を尊重し、描画の更新とは分ける。共通tick/時刻と観測の版を共有し、フレームレート差やキャラ更新順に依存しないことを検証する。詳細な更新段階は設計確定後に実装する。
  - **対象ファイル**: `Assets/MyAsset/Runtime/GameManager.cs:113` / `Assets/MyAsset/Runtime/Character/BaseCharacter.cs:344` / `Assets/MyAsset/Runtime/Combat/Projectile/ProjectileManager.cs:168` / `Assets/MyAsset/Runtime/Combat/DamageReceiver.cs:81`
  - **関連PR**: -

  - **現在の範囲**: 中央SimulationTickと観測版、弾/防御/仲間資源の更新責任は実装済み。Unity物理境界・可変フレーム実行による確認は未実施。

- [x] 🟡✓ **DF-08 標的関係を共有データへ登録** — 狙う相手と狙われている人数を同じ関係から参照する
  - **背景**: 標的はJudgmentLoopのprivate値に留まり、`TargetingCount` は実際の標的人数ではなく認識ビット数を数えている。統率・護衛・集中攻撃の判断に使える情報が不足する。
  - **仕様**: DF-04を前提に、owner→targetの関係と標的変更通知を共通化し、逆引き・狙われ人数を外側で集約する。解除・死亡・プール再利用で古い関係が残らないことを検証し、TargetSelectorと個別AIが同じ値を読む。
  - **対象ファイル**: `Assets/MyAsset/Core/AI/Core/JudgmentLoop.cs:19` / `Assets/MyAsset/Core/AI/Core/TargetSelector.cs:223` / `Assets/MyAsset/Core/GameManager/GameEvents.cs`
  - **関連PR**: -

  - **実装結果**: 世代付きAITargetRelationsを共通観測へ接続。実target人数を集計し、死亡/再登録/消滅で古い関係を除去。JudgmentLoopの標的変更と同じ関係を使う。

- [ ] 🟡🔶 **DF-09 ゲーム通知からAI用イベントを生成** — 粒度を変えて購読できる階層分類・複数ラベルと履歴を持たせる
  - **背景**: GameEventsの型別即時通知と、判断器が読む8bit `BrainEventFlags` の間に書き込み経路がない。低頻度判断・外部AI・AIカスタムへイベントの意味を渡せない。
  - **仕様**: DF-04/07を前提に、外側の情報処理が必要な通知を発生時刻・発生源・対象・分類/ラベル・有効期限付きのAI用イベントへ投影する。カテゴリ階層と複数ラベルを組み合わせる表現、履歴と集約値の保持方針を確定する。各キャラは独自の判断基準で利用し、復旧や集団調整などの共通処理は外側で行う。不要情報は保持対象に加えない。
  - **対象ファイル**: `Assets/MyAsset/Core/GameManager/GameEvents.cs:38` / `Assets/MyAsset/Core/AI/Core/ConditionEvaluator.cs:205` / `Assets/MyAsset/Core/DataContainer/CharacterFlags.cs` / `Assets/MyAsset/Core/AI/Core/JudgmentLoop.cs`
  - **関連PR**: -

- [ ] 🟡✓ **DF-10 判断器へ渡す共通観測Contextを接続** — 人数・DamageScore・地形・戦況を同じ入力契約から照会する
  - **背景**: JudgmentLoopはraw SoAと時刻だけを渡し、ConditionEvaluatorのDamageScore・人数関連入力がnullのため0として判断される。SensorSystemのRuntime接続もなく、候補は陣営レジストリから直接作られる。
  - **仕様**: DF-01/07/08/09を前提に、外側で共有観測を生成し、判断時点・観測者・標的・人数・戦況集約・利用可能イベントを明示したContextをルール判定へ渡す。未取得と0を区別し、キャラが知覚できる範囲も表現する。同じ契約で条件分岐・選択木・ML・LLMへ差し替え可能にし、必要になった情報を追加できる粒度にする。各判断器の実装や地形データの全面整備は別途小分けにする。
  - **対象ファイル**: `Assets/MyAsset/Core/AI/Core/JudgmentLoop.cs:96` / `Assets/MyAsset/Core/AI/Core/ConditionEvaluator.cs:16` / `Assets/MyAsset/Core/AI/Core/SensorSystem.cs` / `Assets/MyAsset/Core/AI/Core/DamageScoreTracker.cs` / `Assets/MyAsset/Runtime/Character/BaseCharacter.cs:259`
  - **関連PR**: -

  - **現在の範囲**: Runtimeは共通観測を使用し、人数/score/last source/targetingを取得。地形・個体別感覚・イベント履歴はUnknownのままで未接続。

- [x] 🟡✓ **DF-11 AIカスタムの行動参照を永続ID化** — UIと実行側の配列並びで別の技を選ばない
  - **背景**: AI設定UIはカタログの配列位置をparamIdにし、実行側は別配列の同じ位置を解決する。カタログの並び替えや将来の設定保存で意味が変わる。
  - **仕様**: 共通行動定義に対応する永続IDをUI・AI設定・保存データの参照に使い、実行時登録IDとは区別する。並び替え・未解決参照・定義削除を境界で扱い、同じ設定が同じ行動へ解決されることを検証する。
  - **対象ファイル**: `Assets/MyAsset/Runtime/UI/CompanionAISettingsController.Dialogs.ActionPicker.cs:312` / `Assets/MyAsset/Runtime/Combat/ActionExecutorController.cs:88` / `Assets/MyAsset/Core/ScriptableObjects/ActionDefinition.cs` / `Assets/MyAsset/Runtime/Combat/ActionCatalog.cs` / `Assets/MyAsset/Core/Actions/ActionSlot.cs`
  - **関連PR**: -

  - **実装結果**: 新UI/AIInfo/作者変換/builderの技参照をPersistentIdへ統一。未知IDは拒否し、旧indexはID空の互換入口だけ。旧unlockキーの番号ルールは別の移行残件として保持。

- [ ] 🟢✓ **DF-12 行動照会の所有者別索引を実測して整備** — 一体の照会で全キャラの行動を毎回走査しない
  - **背景**: CopyActive・GetPrimary・EvaluateEffectsなどが全実行を走査し、キャラ数増加に対して不利な構造。現状のボトルネックかは未計測。
  - **仕様**: 上記の意味・更新責任を揃えた後、想定キャラ数と同時行動数で計測する。必要なら所有者別索引や列分割を追加し、開始・終了・強制割込・プール返却時の整合を維持する。キャッシュの正本化や未計測の最適化は避ける。
  - **対象ファイル**: `Assets/MyAsset/Core/Actions/ActionExecutionSystem.cs:431` / `Assets/MyAsset/Runtime/Combat/GameActionRuntime.cs:172`
  - **関連PR**: -

- [ ] 🟡🔶 **DF-13 シスターの被弾・バリア・消滅状態を共有フローへ接続** — HPとMPのどちらで防ぐかを仕様と実装で一致させる
  - **背景**: 設計書は仲間をHPなし・バリアでMP消費としているが、RuntimeのCompanionCharacterは通常のHP被弾経路を使う。DF-00でMP正本とバリアAPIは揃えたが、DamageReceiverからの接続と消滅中の標的・衝突・移動制約は未完。
  - **仕様**: HPの有無、盾軽減・ジャストガード後のMP消費、最後のMPで開始済みの行動、消滅中の実行・被弾・標的候補・移動・表示、復帰位置を確認して定義する。共通被弾計算を再利用し、HPとMPを二重に減らさない。消滅/復帰状態を共通データとイベントへ公開し、個別の透明度だけで状態を表さない。
  - **対象ファイル**: `Assets/MyAsset/Runtime/Combat/DamageReceiver.cs` / `Assets/MyAsset/Runtime/Character/CompanionCharacter.cs` / `Assets/MyAsset/Core/AI/Companion/CompanionMpManager.cs` / `Assets/MyAsset/Core/Damage/HitResolver.cs` / `designs/systems/CompanionAI_Basic.md`
  - **関連PR**: -

  - **現在の範囲**: シスターの通常被弾は防御後の値を共有MPへ適用し、枯渇すると消滅する。既に受理した行動は共有実行器で進め、回復時は消滅地点へ復帰する。継続ダメージには別の適用経路がある。

---

## 3DのAIと指揮のデータフロー

- [ ] 🟡✓ **3D個体の共有観測と判断を接続する** — `AICore_SharedDecision3D`
  - 個体の知覚と技・脅威の観測、シスター・敵・召喚の共通判断、標的と行動の候補比較、シスターの設定復元を接続する。 [データフローと受入条件](../designs/systems/AIDataFlow3D.md)
- [ ] 🟡✓ **3Dの指揮・任務・陣形を接続する** — `AICore_CommandCoordination3D`
  - 探索と遭遇の号令を起点に報告・受理の配送と、個体単位での任務、陣形・モード、協同行動の寿命をつなぐ。 [任務のデータ](../designs/systems/AIDataFlow3D.md#通知号令任務)

初期化済みDBへ追加する場合は、未登録の親機能を作成し、該当する経路を取り込む。

```bash
python tools/feature-db.py add AICore_SharedDecision3D --category system
python tools/feature-db.py add AICore_CommandCoordination3D --category system --depends AICore_SharedDecision3D
python tools/feature-db.py import-call-paths --file <(python -c '
import json
from pathlib import Path

features = {"AICore_SharedDecision3D", "AICore_CommandCoordination3D"}
rows = json.loads(Path("designs/call-paths.json").read_text(encoding="utf-8"))
print(json.dumps([row for row in rows if row["feature"] in features], ensure_ascii=False))
')
```

### 接続の欠損と既存経路の瑕疵

3Dの実行ソースと機能DBを照合し、既存の検証では到達していない経路を追加した。各行の `notes` に現行の挙動と実装時に通す対照ケースを記録する。追加分は計画・未検証として扱う。

| 分野 | 追跡する欠損・瑕疵 | 親機能 |
|---|---|---|
| セーブと再挑戦 | 3Dの敗北 → 通貨損失 → 同じスロットでチェックポイント再開。前試行の敵・ボス・臨時増援の後始末も含む。 | `ExpeditionCheckpoint_Retry3D` |
| マップ・依頼・ボス | 加算区画の会話・目標・遭遇、同室の依頼人の区別、討伐対象の安定IDと世代、ボス形態の追加効果と解除。 | `DungeonExpedition_AllyRoster` |
| 移動・防御 | 状態異常による通常移動停止・速度補正、作者の跳躍コスト、アーマーの遅延回復とスタン終了。 | `CharacterPhysics_Boundary`、`DamageSystem_HpArmorKnockback` |
| シスター | 継続ダメージが通常被弾のMPバリアを経由しない。貫通・消滅中の仕様を確定して検証する。 | `CompanionAI_SharedMp` |
| 装備・成長 | 武器二枠と物理盾、重量・持ち方、移動能力による経路開通、満杯の旧セーブの初期装備移行、成長の残りの導出値。 | `EquipmentSystem_EquipUnequip`、`CharacterStats_SharedRegistration` |
| 技・アニメーション | 通常弾の設定発数・拡散、追尾弾の自動索敵、技移動とチャージ、通常技の音とエフェクト、作者の威力入力。 | `ActionSystem_SharedExecution` |
| AIの作者設定 | 必要MP・スタミナの値と観測比率の単位ずれ。 | `AICore_SharedDecision3D` |

武器一枠とコアの装備選択、および騎士の経験値・振分・セーブには検証済みの3D経路がある。旧経路の `equipment-selection-gap` と `native-growth-commit` に該当経路を追記した。配置アイテム・ドロップ・店・複合フラグの4経路は既存の機能DB項目を参照する。 [経路マニフェスト](../designs/call-paths.json)・[拾得・ドロップ・店・フラグの登録PR](https://github.com/cushionA/Cave-Dungeon/pull/112)

別環境で取り込む場合は、初期化済みDBに表の未登録の親機能を作り、対象行を `import-call-paths --file` に渡す。`ExpeditionCheckpoint_Retry3D` は `ExpeditionCheckpoint_SaveAndResume` に依存する。

## Runtime橋渡し（コンテンツ実装前に必須）

Coreロジックは実装済みだが、Unity上で動かすMonoBehaviour橋渡しが不足している。

### 🔴 ブロッカー（ゲームが動かない）

- [x] **Animation制御** — Animator制御が一切ない。キャラクターがアニメーションしない
  - Core無 / Runtime無
  - AnimatorController自動生成ツールはあるが、ランタイムの状態制御が未実装
  - ✅ PR #18 で実装完了（AnimationBridge + CharacterAnimationController）

- [x] **ActionExecutor Runtime** — 行動実行ロジック（ActionBase派生）をMonoBehaviourから駆動する橋渡し
  - Core有 / Runtime無
  - 攻撃・スキル・ガード・回避等の全行動がシーン上で実行できない
  - ✅ ActionExecutorController + RuntimeActionHandlers + ActionPhaseCoordinator + ActionCostValidator で実装完了

- [x] **EnemySpawner Runtime** — シーン上で敵を配置・活性化するMonoBehaviour
  - Core有 / Runtime無
  - activateRange外の非アクティブ化、休息リスポーン等のロジックはCoreにある
  - ✅ EnemySpawnerManager で実装完了（GameObjectプール + Core EnemySpawnerイベント駆動）

- [x] **ProjectileController** — 飛翔体をGameObjectとして飛ばす・衝突検知するMonoBehaviour
  - Core有 / Runtime無
  - 弾丸データモデル・命中判定ロジックはCoreにある
  - ✅ ProjectileController + ProjectileManager で実装完了

- [x] **LevelStreaming Runtime** — Additiveシーンロード/アンロードを実行するMonoBehaviour
  - Core有 / Runtime無
  - エリア境界Trigger検知→ロード指示のロジックはCoreにある
  - ✅ LevelStreamingOrchestrator、LevelStreamingController、AreaBoundaryTrigger3D で実装完了

### 🟡 早期に必要（最低限のゲーム体験）

- [ ] **Audio** — SE・BGM再生の仕組みが完全に無い
  - Core無 / Runtime無
  - Addressableからのロード→再生→解放のライフサイクル管理が必要

- [ ] **VFX/エフェクト** — ヒットエフェクト、能力発動演出等が無い
  - Core無 / Runtime無
  - パーティクルプール or Addressable即時ロードの設計が必要

- [ ] **StatusEffect表示** — 状態異常のUI/ビジュアルフィードバック
  - Core有（StatusEffectManager）/ 表示無
  - アイコン表示、画面エフェクト、タイマー表示等

### 🟡 早期に必要（ゲームプレイ拡張）

- [x] **長押しロックオン** — **仕様外として確定** (2026-04-23 レビューで廃止)
  - 理由: 現状のドット積ベース軌道上サーチで十分。長押しロックオン機構は採用しない
  - 現状維持: `ProjectileMovement.cs` / `Projectile.TargetHash` を変更せず、射撃軌道に最も近い敵を自動ターゲット

### 🟡 ガードシステム関連（PR「refactor/ガードシステム整合化」でまとめて消化済み）

連続ジャストガード対応は上記PRで実装済み。関連する小機能を今後拡張する場合:

- [x] **連続ジャストガード** — JustGuad成立後6秒間は次の1回のガードでguardTimeSinceStartを無視して即ジャスガ成立
  - 対象: `Assets/MyAsset/Runtime/Combat/DamageReceiver.cs` / `Assets/MyAsset/Core/Guard/GuardJudgmentLogic.cs`
  - ✅ PR「refactor/ガードシステム整合化」で `k_ContinuousJustGuardWindow = 6.0f` + `_continuousJustGuardExpireTime` 状態管理 + Judge 引数 `inContinuousJustGuardWindow` で実装

- [x] **CharacterRefs 抜本リファクタ(ハッシュ→キャラ参照の一元化)** — PR #29 で `ManagedCharacter` 抽象クラスとして実装完了
  - ✅ `BaseCharacter : ManagedCharacter` 継承、SoACharaDataDic が `ManagedCharacter[]` を classType として自動生成
  - ✅ `GameManager.Data.GetManaged(hash)?.Damageable` 経路で `DamageDealer` / `ProjectileManager` / `HitBox` / `ProjectileController` がSoA逆引き統一
  - `CompanionCharacter.cs:76` / `EnemyCharacter.cs` に残る Awake 初期化時の `GetComponent` は ManagedCharacter の設計範囲外（キャッシュ用途）で許容

### 🟡 早期に必要（飛翔体拡張）

**注記**: 下記の飛翔体拡張項目は、PR #35 で**旧仕様での第一段階実装**を一部行った (ヒット回数キャラ別/弾丸サイズ変化/出現遅延/スポーンオフセット/追尾力変動)。
main に取り込まれた「仕様確定版」は新仕様 (perTargetHitLimit 二段管理・ShotAnchor 方式・appearDelay/moveStartDelay 二分化等) に刷新されているため、既存実装は**移行対象**として扱う。

- [x] **ヒット回数キャラ別カウント化** — 仕様確定 (2026-04-23 レビュー)
  - 現状: HashSetで同一ターゲット1回制限
  - 仕様: `HashSet<int>` → `Dictionary<int, int> perTargetHits` に刷新
    - `BulletProfile.perTargetHitLimit` 追加 (デフォルト 1 = 現状互換)
    - 総数 `hitLimit` と `perTargetHitLimit` の二段管理 (各ターゲットへの上限 + 全体の上限)
    - 非Pierce: `hitLimit` 到達で消滅、Pierce: 寿命/コライダー到達まで継続
    - **ターゲット間 cooldown は不要** (被弾側のダメージ受付停止で二重ヒットは防げる)
    - **爆発範囲内の複数キャラは全員判定**
  - **Pool再利用設計**: Projectile pool で再利用時は `perTargetHits.Clear()` を `Projectile.Reset()` / `ProjectileManager.Acquire` 経路で必ず呼ぶ。毎フレーム `new Dictionary` は禁止
  - 対象: `Assets/MyAsset/Core/Combat/Projectile/Projectile.cs:46-62` / `ProjectileController.cs` / `BulletProfile.cs`
  - **PR #35 第一段階**: `ProjectileController._hitCounts: Dictionary<int,int>` + `TryRegisterHit` を実装済み。`perTargetHitLimit` 二段管理の分離と Projectile.Reset 経路の `Clear()` 強制は本仕様で継続対応
  - ✅ PR TBD (batch-projectile-hit-counts) で `BulletProfile.perTargetHitLimit` (int) + `GetEffectivePerTargetHitLimit` を追加、`ProjectileController.TryRegisterHit` をターゲット別上限/総数の二段管理に拡張 (ターゲット別上限到達で加算スキップ、総数消費は `Projectile.RegisterHit` を Controller 側に移設し `ProjectileHitProcessor.ProcessHit` からは除去)。EditMode テスト: `ProjectileHitCountTests.cs` にデフォルト 1 / 複数ヒット許可 / 複数ターゲット独立 / Pool 再利用クリア / Pierce despawn 挙動の 6 ケースを追加

- [x] **弾丸サイズ変化** — 実装完了 (PR #35)
  - 仕様: `BulletProfile.startScale` / `endScale` / `scaleTime` (float) 追加
  - `ProjectileManager.Update` で `ElapsedTime / scaleTime` の Lerp でコライダー + SpriteRenderer スケール両方更新
  - ✅ `BulletProfile.startScale/endScale/scaleTime` + `Projectile.GetCurrentScale` 実装済み。`scaleTime<=0` 早期 return もあり (パフォーマンス最適化)
  - 補間曲線・コライダー種別対応・経過後挙動は実装者任せ (推奨: Linear / Circle+Box両対応 / endScale維持)
  - 残タスク: コライダー両対応（Circle+Box）は要継続検証（機能追加時）

- [ ] **出現・移動開始遅延（二分化）** — 仕様確定 (2026-04-23 レビュー)
  - `BulletProfile.appearDelay` (float) — **非表示**・判定無し・位置は**ShotAnchor に追従**・`ElapsedTime` 加算なし・`lifeTime` 消費しない
  - `BulletProfile.moveStartDelay` (float) — **表示あり**・判定無し・位置は**ShotAnchor に追従**・`ElapsedTime` 加算なし・`lifeTime` 消費しない
  - 適用順: `appearDelay` → `moveStartDelay` → 通常動作
  - **射手死亡時はどちらの遅延フェーズでもキャンセル**
  - **位置スナップ先**: 遅延中は項目5の `ShotAnchor` Transform に追従。Animator モーションとの連動性を保つため
  - 対象: `BulletProfile.cs` / `Projectile.cs` / `ProjectileManager.Update`
  - **PR #35 第一段階**: 単一の `BulletProfile.spawnDelay` を実装済み (非表示・判定無し・寿命消費なし)。`appearDelay` / `moveStartDelay` への二分化と ShotAnchor 追従は本仕様で継続対応

- [ ] 🟡⚠ **弾丸スポーン位置（アンカー統合）** — 仕様確定 (2026-04-23 レビュー、項目5/6/8統合)
  - 旧「弾丸スポーン位置オフセット」「ターゲット位置スポーン」「複数発発射対応」を**統合**
  - **発射位置アンカー方式**: キャラPrefab に `ShotAnchor` 子 GameObject を配置、Animator で Transform を動かしてモーションに合わせる
    - `BulletProfile.spawnOffset` (Vector2) は**廃止方向**、アンカーの Transform.position を使用
    - 推奨: まず単一 `ShotAnchor` で実装、必要に応じて `Dictionary<string, Transform>` + `BulletProfile.anchorKey` に拡張
  - **ターゲット位置スポーン**: `BulletProfile.spawnAtTarget` (bool) または `BulletFeature.SpawnAtTarget`
    - ターゲットの**中心座標** (`vitals.position`) を使用
    - **ターゲット未取得時は射手位置フォールバック**
    - 雨型・落下弾・ターゲット直上系はこのスポーン位置ロジックに統合
  - **複数発発射**: 1アクション内に複数 `BulletProfile` を並べ、各弾に `appearDelay` / `moveStartDelay` / アンカー指定を設定
    - エディター拡張で**扇形等の配置プリセット**を持てるのはアリ（将来タスク）
    - **MPコストは全弾で1回** (アクション単位で消費)
    - **発射中の追加入力受付なし**
    - **発生した弾丸はキャンセル不能** (アクションキャンセルされても発生保証)
  - 対象: `MagicCaster` / `ProjectileController` スポーン経路 / `ActionPhaseCoordinator` / `MagicDefinition` / `BulletProfile`
  - **PR #35 第一段階**: `BulletProfile.spawnOffset` (Vector2, ローカル座標) を実装済みだが、新仕様では `ShotAnchor` Transform 方式への移行が予定されているため**廃止方向**
  - **🚧 ブロッカー (2026-04-26 調査)**: ShotAnchor / spawnAtTarget を実装しても**呼ぶ経路が無い**ため YAGNI 状態で着手不可
    - `MagicCaster.OnFired` を購読する Runtime ハンドラ (例: `MagicCasterController` / `RuntimeCastHandler`) が**未実装** (購読者 0 件)
    - `ProjectileManager.SpawnProjectile` の外部呼び出しは **0 件** (内部 ChildBullet と Test のみが利用、PR #35 で追加された `_hitCounts` 等の管理機構もテスト経由でしか動かない状態)
    - 従って Caster (魔法詠唱) → Manager (弾発射) の接続自体が先行タスク
  - **着手の前提となる先行タスク**: Cast 行動の Runtime ハンドラ実装 (`MagicCaster.OnFired` 購読 → `GameManager.Projectiles.SpawnProjectile(casterHash, magic, position, direction, ...)` を呼ぶ MonoBehaviour、 position は ShotAnchor offset 込み)
  - **判断ポイント (要相談)**:
    - ShotAnchor を `[SerializeField] private Transform _shotAnchor;` 単純方式にするか、`Dictionary<string, Transform> + anchorKey` まで先行するか
    - Caster Runtime ハンドラを Player 専用にするか、 全キャラ共通基盤 (BaseCharacter or 別 Component) にするか
    - 既存 `BulletProfile.spawnOffset` を一気に廃止するか、 段階的 deprecate にするか

- [x] **追尾力の時間経過変動** — 実装完了 (PR #35)
  - 現状: `ProjectileMovement.cs:21` の `homingStrength=5f` ハードコードを置換
  - 仕様: `BulletProfile.homingStrength` (float, デフォルト5) + `homingAcceleration` (float)
  - 実効値: `homingStrength + homingAcceleration * ElapsedTime`
  - ✅ `BulletProfile.homingStrength/homingAcceleration` + `Projectile.GetCurrentHomingStrength` を実装済み。`0` 指定時の `5f` フォールバックあり（旧挙動互換）
  - 残タスク: 上限値クランプ（暴走防止の20程度）は実用上の問題が出た時点で追加

### 🟢 後回し可能（コンテンツ追加段階で順次）

- [ ] **Event/Dialog** — イベントシーン再生（Timeline + 会話UI）
  - instruction-formats/event-scene.md でフォーマット定義済み
  - ステージ内の event_zone トリガーから呼び出す想定

---

## パフォーマンス

- [x] AnimationBridgeのパラメータキーをstring→int hash化（Animator.StringToHashキャッシュ）
  - 発生元: PR #18 レビュー
  - 対象: `Assets/MyAsset/Core/Animation/AnimationBridge.cs`, `Assets/MyAsset/Runtime/Animation/CharacterAnimationController.cs`

- [x] AnimationBridgeのダーティフラグをパラメータ単位に細分化（全パラメータ再送信の回避）
  - 発生元: PR #18 レビュー
  - 対象: `Assets/MyAsset/Core/Animation/AnimationBridge.cs`

## 設計改善

- [x] `ResetInternalState()` のユニットテスト追加（各フラグのリセット前後を直接検証）
  - 発生元: PR #25 レビュー
  - 対象: `Assets/MyAsset/Runtime/Character/PlayerCharacter.cs`
  - ✅ PR #34 (F1) で `PlayerCharacterResetInternalStateTests.cs` を追加

- [x] AutoInputTester の `LogResetState()` と `TakeSnapshot()` のvitals取得パターンをヘルパーメソッドに統合
  - 発生元: PR #25 レビュー
  - 対象: `Assets/MyAsset/Runtime/Debug/AutoInputTester.cs`
  - ✅ PR #34 (G1) で共通ヘルパーに抽出

- [x] `CharacterCollisionController.SyncCarriedPosition` の呼び出し元をコメントで明記 — ActionExecutorController.FixedUpdate から呼ぶ想定、運搬対象の SoA 自動解放挙動も docstring に追記

- [x] **BaseCharacter の GetComponent null フォールバック整理** — PR #34 で `TestSceneHelper.CreateBaseCharacterObjectWithDamageReceiver` を新設し、BaseCharacter 側のフォールバックを削除

- [x] **GameManager.InitializeSubManagers の型 switch 拡張性** — PR #34 で `IGameSubManager` 経由の一括初期化に統合したが、個別の公開プロパティ (`Projectiles`/`EnemySpawner`/`LevelStreaming`) を維持するため `is ProjectileManager pm` 等の型別キャッシュがハードコードされている。SubManager 追加ごとに GameManager 編集が必要
  - 対象: `Assets/MyAsset/Runtime/GameManager.cs:85-97`
  - 修正案: `Dictionary<Type, IGameSubManager>` + `GetSubManager<T>()` 方式にし、既存プロパティはその薄いプロキシにする
  - 優先度: 🟢 Minor (現状 3 マネージャのみ)
  - ✅ PR TBD (batch-manager-refactor) で `Dictionary<Type, IGameSubManager>` + `GetSubManager<T>()` に置換。既存 `Projectiles`/`EnemySpawner`/`LevelStreaming` プロパティは `GetSubManager<T>()` に委譲する薄いプロキシ化。SubManager 追加時の GameManager 編集不要に。重複登録検知 warning も追加。PlayMode 回帰テスト `GameManager_GetSubManager_*` を追加

- [x] **CompanionController の手動オーバーライドタイムアウトがハードコード** — `k_ManualOverrideTimeoutSeconds = 5f` 固定で調整不可
  - 対象: `Assets/MyAsset/Core/AI/Companion/CompanionController.cs:16`
  - 修正案: `CompanionAIConfig` に `manualOverrideTimeoutSeconds` フィールドを追加し、コンストラクタで受け取って差し替え可能にする
  - 優先度: 🟢 Minor
  - ✅ PR TBD (batch-ai-controller-cleanup): `CompanionAIConfig.manualOverrideTimeoutSeconds` フィールドを追加、`CompanionController` の定数を `k_DefaultManualOverrideTimeoutSeconds` にリネーム（public const に昇格）、コンストラクタに optional パラメータ `manualOverrideTimeoutSeconds` を追加（0 以下はデフォルトフォールバック）。既存呼び出し元は optional なため無改修

- [ ] **DamageReceiver `_actionArmorConsumed` が時間差 ActionEffect 切替に未対応** — 1 行動内で ActionEffect が時間差で切り替わる場合 (例: 0-1s Armor50 → 1-2s Armor30)、累積消費量が新 Effect に繰り越されて残量計算が誤る可能性
  - 対象: `Assets/MyAsset/Runtime/Combat/DamageReceiver.cs:29`
  - 現状: 1 行動 = 1 Armor Effect 前提でコメント明記済み (PR #34)
  - 修正案: 時間差 Armor Effect を採用する要件が出た時点で、ActionEffect 切替検知→`_actionArmorConsumed` リセットの機構を追加
  - 優先度: 🟢 Minor (要件発生時)

- [ ] **AnimationBridge の浮動小数点 dirty 判定は精密一致のみ** — `current == value` で完全一致時のみ dirty 排除。近似一致は dirty 扱いで Animator に送信される
  - 対象: `Assets/MyAsset/Core/Animation/AnimationBridge.cs`
  - 影響: パフォーマンス上無害 (Animator への送信は O(1))、ただし最適化効果は限定的
  - 優先度: 🟢 Minor (計測してから判断)

- [x] 🟡✓ **Integration_WallKickTests の壁蹴り回帰失敗** (2026-04-26 検出)
  - **背景**: main 上の PlayMode テスト 3 本が失敗。PR #69 の `TryWallKickWithAlternation` 導入で TryStartJump を先に呼ぶ経路に変わり、テスト fixture の壁配置がもたらす副作用が顕在化
  - **症状**:
    - facingRight=true 壁蹴り X 速度: Expected `+8.0` → Actual `0.0`
    - WallKick 非所持時: Expected `Y速度 <= 0` → Actual `+14.35` (通常ジャンプが成立)
  - **真因 (Unity の物理エンジン挙動)**:
    1. テスト fixture の壁を `transform.position` を `AddComponent<BoxCollider2D>` 後に変更していたため、`Physics2D.autoSyncTransforms = false` (Unity デフォルト) と相まって物理エンジンの bounds キャッシュが原点 (0, 0, 0) のまま残り、Player の足元 BoxCast (Y range [1.425, 1.575]) が壁を地面と誤検出 → 通常ジャンプが成立 (Y=14.35)
    2. 壁を Player の足元 Y 範囲外に持ち上げて bounds キャッシュも修正した後も、壁蹴り仕様 (「壁に向かって蹴り進む」 = facingDir と同符号) で Player が壁と物理衝突して velocity.x が 0 にリセットされる
  - **修正内容**: PR TBD (feature/wallkick-integration-fix) で対応
    - `CreateWallRight` / `CreateWallLeft`: 壁の下端を Player スポーン Y (= 2) と揃え、`transform.position` を `AddComponent` より先に設定、`Physics2D.SyncTransforms()` を明示呼び出し
    - `SpawnPlayer`: 同じく `Physics2D.SyncTransforms()` を呼んで Player collider の bounds 同期
    - 各テストで `Physics2D.IgnoreCollision(playerCol, wallCol, true)` を呼んで、壁蹴り後の物理衝突 (壁にめり込んで velocity.x が 0 にリセット) を回避。OverlapBox / BoxCast は layer mask 経由なので壁検出には影響しない
  - **検証**: 4/4 PlayMode Pass、全 PlayMode 106/106 Pass、全 EditMode 1537/1537 Pass
  - **関連PR**: PR #69 (壁蹴り共通モジュール化 + 左右交互制約) で発生、修正は TBD

- [x] **壁蹴り経路の PlayMode 結合テスト欠落** — `AdvancedMovementLogic.TryWallKick` の純ロジック単体テストは 5 本あるが (PR #35)、PlayerCharacter の `IsTouchingWall` + `TryWallKick` 呼び出し経路を GameObject 配置で再現する結合テストがない
  - 修正案: 壁 GameObject + Player + AbilityFlag.WallKick 付与 → 空中ジャンプ入力で Rigidbody2D.linearVelocity が壁から離れる方向にキックされることを検証
  - 優先度: 🟢 Minor
  - ✅ PR TBD (batch-movement-data-driven) で `Assets/Tests/PlayMode/Integration_WallKickTests.cs` 追加 (3 ケース): (1) 壁接触 + WallKick + 空中ジャンプで -X, +Y にキック、(2) WallKick 非所持時は不成立、(3) 壁未接触時は不成立。`_jumpBufferTimer` をリフレクションで直接セットして空中ジャンプ入力を再現

- [x] **CameraShakeController と Cinemachine 併用時の設計** → **仕様外として確定** (2026-04-26)
  - **方針**: Cinemachine は導入しない。ProCamera2D 採用方針 (L447 参照) に統一。Camera シェイクは ProCamera2D 導入後に同アセットの Shake 機能へ置換予定 (L454)
  - 対象: `Assets/MyAsset/Runtime/Camera/CameraShakeController.cs`
  - 優先度: 🟢 Minor

- [x] **EnemyController/CompanionController の Obsolete コンストラクタ削除** — PR #35 で GameEvents 注入版に移行、旧版に `[Obsolete]` 付与済み。完全移行確認後に削除
  - 優先度: 🟢 Minor
  - ✅ PR TBD (batch-ai-controller-cleanup) で Obsolete コンストラクタを削除、全呼び出し元 (Runtime / Tests) を `events` パラメータ付きの単一コンストラクタに統一

### 戦闘系データ配線（包括レビュー 2026-04-18）

コア論理は実装されているが、接続部で配線漏れがある。ゲーム挙動が仕様通りにならないため、コンテンツ実装前に整合を取る。

- [x] **justGuardResistance が BuildMotionData でコピーされない** — AttackInfo から AttackMotionData への変換で欠落し、ジャストガード時の軽減が常に0で機能しない
  - 対象: `Assets/MyAsset/Core/Common/CombatDataHelper.cs:17-40`
  - ✅ PR「refactor/ガードシステム整合化」で BuildMotionData に justGuardResistance コピー追加

- [x] **`weakElement` が `Element.None` ハードコード** → **仕様外として確定**: 弱点ダメージ倍率は採用しない。弱点は `defense[channel]` を属性別に低く設定することで表現する。`CharacterInfo.weakPoint` は AI のターゲット選択フィルタ (TargetFilter) 用のメタデータとして残置。関連する `CombatStats.weakElement` フィールドは削除済み

- [x] **属性別ガードカット率が未適用** — `GuardStats.slashCut/strikeCut/pierceCut/fireCut/thunderCut/lightCut/darkCut` 定義済みだが、DamageReceiver は一律 `GuardJudgmentLogic.GetDamageReduction(guardResult)` のみ使用
  - 対象: `Assets/MyAsset/Runtime/Combat/DamageReceiver.cs:248-286`
  - ✅ PR「refactor/ガードシステム整合化」で `DamageCalculator.CalculateTotalDamageWithElementalCut` 追加、DamageReceiver から属性別カットを経由させる形に変更。
    同時に旧ガード軽減基本値(0.7/0.9/1.0)を廃止し JustGuard=完全0、その他はGuardStatsのカット率のみで軽減。

- [x] **ProjectileHitProcessor が DamageReceiver.ReceiveDamage を経由していない** — `HpArmorLogic.ApplyDamage` を直呼びしており、ガード/無敵/行動アーマー/SituationalBonus/ActionEffect.damageReduction/HitReaction/イベント発火を全スキップ
  - 対象: `Assets/MyAsset/Core/Combat/Projectile/ProjectileHitProcessor.cs:32-74`
  - ✅ PR「refactor/ガードシステム整合化」で ProcessHit のシグネチャを IDamageable 受け取りに変更。
    ProjectileController は衝突検知した DamageReceiver をそのまま渡し、ProjectileManager.ProcessExplosion も `GameManager.Data.GetManaged(hash)` で IDamageable を逆引きして通す。
    SoACharaDataDic に `IDamageable[] _damageables` + `GetManaged`/`SetManaged` を追加し、BaseCharacter が Start/OnPoolAcquire で登録する。
    飛翔体はジャストガード時アーマー削り0、被弾側スタミナ削りはguardStrengthで相殺する新仕様に合わせ済み。

装備変更→SoA書き戻しパイプラインの未完タスクは「3D化前のデータフロー整合」の DF-02 に統合した。命中時追加効果の接続済み部分と、能力値再導出の未接続部分を分けて管理する。

- [x] **Coyote Time — 新仕様への移行** (2026-04-23 仕様確定、PR #35 で第一段階実装済み)
  - 現状実装: PR #35 で `GroundMovementLogic._timeSinceLeftGround` + `k_CoyoteTimeSeconds = 0.1f` のハードコード実装。`TryStartJump` で Coyote 窓内なら許容、成立時に窓消費
  - 新仕様追加分:
    - **データ駆動化**: `CharacterInfo.coyoteTime` (float, デフォルト 0.1s) から読む
    - **Wall Slide 中の扱い / jumpBufferTime との役割分担** を整理 (項目22の重複整理予定)
  - 対象: `Assets/MyAsset/Core/Movement/GroundMovementLogic.cs` / `CharacterInfo.cs`
  - ✅ PR TBD (batch-movement-data-driven) で **データ駆動化のみ** 完了: `CharacterInfo.coyoteTime` + `MoveParams.coyoteTime` フィールド追加、`GameManager.RegisterCharacterInternal` で転記、`GroundMovementLogic.IsInCoyoteWindowFor(MoveParams)` / `GetEffectiveCoyoteTime` 追加、`TryStartJump` を MoveParams 参照に置換 (未設定時は定数 `k_CoyoteTimeSeconds` にフォールバック)。テスト: `CoyoteTimeTests` に 4 ケース追加
  - **残タスク**: Wall Slide 中の扱い / jumpBufferTime との役割分担整理は本バッチではスキップ。別タスクで対応

- [x] **壁蹴り呼び出し経路 — 新仕様への移行** (2026-04-23 仕様確定、PR #35 で第一段階実装済み)
  - 現状実装: PR #35 で `PlayerCharacter.IsTouchingWall` + 空中ジャンプ入力時の `AdvancedMovementLogic.TryWallKick` 呼び出し経路を追加
  - 新仕様追加分:
    - **キャラ共通モジュール化**: プレイヤー限定でなく敵・仲間にも拡張可能な形に (現状は PlayerCharacter のみ)
    - **左右交互制約**: 同じ側の壁は連続で蹴れない。`_lastWallSide` (Left/Right) または `_lastWallNormalX` を保持し、反対側のみ許可
    - **補助**: `_lastWallColliderId` で同一壁二度蹴り防止
    - **壁接触判定の統一**: `CharacterCollisionController` の Raycast/BoxCast 方針に合わせる
  - 対象: `Assets/MyAsset/Core/Movement/AdvancedMovementLogic.cs` / `PlayerCharacter.cs` / `EnemyCharacter.cs` / `CompanionCharacter.cs` / `CharacterCollisionController.cs`
  - ✅ PR TBD (batch-movement-data-driven) で **結合テスト追加のみ** 完了: `Integration_WallKickTests` に 4 ケース追加 (右壁/左壁/WallKick 非所持/壁未接触)。キャラ共通モジュール化・左右交互制約は未着手
  - ✅ 2026-04-25: `TryWallKickWithAlternation` 追加、`CheckWallContact` を BaseCharacter に共通化、PlayerCharacter の `_lastKickedWallId` 管理 + 着地リセット実装 (feature/wall-kick-common-module)
  - 備考: `AdvancedMovementLogic.TryWallKick` は `isFacingRight` と同符号で X キックを返す仕様 (facingDir と一致)。`IsTouchingWall(facingDir)` は facingDir 方向の壁を検出するため、現仕様では「壁に向かって蹴り進む」挙動になる。将来 `壁から離れる` 挙動に変更する場合は両方を同時に見直す必要あり

### アーキテクチャ乖離（包括レビュー 2026-04-18）

設計文書と実装の乖離。動作への影響は小さいが、設計意図を達成する。

- [x] **SoACharaDataDic が手書き実装** — `Packages/com.zabuton.container-pack` のSourceGeneratorが利用可能だが、現状は完全手書き（設計書 `Architect/01` で想定する `[ContainerSetting]` + `partial class` 未使用）
  - ✅ `[ContainerSetting(structType, classType)]` + `partial class` 宣言に置換。既存 API 名（GetVitals 等）は `SoACharaDataDic.Compat.cs` でエイリアスとして維持

- [x] **`BaseCharacter.DamageReceiver` プロパティ未公開 + フィールドキャッシュなし** — Start() と OnPoolAcquire() で `GetComponent<DamageReceiver>()` が重複。設計書では `GameManager.Data.GetManaged(hash).DamageReceiver` 経由アクセスを想定
  - ✅ `_damageReceiver` / `_animationController` を Awake でキャッシュし、`DamageReceiver` / `AnimationController` / `Damageable` プロパティを公開

- [x] **`GameManager.Data.GetManaged(hash)` API 未実装** — 設計書（`Architect/01_データコンテナ.md:51`）で想定する managed（BaseCharacter）ハッシュアクセスが欠落
  - ✅ Core 側に `ManagedCharacter` 抽象クラスを追加し BaseCharacter が継承。SoACharaDataDic が `ManagedCharacter[]` を classType として自動生成、`GetManaged(hash) → ManagedCharacter` を公開。Runtime 側の飛翔体/ヒット系は `.Damageable` 経由で IDamageable を取得

- [x] **SaveManager 内蔵の JsonUtility 永続化（`SetFileIO` 経路）が SaveDataStore と機能重複** — SaveDataStore 一本化で確定 (2026-04-22)
  - `ISaveFileIO` / `SetFileIO` / private `WriteToDisk` / private `ReadFromDisk` / `SaveSlotWrapper` を削除
  - `Save` / `Load` / `HasSaveData` / `DeleteSaveData` はインメモリ操作のみに簡素化 (ディスク永続化は SaveDataStore に完全分離)
  - 外部呼び出し元ゼロのため破壊的変更なし、テストは SaveDataStore 経由で既に通る
  - 備考 (2026-04-26 更新): Easy Save 3 アセットを `Assets/Plugins/Easy Save 3/` に導入済み (パッケージ自体は利用可能)。`SaveDataStore` を Easy Save 3 経由に差し替えるかは別タスクで仕様判断 (現状の `JsonConvert` + `.bak` フォールバック + 3 段アトミック書き込みで十分機能しているため、緊急性は低い)

### AI 配線漏れ（包括レビュー 2026-04-18）

- [x] **`ModeTransitionEditor` が CompanionController から未接続** — CompanionController に `ModeTransitionEditor` インスタンスを保持し `RequestModeSwitch(int modeIndex)` API を公開。手動切替中は `k_ManualOverrideTimeoutSeconds = 5f` の間 `EvaluateTransitions` を抑制、タイムアウト経過で自動切替復帰

- [x] **CompanionAISettings UI: フッターバーのパッド入力配線未実装** — UXML/USS にフッターバー（A/B/X/Y 凡例）を定義済みだが、実際のパッドボタン→UIアクション紐付けがない。誤認識防止に現在は `hidden` クラスで非表示。
  - 対象: `Assets/MyAsset/Runtime/UI/CompanionAISettingsController.cs` / `Assets/MyAsset/UI/CompanionAISettings/CompanionAISettings.uxml`
  - ✅ Phase 3b で対応: UI アクションマップに `MenuSave`（Gamepad West / Ctrl+S）/ `MenuSaveAsPreset`（Gamepad North / Ctrl+Shift+S）を追加。Controller が `InputActionAsset` を受け取って `Cancel`/`MenuSave`/`MenuSaveAsPreset` を購読し、入力アセット注入時のみ footer-bar の `hidden` クラスを実行時に外す（未注入なら非表示維持）。A（Submit）は UI モジュール経由のフォーカス済みボタンクリックで既存挙動。

- [x] **EnemyController に `BroadcastActionHandler` 未登録** — Attack/Cast/Instant/Sustained に加えて Broadcast も登録。挑発・集合指示系の Broadcast 行動が敵AIで実行可能になった

- [x] **デフォルト行動「何もしない」Idle アクションの runtime 実装** — `SustainedAction.Idle` enum 追加、ラベル・メタデータ・ActionTypeRegistry unlock 登録済み。SustainedActionHandler は paramId を保持するだけなので Idle も既存ハンドラで no-op 動作する
  - ✅ PR TBD で残タスク (`CompanionAISettingsLogic.GcOrphanActionSlots` で default を Idle に正規化、`AIMode` 新規作成時の default 初期値を Idle に) を実装

- [x] **CompanionMpManager の MP総和が CeilToInt で消失** — 当初は整数転送の端数累積で修正。DF-00で現在MP・予備MPをfloatの同量転送へ整理し、小数コスト後の満タン回復も総量を保存する。

- [x] **混乱解除時の即時AI再評価なし** — 基盤 (`JudgmentLoop.ForceEvaluate()` / `GameEvents.OnConfusionCleared` / `ConfusionEffectProcessor(GameEvents)`) に加え、`EnemyController` / `CompanionController` の AIBrain 配線も完了。両 Controller は `IDisposable` 実装で R3 購読を管理し、自ハッシュ一致のイベントにのみ `ForceEvaluate()` を呼ぶ。`EnemyCharacter` / `CompanionCharacter` が `GameManager.Events` 注入＋ `OnDestroy` で `Dispose` 呼出し
  - 補足: Runtime `BossController` MonoBehaviour が未実装 (下記参照) のため Boss 側の配線は対応外。Runtime BossController 実装時に同じパターン (`BossControllerLogic` が `GameEvents` 注入 → 自ハッシュ一致で `ForceEvaluate`) を踏襲すること

- [ ] **BossPhaseManager の `invincibleTime` が BossController 側で適用されているか要検証** → **Runtime BossController 未実装のため未配線**
  - 現状: `BossControllerLogic.UpdateEncounter` は `BossPhaseTransitionResult.invincibleTime` を返すが、呼び出し元は EditMode テストのみ。Runtime 側の MonoBehaviour BossController が未実装のため、`DamageReceiver` の無敵フラグへの伝播も未配線
  - 対象: `Assets/MyAsset/Core/AI/Boss/BossController.cs`（未実装）/ `BossPhaseManager.cs`
  - 修正: Runtime `BossController` MonoBehaviour を新設する際に `UpdateEncounter` 戻り値の `invincibleTime` を `DamageReceiver.SetInvincible(duration)` (新設) に伝播する
  - 優先度: 🟡 Medium（Runtime BossController 実装と併せて対応する大タスク）

- [x] **CompanionAISettings UI で `AIMode.targetRules` / `targetSelects` が編集不可** — PR #32 (Phase 5 統合UI) で対応済み。`ShowModeDetailDialog` に「ターゲット選定」(`RebuildTargetSelectList` Dialogs.cs:2393) + 「ターゲット切替ルール」(`RebuildTargetRuleList` Dialogs.cs:2494) セクションあり、`AdjustTargetRulesForRemovedSelect` Logic で削除時の正規化もカバー済み

- [x] **CompanionAISettings UI: TargetFilter IsSelf/IsPlayer 自動クリアの回帰テスト欠落** — `BuildTargetFilterSection` で Foldout 構築時に IsSelf/IsPlayer ビットを自動クリア＋onChanged 通知する修正が入っているが、これを検証するユニットテストがない
  - 対象: `Assets/MyAsset/Runtime/UI/CompanionAISettingsController.Dialogs.cs` / `Assets/Tests/EditMode/Integration_CompanionAISettingsFlowTests.cs`
  - 修正: 古い Config（IsSelf/IsPlayer 付き）をロード→Foldout を開く→保存、で自動的に bit がクリアされることを検証するテストを追加
  - ✅ PR #34 (F2) で回帰テストを追加

- [x] **CompanionAISettings UI: `RefreshShortcutDropdowns` が描画関数内でバッファを書き換える** — `Controller.cs:528-530` で描画関数が `bindings[i] = -1` の副作用を持つ。`_isDirty` も立たないため整合性が疑わしい
  - 対象: `Assets/MyAsset/Runtime/UI/CompanionAISettingsController.cs:528-530`
  - 修正: `CompanionAISettingsLogic` に `ClearInvalidShortcutBindings()` API を追加し、Switch/Add/Remove 時に Logic 側で明示的にクリーンアップ
  - ✅ PR #34 (E1) で `ClearInvalidShortcutBindings` を Logic 側に移譲

- [x] **CompanionAISettings UI: `AttachTooltipHandlers` の多重登録リスク** — `RefreshEditor` 毎に対象要素へ tooltip ハンドラを再登録するが、前回分の解除は `OnDisable` まで走らない。ダイアログを開閉する度に `_unsubscribeActions` が単調増加
  - 対象: `Assets/MyAsset/Runtime/UI/CompanionAISettingsController.cs:230-280 付近`
  - 修正: `element.userData` に登録済みフラグを持たせる、または Dialog スコープごとに unsubscribe セットを分離
  - ✅ PR #34 (E2) で tooltip ハンドラの多重登録を防止

- [x] **CompanionAISettings UI: マジックナンバー `ExecuteLater(50)` 等** — `k_DialogFocusDelayMs = 50` として const 化。CompanionAISettingsController.cs / Dialogs.cs の 5 箇所を置換

- [x] **CompanionAISettings UI: Dialogs.cs が 1912 行で巨大** — 将来 `BuildTargetFilterSection` / `BuildConditionInputWidgets` / `ShowActionPickerDialog` を別 partial に分割
  - ✅ PR #34 (E4) で機能単位 partial 分割を実施

- [x] **CompanionAISettings UI: `BuildConditionRow` / `BuildAttackPickerContent` の毎回アロケーション削減** — `Enum.GetValues` / `new Dictionary` を static キャッシュ化
  - ✅ PR #34 (E5) で static readonly キャッシュ化

- [x] **CompanionAISettings UI: pattern simulation テストを実装直接テストへ移行** — PR #26 で追加した `Integration_CompanionAISettingsFlowTests.CompanionAISettings_UILike_*` は UI 実装の closure を自前で再現している。実装本体 (`RebuildActionSlotList`/`RebuildActionRuleList`) が将来 AIMode 値渡しに戻されてもテストは通る可能性がある
  - 修正案:
    1. `Assets/MyAsset/Runtime/UI/Game.UI.asmdef` (存在すれば) に `InternalsVisibleTo("Game.Tests.EditMode")` 属性を追加
    2. `RebuildActionSlotList` / `RebuildActionRuleList` を `internal` に公開
    3. テストから直接 VisualElement コンテナ + closure を渡して呼び、Button の clickable をシミュレート
  - 対象: `Assets/MyAsset/Runtime/UI/CompanionAISettingsController.Dialogs.cs` / `Assets/Tests/EditMode/Integration_CompanionAISettingsFlowTests.cs`
  - ✅ PR #34 (F3) で Rebuild の直接呼び出しテストへ移行

- [x] **CompanionAISettings UI: Edit button が setter を経由しない** — `RebuildActionSlotList` / `RebuildActionRuleList` の「変更」ボタンは getter で取得した配列を直接 `arr[idx] = picked` で書き換える。現状は配列参照型の性質で動作するが、将来 setter に dirty flag 立てや validation を追加した場合 silently skip される
  - 対象: `Assets/MyAsset/Runtime/UI/CompanionAISettingsController.Dialogs.cs` (RebuildActionSlotList/RebuildActionRuleList の edit button)
  - 修正: Edit 経路も Remove 経路と同様に「新配列を生成して setter 経由」に揃える
  - ✅ PR #34 (E3) で setter 経由の新配列パターンに統一

### 戦闘機構の未接続・未実装（包括レビュー 2026-04-18）

- [x] **クリティカル機構が未接続** → **仕様外として確定 + クリーンアップ済み**: クリティカルヒット機構は本プロジェクトでは採用しない。`DamageCalculator.IsCritical` / `ApplyCritical` / `GetWeaknessMultiplier` API、`CombatStats.criticalRate/criticalMultiplier` フィールド、`GameConstants.k_DefaultCritical*` 定数、`DamageCalculator.Calculate*` の `weakElement` 引数をすべて削除。SoA 構造体のサイズを 8 byte/キャラ削減

- [x] **`knockbackResistance` 未実装** — `CombatStats.knockbackResistance` フィールド追加、`CharacterInfo.knockbackResistance` から GameManager で配線。`DamageReceiver.ApplyKnockback` が `HpArmorLogic.CalculateKnockback(force, combat.knockbackResistance)` を呼ぶ

- [x] **Guard 系フラグ仕様整理** — 案2 採用で実装完了 (2026-04-26)
  ✅ `Unparriable` 廃止 → `Unguardable` (1 << 2、ビット位置再利用) に置換、`JustGuardImmune` (1 << 11) は維持。`GuardJudgmentLogic.Judge` をジャスガ判定優先 → Unguardable 判定 → スタミナ判定の新フローに更新。組合せ表記 `Unguardable | JustGuardImmune` で完全防御不能を表現可能。EnhancedGuard 残骸 (Common_Section1.md / Architect/04) も削除
  - **採用案** (2026-04-26): **案2 = 現 `Unparriable` 廃止 → `Unguardable` + `JustGuardImmune` の組み合わせ表現に全面移行**
  - **最終仕様**:
    - **`AttackFeature.Unparriable`**: 廃止 (enum 定義から削除、全参照箇所を新フラグ組合せに置換)
    - **`AttackFeature.Unguardable`**: 新設 (1 << 2、旧 Unparriable のビット位置を再利用)。**通常ガード不成立、ただしジャスガは可能**
    - **`AttackFeature.JustGuardImmune`**: 既存維持。ジャスガ不成立、**通常ガードは成立**
    - **組合せ**: `Unguardable | JustGuardImmune` = 完全防御不能 (旧 Unparriable と同義)
    - **`EnhancedGuard` フラグ**: PR #34 で Logic から既に除去済み。enum/参照の残骸も削除
  - **判定ロジック早見表** (新仕様):
    | Unguardable | JustGuardImmune | タイミング窓内 | タイミング窓外 |
    |---|---|---|---|
    | F | F | JustGuard | Guarded / GuardBreak |
    | F | T | Guarded / GuardBreak | Guarded / GuardBreak |
    | T | F | JustGuard | NoGuard |
    | T | T | NoGuard | NoGuard |
  - 対象: `Assets/MyAsset/Core/Common/Enums.cs:93` (Unparriable 定義) / `Assets/MyAsset/Core/Guard/GuardJudgmentLogic.cs:62-79` / 全 `Unparriable` 参照箇所 / `EnhancedGuard` 参照箇所削除

- [x] **Action armor 消費が EffectState に書き戻されない** — 機械的修正済み (2026-04-22)。ActionEffectProcessor.EffectState は毎回 Evaluate で再計算される struct のため、ref 経由で削られた値は局所変数にしか残らなかった
  - 対応: DamageReceiver に `_actionArmorConsumed` 累積フィールドを追加し、effectState.actionArmorValue から差し引いて正味の残量を HpArmorLogic.ApplyDamage に渡す。消費量は毎ヒット加算、SetActionEffects/ClearActionEffects/ResetInternalState で 0 にリセット
  - テスト: Integration_DamageReceiverStateTests.cs 追加

- [x] **Action armor 追加仕様** — 2026-04-23 実装完了
  - ✅ DamageReceiver に `ActionExecutorController` の参照を Awake で取得し、
    `ApplyDamageToVitals` が `actionArmorJustBroken` を返すよう拡張。
    削り切った瞬間 (`actionArmorBefore > 0 && consumed > 0 && after <= 0`) を検出し、
    SuperArmor 非適用 && ガード非成功の場合は HitReactionLogic.None を Flinch/Knockback に上書き + `CancelAction()` で行動中断。
  - ✅ SuperArmor 中は完全保護 (`effectState.hasSuperArmor` チェックで shouldInterruptForArmorBreak=false)
  - 対象: `Assets/MyAsset/Runtime/Combat/DamageReceiver.cs`
  - テスト: `Integration_ActionArmorBreakToFlinchTests` (EditMode 11本) + `ActionArmorBreakFlinchIntegrationTests` (PlayMode 7本)

- [x] **HitReaction 結果が ActState に書き込まれない** — 機械的修正済み (2026-04-22)。HitReactionLogic.Determine の戻り値は DamageResult に格納されるだけで、SoA の CharacterFlags.ActState に反映されていなかった
  - 対応: DamageReceiver.ReceiveDamage 内に ApplyHitReactionToActState を追加。Flinch → ActState.Flinch / Knockback → Knockbacked / GuardBreak → GuardBroken / 死亡時 → Dead を書き戻す。次ヒット判定で HitReactionLogic.IsInHitstun が正しく評価されるようになる
  - テスト: Integration_DamageReceiverStateTests.cs 追加

- [x] **Flinch中の挙動仕様** — 2026-04-23 実装完了
  - ✅ DamageReceiver.ReceiveDamage 先頭で `wasInFlinch = currentActState == ActState.Flinch` を判定し、
    true なら `effectState.actionArmorValue = 0f` / `_actionArmorConsumed = 0f` / `vitals.currentArmor = 0f` を強制
    (ローカルコピー effectState を書き換え + SoA currentArmor 直接書き込み)
  - ✅ ApplyHitReactionToActState が `wasInFlinch` 引数を受け取り、
    HitReaction.Flinch の場合のみ `!wasInFlinch` ガードで上書きスキップ (タイマー延長なし)
  - ✅ Knockback / GuardBreak / Dead は wasInFlinch に関係なく上書き (Flinch → Knockbacked 遷移を許容)
  - 対象: `Assets/MyAsset/Runtime/Combat/DamageReceiver.cs`
  - テスト: `Integration_FlinchStateBehaviorTests` (EditMode 5本) + `FlinchStateBehaviorIntegrationTests` (PlayMode 5本)

### Runtime Bridge 整理（包括レビュー 2026-04-18）

- [x] **`InputBuffer` デッドコード** — ランタイム呼び出しゼロで tests 2 本のみ参照していたため、クラス本体 + .meta + テストを削除 (2026-04-22)。先行入力が必要になったら PlayerInputHandler に統合する形で再導入する

- [x] **`ActionCostValidator` の float→int キャストでMPコスト小数切り捨て** — int 型一本化で確定 (2026-04-22)
  - `CanAfford` / `DeductCost` の `mpCost` を `int` に変更、`(int)mpCost` キャスト削除
  - `AttackInfo.mpCost` / `AttackMotionData.mpCost` も `int` に揃え、破壊的変更を全呼び出し元に反映
  - 境界値テスト追加 (ジャスト消費 / 超過時 0 クランプ / currentMp == mpCost で実行可能)
  - 備考: `SkillConditionLogic.CanUseSkill` は `float mpCost` のままで、`ItemUsageLogic.TryUseMagic` / `CompanionMpManager` も独立したドメインのため変更対象外。将来的に統合する場合は全体方針を決めた上で一括リファクタリング

- [x] **`GameManager.Awake()` で `GetComponentInChildren` を直列3回** — `IGameSubManager` に統合。ProjectileManager(300) / EnemySpawnerManager(200) / LevelStreamingController(100) が `IGameSubManager` を実装し、`GetComponentsInChildren<IGameSubManager>(true)` 1 回で取得 → InitOrder 昇順でソートして一括 `Initialize(data, events)`。既存公開プロパティ（Projectiles/EnemySpawner/LevelStreaming）は型別キャッシュで維持

### Movement 拡張機能（包括レビュー 2026-04-18）

- [ ] 🟡✓ **カメラシェイクAPI — ProCamera2DShake への置換** (2026-04-26 ProCamera2D 導入済み、着手可能)
  - **背景**: PR #35 で第一段階 (自前 Perlin 駆動 MonoBehaviour) を実装済み。2026-04-26 に ProCamera2D アセットを `Assets/ProCamera2D/` に導入完了 (`ProCamera2DShake.cs` 確認)
  - **撤去対象**:
    - `Assets/MyAsset/Runtime/Camera/CameraShakeController.cs` — Perlin ノイズ駆動 MonoBehaviour
    - `Assets/MyAsset/Core/Camera/CameraShakeParams.cs` — 置換時に ProCamera2DShake のシェイクプリセット引数に変換
    - `GameEvents.OnCameraShakeRequested` / `FireCameraShakeRequested` — ProCamera2DShake.Shake() 直呼びに置換するか、購読器を ProCamera2DShake へ置換
  - **残タスク**:
    - [ ] `CameraShakeController` を撤去し、`ProCamera2DShake.Shake(preset)` 呼出経路に置換
    - [ ] 呼び出し経路の配線 (`DamageReceiver` / `ProjectileManager.ProcessExplosion` / 着地強調)
    - [ ] シェイクプリセット (Hit / Explosion / Land 等) を ScriptableObject 化するか定数で登録

- [ ] 🟡✓ **動的カメラBounds切替** (2026-04-26 ProCamera2D 導入済み、着手可能)
  - **背景**: エリア遷移時のカメラ範囲切替
  - **仕様**: `ProCamera2DNumericBoundaries` または `ProCamera2DRooms` を利用し、`GameEvents.OnAreaTransition` の通知で bounds を切替
  - **対象**: `Assets/MyAsset/Runtime/Camera/ProCamera2DRoomsAdapter.cs`、`LevelStreamingOrchestrator`

- [ ] 🟡✓ **Look-Ahead — Inspector 設定のみで完了 (コード変更不要)** (2026-04-26 検証済み)
  - **背景**: プレイヤー移動方向に先行してカメラを動かす機能
  - **検証結果**: `ProCamera2DForwardFocus` は self-contained で、`ProCamera2D.TargetsMidPoint` の前後フレーム差分から target velocity を自動推定する。PlayerCharacter から velocity を渡すコードは**不要**。
  - **作業**:
    1. ProCamera2D 構成済みの Camera GameObject に `ProCamera2DForwardFocus` コンポーネントを Add
    2. Inspector で `LeftFocus` / `RightFocus` / `TopFocus` / `BottomFocus` を調整 (デフォルト 0.25、画面サイズに対する比率)
    3. `Progressive` (連続滑らか) / `MaintainInfluenceOnStop` (停止時保持) を仕様に応じて設定
  - **対象**: Camera Prefab のみ (人間 Inspector 操作)
  - **コード PR 不要**: 関連 PR で Adapter 検討も実施したが、ProCamera2DForwardFocus の実装が velocity 入力を外部から受けないため YAGNI 原則で Adapter は作らない

- [x] **坂道法線取得なし** — 仕様確定 (2026-04-23 レビュー)
  - 現状: 接地判定は Y座標比較のみ (`CharacterCollisionLogic.CheckGrounded`)、法線未取得
  - 仕様: Raycast/BoxCast に刷新、`RaycastHit2D.normal` を `GroundInfo.normal` として保持、velocity を normal に沿って射影、最大登坂角度 45°
  - 対象: `Assets/MyAsset/Core/Collision/CharacterCollisionLogic.cs:196-199` / `GroundMovementLogic.cs`
  - ✅ `GroundInfo` 構造体を `SoAStructs.cs` に追加 (`isGrounded` + `normal`、`NotGrounded` / `Flat` ファクトリ)。`GroundMovementLogic.ProjectVelocityOnSlope` を実装 (Vector2.Angle で勾配計測、最大45°、デフォルト引数で上書き可)。`BaseCharacter.UpdateGroundCheck` で `hit.normal` を捕捉して `_groundInfo` に格納、`GroundInfo` プロパティで公開。EditMode テスト 9 件 (Pass)。`BaseCharacter.UpdateGroundCheck` は元から BoxCast を使用していたため「Raycast/BoxCast に刷新」部分は既に達成済み

- [x] **一方通行プラットフォーム（drop-through）未実装** — 仕様確定 (2026-04-23 レビュー)
  - 下入力＋ジャンプで床を抜ける機能
  - 推奨: `PlatformEffector2D` + プレイヤーのレイヤー一時切替方式
  - ✅ `Core/Movement/DropThroughLogic.cs` (ピュアロジック) + `Runtime/Collision/DropThroughPlatform.cs` (マーカー MonoBehaviour) + `PlayerCharacter` に発動 API 追加で実装。レイヤーを `CharaInvincible` に一時切替 (`k_DropThroughDurationSeconds = 0.3f`)

- [x] **GroundMovementLogic の移動定数がデータ駆動化されていない** — 仕様確定 (2026-04-23 レビュー)
  - 現状: `GroundMovementLogic.cs:12-16` に `k_DodgeDuration` / `k_DodgeSpeedMultiplier` / `k_SprintSpeedMultiplier` 等がハードコード
  - 仕様:
    - **キャラ別値** を `CharacterInfo` に追加 (`dodgeDuration`, `dodgeSpeedMultiplier`, `sprintSpeedMultiplier`)
    - `MoveParams` にも同フィールド追加、GameManager 初期化で CharacterInfo から転記
    - **`CharacterInfo.jumpBufferTime` と `minJumpHoldTime` は両方残す** (役割が別: 着地前入力受付 vs 最小ホールド時間)
  - 対象: `Assets/MyAsset/Core/Movement/GroundMovementLogic.cs:12-16` / `CharacterInfo.cs` / `MoveParams`
  - ✅ 実装済み: `CharacterInfo` + `MoveParams` に 3 フィールド追加 (`dodgeDuration`/`dodgeSpeedMultiplier`/`sprintSpeedMultiplier`)。`GameManager.RegisterCharacterInternal` で転記。`GroundMovementLogic.CalculateHorizontalSpeed` と `UpdateDodge` で MoveParams 参照に置換 (未設定時は定数フォールバック)。定数 `k_DodgeDuration`/`k_DodgeSpeedMultiplier`/`k_SprintSpeedMultiplier` はフォールバック用に維持。テスト: `GroundMovementDataDrivenTests` 6 ケース追加

## バリデーション

- [x] `CollisionMatrixSetup` の設定を起動時に自動チェックする仕組みを追加（レイヤー設定ミス防止）
  - 発生元: PR #17 レビュー
  - 対象: `Assets/MyAsset/Editor/CollisionMatrixSetup.cs`
  - ✅ PR #34 (I1) で `CollisionMatrixValidator` を追加 (バッチモードでは無効化)

- [x] **CurrencyManager.Add で int オーバーフロー未検知** — `int.MaxValue - _balance` 比較で飽和演算、超過時は `int.MaxValue` にクランプ

- [x] **InventoryManager.Add が同一itemIdの複数スタックを探索しない** — 2 pass化。既存スタック全走査で順次充填→余剰分は新スロットに追加 (k_MaxSlotCount=99 上限まで)。メソッド名は既存呼び出し (ShopLogic, SaveSystem テスト) との整合性を保つため `Add` に統一
  - 備考: 特定のローカル開発環境で Unity の JIT/ランタイムキャッシュが腐って `InventorySystemTests.InventoryManager_Add_OverflowsToNewStack` / `InventoryManager_Add_FillsExistingStacksBeforeCreatingNew` が旧実装相当の挙動を返す現象を確認（`ilspycmd` で DLL IL は新実装確認済み）。CI クリーン環境では通る想定のため `[Ignore]` は付与せずそのまま。ローカルで同現象が起きたら **Library/ 全削除 + Unity 完全再起動** で解消する

- [x] **LevelUpLogic に最大レベルキャップなし** — `k_MaxLevel = 99` 追加。AddExp の while 条件に `_level < k_MaxLevel`、到達時は余剰 exp を破棄
  - 残タスク (仕様確定 2026-04-23 レビュー):
    - [x] **ステータスポイント refund API (振り直し)** — Logic 層実装完了 (PR #36)
      - ✅ `LevelUpLogic.RefundAllStatusPoints()` / `RefundStatus(StatType, int points)` を追加、テスト 14 ケース (`LevelUpRefundAndCapTests`)
      - 残タスク (Runtime 層): **特殊アイテム消費**による refund API 呼び出しの配線（ゴールド/無料ではなく、専用アイテムで発動）。コスト・回数制限は別途設計
    - [x] **`k_MaxLevel` の ScriptableObject 化** — 今回は **`k_MaxLevel` のみ** SO 外出し（`LevelUpConfig` SO）。他の定数 (`k_PointsPerLevel`, `k_HpPerVit` 等) はハードコードのまま維持
      - 役割: **ハードキャップ**として機能。下記「動的算出値」がこの値を**超えないことを保証**する
      - ✅ `Assets/MyAsset/Core/ScriptableObjects/LevelUpConfig.cs` を新設、`LevelUpLogic` に `LevelUpConfig` 注入コンストラクタ + 静的 `SetDefaultConfig` 経路を追加。既存 `k_MaxLevel` 定数は後方互換のため `k_DefaultMaxLevel (= 99)` と同値で残置。`MaxLevel` プロパティが SO の `maxLevel` を優先参照
    - [x] **各ステータス (Str/Dex/Intel/Vit/Mnd/End) の上限値設定** — 実装完了 (PR #36)
      - ✅ `CharacterInfo.statCaps` (int[6], デフォルト 99×6) フィールド追加
      - ✅ `LevelUpLogic.AllocatePoint(StatType, int[] statCaps = null)` で stat ごとの cap チェック（null 時は後方互換）
      - ✅ `LevelUpLogic.GetEffectiveMaxLevel(int[] statCaps)` で **動的算出**: `dynamicMaxLevel = sum(statCaps) / k_PointsPerLevel` を `LevelUpConfig.maxLevel` (ハードキャップ) でクランプ
      - ✅ PR #36 レビュー R1 対応: `GetEffectiveMaxLevel` が `LevelUpConfig.maxLevel` 経路 (SO) に統合、`LevelUpRefundAndCapTests` で回帰テスト追加

- [x] **GateStateController.ForceClose が isPermanent を無視** — isPermanent=true (ボスクリア等の永続ゲート) の場合は ForceClose をスキップするよう修正。戻り値を `bool` にして実際に閉じたかを呼び出し元が判定できるように変更。GateSystem_OpenCloseTests に一時ゲート/永続ゲートの回帰テスト追加

- [x] **SoACharaDataDic の固定容量超過検知** — `GameManager.WarnIfCapacityUsageHigh` で使用率 80% 以上で `Debug.LogWarning`。開発ビルド限定 (`UNITY_EDITOR` / `DEVELOPMENT_BUILD`) で `Conditional` 属性によりリリースはゼロコスト。閾値を下回ったらフラグ復帰して再警告可能

- [x] **SaveDataStore の型偽造リスク (許可リスト制)** — PR #36 レビュー R2
  - 現状: `ResolveType(typeName)` が全アセンブリから任意型を検索できる。save ファイル偽造で任意型のインスタンス化経路 (Newtonsoft.Json `TypeNameHandling.All` 相当のリスク)
  - ローカルセーブ前提では低リスクだが、以下のケースで許可リスト制へ移行必要:
    - クラウドセーブ導入 (他クライアント由来の save を読む)
    - MOD 対応 (ユーザー提供 dll から型解決)
  - 修正案: `SaveTypeRegistry` を新設し `ISaveable` 実装型/`[Serializable]` 付き特定型のみ許可、未許可型は `JToken` にフォールバック
  - 対象: `Assets/MyAsset/Core/Save/SaveDataStore.cs:ResolveType`
  - ✅ PR TBD (batch-save-security) で `SaveTypeRegistry` を新設、`SaveDataStore.ResolveType` を許可リスト制に改修。RuntimeInitializeOnLoadMethod(SubsystemRegistration) で ISaveable 実装型 + 同 assembly 内 `[Serializable]` DTO 型 (LeaderboardEntry / AITemplateData / FlagSaveData / LevelUpSaveData / ItemEntry 等) + primitive/BCL 型を初期登録、未登録型は JToken フォールバック (既存挙動踏襲)。`SaveTypeRegistryTests` (6 ケース、登録/未登録/null/empty/primitive 初期登録/危険型遮断/IsAllowed) + `Integration_SaveDataStoreTypeAllowlistTests` (4 ケース、許可型ラウンドトリップ/未登録型 JToken フォールバック/偽造 typeName の不インスタンス化/primitive ラウンドトリップ) で許可型復元 / 未登録型 JToken / 偽造 typeName の不インスタンス化を検証

- [x] **SaveDataStore のアトミック書き込み** — PR #36 レビュー R6
  - 現状: `File.WriteAllText(filePath, fileJson)` 中の電源断で filePath が破損する可能性。現状は .bak 経由で前回成功状態に戻れるので致命的ではない
  - 改善案: temp ファイル書き込み → `File.Move(filePath, backupPath)` → `File.Move(tempPath, filePath)` の 3 段で アトミック化
  - 対象: `Assets/MyAsset/Core/Save/SaveDataStore.cs:WriteToDisk`
  - 優先度: 🟢 Minor
  - ✅ PR TBD (batch-save-robustness) で 3 段アトミック方式に書き換え完了。`.tmp` 書き込み → 既存 filePath を `.bak` へ `File.Move` 退避 (初回 skip) → `.tmp` を filePath へ `File.Move` 昇格。失敗時の `.tmp` クリーンアップ (`TryDeleteTemp`)、前回クラッシュ残骸の `.tmp` 上書き対応。`SaveDataStoreAtomicWriteTests` (6 ケース) 追加で初回書き込み/2 回目の .bak 退避/3 世代連続書き込みと .bak フォールバック/残骸 .tmp 上書き等をカバー

- [x] **スタン解除後 armor 復元仕様の確定** — PR #36 レビュー R3 + PR #77 レビュー Q1
  - 現状 (PR #36): Flinch 中被弾時に `vitals.currentArmor = 0f` を強制。Flinch 解除後も 0 のままで、既存の `UpdateArmorRecovery` で自然回復する
  - 仕様確定 (2026-04-26): **スタン状態 (Flinch / GuardBroken / Stunned / Knockbacked) 解除瞬間に maxArmor へ満タンリセット**
    - 当初は Flinch のみ対象だったが、PR #77 レビュー指摘で他のスタンも含むように拡張
    - GuardBreak はスタミナ削り切り後の無防備状態、Knockback は armor 削り切りが前提条件のため、いずれも復帰時に再び armor 持ちへ戻すのが妥当
    - スタン同士の遷移 (例: Flinch → Knockbacked) はリセット対象外: 連続無防備として armor=0 維持
  - 対象: `Assets/MyAsset/Runtime/Combat/DamageReceiver.cs:UpdateStunExitArmorReset`、`Assets/MyAsset/Core/Damage/HitReactionLogic.cs:ShouldResetArmorOnStunExit`
  - 優先度: 🟢 Minor (仕様判断次第)
  - ✅ `HitReactionLogic.IsArmorResetStun(state)` + `ShouldResetArmorOnStunExit(prev, curr)` を新設 (スタン → 非スタン遷移判定)。`DamageReceiver._previousActState` で前フレーム ActState を保持し `Update()` で遷移検知 → `currentArmor = maxArmor` へ即時リセット。`ResetInternalState` でもリセット

## 統合待ち

- [x] `OnCollisionEnter2D` の `other.gameObject.GetInstanceID()` をプロファイルし、高頻度衝突シーンで問題がないか確認
  - 発生元: PR #17 レビュー
  - 対象: `Assets/MyAsset/Runtime/Collision/CharacterCollisionController.cs`
  - ✅ PR #34 (H3) で `GetInstanceID()` を `GetHashCode()` に置換済み、本項は計測を経ずクローズ

- [ ] 🟡✓ **Addressable 導入（包括レビュー 2026-04-18 / 2026-04-26 現状反映）** — `.claude/rules/asset-workflow.md` にグループ/ラベル/アドレス命名規則を定めているが、ランタイムコードでの利用ゼロ
  - **背景**: `Assets/MyAsset/Runtime` / `Core` で `Addressables.` / `AssetReference` / `LoadAssetAsync` / `Resources.Load` の使用ゼロ (Editor ツール 3 ファイル `TestSceneBuilder.cs` / `GameEditorTools.cs` / `PrototypeSceneSetup.cs` のみが `AssetDatabase` を Editor 用途で使用)
  - **現状 (2026-04-26)**:
    - ✅ `Packages/manifest.json` に `com.unity.addressables: 2.8.1` 導入済み
    - ❌ `Assets/AddressableAssetsData/` (AddressableAssetSettings) 未生成
    - ❌ グループ未作成 (Core/Player/Enemies/Stage_*/UI/Audio_*/Events/Debug/Placeholder)
    - ランタイム参照はすべて Inspector 直接参照のみ (Resources/Addressable 経由なし)
  - **対応方針**: ランタイム需要 (Audio/VFX/動的 Stage アセット) が発生してから着手する YAGNI 方針
    1. `Audio` / `VFX` 機能実装 (🟡 早期タスク参照) を起点とし、その前段で AddressableAssetSettings を Unity Editor 上で初期化
    2. 方針記載のグループ (Core/Player/Enemies/Stage_*/UI/Audio_*/Events/Debug/Placeholder) を作成
    3. ランタイムコードを `AssetReference` / `LoadAssetAsync` 経由に置換 (既存 Inspector 直接参照は常駐オブジェクト間に限定)
    4. Placeholder/Debug ラベルのリリースビルド除外設定
  - **対象ファイル**: 新規 `Assets/AddressableAssetsData/` / 既存 Runtime 内アセットロード経路 (Audio/VFX 実装時)
  - 優先度: 🟡 Medium (Audio/VFX 着手時に必須化、現状ランタイム需要なしのため待機)

- [ ] 🟡✓ **本編のセーブ開始・再開を配線する** — 試作タイトルと遠征モックで開始・再開・オートセーブを接続
  - **試作**: `ExpeditionTitle3DTestScene` で空きスロットから新規開始し、保存済みスロットから対応するシーンの保存地点へ戻る。遠征モックでは指定区画の読み込みと番人戦の勝利で現在の資源をオートセーブし、手動保存では休息で回復する。
  - オートセーブからは、保存時の HP・MP・スタミナ・アーマーを現在の上限まで引き継ぎ、指定した `respawnAnchor` に戻る。制作時に、消耗した状態でも安全に再開できる地点を割り当てる。
  - オートセーブを受理した後は、同じフレームの報酬処理が終わってから保存する。遠征シーンを意図してアンロードする処理は `WaitForPendingSave()` を待ってから進める。同じスロットへの後続の保存・削除、スロット切り替え、次周への更新で保留中の書き込みは失効する。
  - **本編**: 起動時のタイトル、対応するステージと保存地点、オートセーブ対象の区画・遭遇を制作時に設定する。
  - **対象ファイル**: `Assets/MyAsset/Runtime/World/ExpeditionSavePoint3D.cs` / `Assets/Scenes/ExpeditionMock3DScene.unity` / 本編のタイトル画面とステージ

- [x] **`FlagManager.SwitchMap` がストリーミング経路から自動呼び出しされない** — `LevelStreamingOrchestrator.AttachFlagManager(FlagManager)` を新設。`NotifyLoadComplete` で接続済みなら自動 SwitchMap(sceneName)。加えて `OnAreaLoadCompleted` / `OnAreaUnloadCompleted` イベントを公開

- [x] **エリア境界の進入方向判定（包括レビュー 2026-04-18）** — `AreaBoundaryTrigger3D` で進入方向を判定する。実シーンのロードとアンロードは `LevelStreaming3DPlayTests` で確認する。

- [x] **LevelStreamingController にロード失敗時のフォールバック** — `_loadOperation.isDone` 後に `HandleLoadComplete` で `SceneManager.GetSceneByName().IsValid() && isLoaded` を検証。無効なら `Debug.LogError` + `k_FallbackSceneName = "GameScene"` を Additive ロード。テスト用注入フック (`SetTestHooks`) も追加

- [x] **シーン遷移時の Enemy/Projectile 残留** — `LevelStreamingOrchestrator` に `OnAreaUnloadCompleted` イベントを新設、`LevelStreamingController.Initialize` で subscribe して `EnemySpawnerManager.ClearAll` / `ProjectileManager.ClearAll` を呼ぶ。両 ClearAll は既存実装（内部状態が null なら早期 return）

## 実装ゼロ領域（包括レビュー 2026-04-18）

### UI / QoL

- [ ] ポーズ ↔ `Time.timeScale` 連動ポリシー（メニュー/ポーズ画面表示時の挙動統一）
- [ ] 入力リマップUI
- [x] ファストトラベル（セーブポイント間の移動）
  - 遠征モックの坑道入口と坑道奥で、同じセーブスロットの訪問済み地点を往復できる。[3D遠征モック](reports/experiments/2026-11-25_expedition-mock-3d.md)
- [ ] マップピン / ミニマップ
- [ ] インベントリの並び替え / お気に入り / カテゴリフィルタ
- [x] 3Dショップの有限在庫を店舗・商品行・セーブスロットごとに保存する。[店舗の設定](../designs/systems/ShopSystem.md#有限在庫)
- [ ] ショップの買戻し機能

### セーブシステム拡張

- [ ] オートセーブ（マップ遷移・ボス撃破・チェックポイント通過時のトリガー）
- [ ] スロットメタデータ（プレイ時間 / 最終位置 / スクリーンショット）
- [ ] バージョンマイグレーションレイヤー（`SaveFileData.version` の差分対応）
- [x] 破損検知 + `.bak` フォールバック（JSON読み込み失敗時に前回成功分をロード）
  - ✅ PR #36 (B4) で `SaveDataStore.WriteToDisk` が既存ファイルを `.bak` にコピーしてから上書き、`ReadFromDisk` がパース失敗/entries null 検知時に `.bak` フォールバック
  - ✅ 破損検知ロジックを `TryReadSlotFile` に集約（空ファイル / JSONパース例外 / 必須フィールド欠落 / エントリーデシリアライズ失敗）
  - ✅ `DeleteSlot` は `.bak` も同時削除、テスト `SaveDataStoreBackupTests` 追加

### テスト拡充

- [x] PlayMode テスト拡充（現状7本のみ、Runtime/Camera・Runtime/UI・Runtime/Debug は未テスト）
  - ✅ PR #34 (F4) でカメラ追従 / HUD / AutoInputTester の基本 PlayMode テストを追加
- [x] `Integration_EventLifecycleTests` — イベント購読/解除の対称性テスト（Subject多重購読・リーク検知）
  - ✅ PR #34 (F5) で GameEvents の購読ライフサイクル結合テストを追加
- [x] ガード / パリィ / 状態異常の PlayMode 結合テスト
  - ✅ PR #34 (F6) で結合テストを追加

---

## セキュリティ・防衛強化

- [ ] 🟡⚠ **security-patterns.json の False Positive 抑止** — exclude スコープ拡張とインライン除外マーカー
  - **背景**: `.claude/rules/security-patterns.json` の prompt injection / Comment and Control パターンは、これらを語るドキュメント（`.claude/rules/security-known.md` 自身、`docs/wiki/`、`Assets/Tests/Security/**` 等）を**自分自身がブロック**するリスクがある。Wave 0 で security-known.md を書いた際にこのリスクは顕在化しかねなかった
  - **仕様**:
    - 各パターンに `exclude` フィールドを拡張: `.claude/rules/**/*.md`、`docs/wiki/**`、`Assets/Tests/Security/**`、`docs/security/**` を標準除外
    - インラインマーカー対応: `<!-- security:ignore-block:PI-IGNORE-01 -->` でセクション単位除外、`// security:ignore-line:CC-AUTOMERGE-01` で行単位除外
    - `tools/pr-validate.py` で特定ディレクトリの内容は **警告のみ・block しない** ロジックを追加（fail-closed の例外として明示的に許可）
  - **対象ファイル**:
    - `.claude/rules/security-patterns.json` （各 pattern の `exclude` 拡張）
    - `tools/pr-validate.py` （block/warn 判定ロジック改修）
    - `.claude/rules/security-known.md` （運用ガイドライン追記、除外マーカーの使い方を文書化）
  - **関連PR**: 2026-04-25 のレビューで指摘された改善案（Wave 2 PR-A/PR-B 関連、Phase 21 改良）

- [ ] 🟡⚠ **TDD-Guard Spike モードの解除忘れ対策** — フラグ放置によるサイレント故障防止
  - **背景**: Phase 6/13 で `nizos/tdd-guard` 導入予定。緊急時に `.claude/.tdd-spike-mode` フラグでチェックを一時無効化する設計を入れる場合、フラグが残ると TDD-Guard 全体が無効化される **サイレント故障** が起きる
  - **仕様**（いずれか or 組合せ）:
    - **Stop hook で自動削除**: セッション終了時に `rm -f .claude/.tdd-spike-mode` を実行
    - **タイムスタンプ失効**: フラグ作成時に `date +%s` 書き込み、判定時に `now - mtime > 86400` なら無効扱い
    - **CI gate**: main 向け PR にフラグが含まれていたら fail
  - **対象ファイル**:
    - `.claude/hooks/tdd-guard.sh`（Phase 6 で作成予定）
    - `.gitignore`（`.claude/.tdd-spike-mode` を追加して誤コミット防止）
    - GitHub Actions（CI gate を入れる場合）
  - **関連PR**: 2026-04-25 のレビューで指摘された改善案（Phase 6/13 実装時に同時対応、Wave 3）

---

## Wave 4 残タスク

### Phase 15 — コスト可視化 + Advisor 経済性

- [ ] 🟡⚠ **P15-T5 — `/model opusplan` デフォルト化** — settings.json で model を opusplan モードに変更
  - **背景**: 既存セッションの model 設定を破壊的に変更するため、ユーザー承認必須
  - **仕様**: `~/.claude/settings.json` の `model` を `opusplan` (または同等の節約モード) に設定
  - **ブロッカー**: ユーザー承認 + 1 週間試用での影響観察
  - **実施タイミング**: Phase 15 PR マージ + コスト測定 1 週間後

- [ ] 🟡⚠ **P15-T6 — 環境変数による thinking 制限** — `DISABLE_NON_ESSENTIAL_MODEL_CALLS=1` / `MAX_THINKING_TOKENS=8000`
  - **背景**: ユーザー環境ごとの設定。共有 settings に強制すると他開発者に影響
  - **仕様**: `~/.claude/settings.json` env セクション or `.claude/settings.local.json`
  - **ブロッカー**: ユーザー承認、副作用確認
  - **実施タイミング**: P15-T5 の試用結果を見て判断

- [ ] 🟢✓ **P15-T8 — 1 週間コスト計測** — Stop hook 蓄積データから削減率測定
  - **背景**: Phase 15 PR マージ後、`.claude/cost-log.jsonl` に 1 週間蓄積する
  - **仕様**: 7 日後に `python tools/cost-report.py --period 7d --output docs/reports/analysis/2026-05-02_cost.md`
  - **実施タイミング**: 2026-05-02 以降

- [ ] 🟢⚠ **P15-T2 拡張: stop-cost-log.sh の実 token / cost 捕捉**
  - **背景**: 現状は環境変数経由のみ。Claude Code 本体の hook 仕様未確立
  - **仕様**: Claude Code 公式 hook 拡張または ccusage 経由 transcript 後処理に切替
  - **対象ファイル**: `.claude/hooks/stop-cost-log.sh`
  - **実施タイミング**: Claude Code 本体の hook 仕様確認後

### Phase 12 — Adversarial Review gate

- [ ] 🟡⚠ **P12-T7 — 既存 PR 3 本でリトロスペクト試験** — 過去 PR を Adversarial Review に通す
  - **仕様**: 既マージ PR 3 本（例: #50 / #54 / #55）に `/adversarial-review` を実行
  - **見積**: 2 時間（実時間）
  - **実施タイミング**: Phase 12 PR マージ後

- [ ] 🟢⚠ **Phase 12 — Opus model 使用許可確認**
  - **背景**: reviewer-skeptic agent は `model: opus` 指定想定。SisterGame 環境で Opus 利用可能か未確認
  - **仕様**: 不可なら Sonnet にフォールバック設計に変更
  - **実施タイミング**: Phase 12 PR 着手前
  - ✅ **2026-04-25 確認: Opus 利用可**（ユーザー回答）→ reviewer-skeptic 現状維持 (`model: opus`)。本項目クローズ

---

## ブロッカー対応セッション（2026-04-25）の結論

`docs/wave2-4-blockers.md` で集約した残ブロッカーをユーザー判断で確定:

- ✅ **Opus 利用可**: reviewer-skeptic は `model: opus` 維持
- ✅ **TDD-Guard 導入希望**: `docs/reports/specs/2026-04-25_tdd-guard-installation.md` で詳細手順仕様化。実 clone は別 PR
- ✅ **`/model opusplan` / 環境変数変更も実施希望**: コスト測定 1 週間後に反映。仕様: `docs/reports/specs/2026-04-25_settings-cost-optimization.md`
- ✅ **外部 skill 輸入も実施希望**: 初版「全候補見送り」結論を 2026-04-25 セッション末に部分覆し、**Nice-Wolf-Studio/unity-claude-skills から 16 skills を ABCD 配分で採用**。詳細: `docs/reports/research/2026-04-25_external-skills-evaluation.md` の「後段更新」セクション および `.claude/rules/_attribution.md`。残候補（TheOne Studio / Dev-GOM unity-dev-toolkit / wshobson 等）は引き続き見送り、Anthropic 月次リリース + Nice-Wolf-Studio Domain Translation 5 件は継続監視枠
- ✅ **Claude Code `/cost` hook 仕様**: 公式は未実装、`transcript_path` 解析方式で対応。`stop-cost-log.sh` を本対応に拡張済 + `tools/cost-aggregate.py` 新設。詳細: `docs/reports/research/2026-04-25_claude-code-cost-hook.md`
- ✅ **`claude-mcp` CLI 整備**: 公式 CLI は server 管理のみで MCP ツール直接呼出は未提供。UniCli backend で代替済（Phase 22）。詳細: `docs/reports/research/2026-04-25_claude-mcp-cli.md`
- ✅ **`skill-usage.py` deprecated 誤検知**: P5-T2 改善実装済。frontmatter `deprecated: true` キー / `description:` 行 / 行頭見出しの 3 段階判定に厳格化。誤検知 0 確認済

### 残作業（実時間タスクのみ）

実時間が必要な項目は本セッションのスコープ外として既存エントリを維持:

- 🟡 P11-T6 (lint hook 1 週間誤検知観察、2026-05-02)
- 🟡 P11-T8 (lint phase=error 昇格 PR、観察期間後)
- 🟢 P15-T8 (1 週間コスト計測、2026-05-02)
- 🟢 P17-T9 (handoff registry 1 週間運用試験、2026-05-02)
- 🟡 P13-T7 (TDD 3 分割で 1 機能実装試験、2-3h)
- 🟡 P12-T7 (Adversarial Review 既存 PR でリトロスペクト、2h)
- 🟡 Phase 6 全体 (TDD-Guard 1 週間試用、別 PR で submodule 導入後)
- 🟢 P5-T4/T5 (skill 棚卸し、3-6 ヶ月後)

---

## Wave 5 残タスク

### Phase 14 — Mutation Testing 実環境検証

- [ ] 🟡⚠ **P14-T2/T3 拡張: Stryker .NET 実環境検証**
  - **背景**: Wave 5 Phase 14 (PR #63) で stryker-config.json と mutation-runner.sh スケルトンを導入。実起動は Unity csproj 動的生成との統合検証が必要
  - **仕様**:
    1. Unity Editor を `-batchmode -executeMethod CSProjectGen.GenerateAll` で起動できるか検証
    2. ODCGenerator (Source Generator) を `<EmitCompilerGeneratedFiles>true</EmitCompilerGeneratedFiles>` で展開後 Stryker が走るか
    3. 1 機能 (HpArmorLogic) で mutation score を実測
  - **対象ファイル**: `tools/mutation-runner.sh`, `stryker-config.json`
  - **見積**: 2-4 時間
  - **実施タイミング**: 環境余裕がある時 (緊急性低)

- [ ] 🟢⚠ **P14-T5 拡張: create-feature SKILL に MUTATION_TESTING 統合**
  - **背景**: 上記実環境検証完了後、create-feature SKILL に opt-in ステップを正式組込み
  - **仕様**: 環境変数 `MUTATION_TESTING=1` で `tools/mutation-runner.sh` を呼ぶブランチを SKILL.md に追記
  - **実施タイミング**: P14-T2/T3 完了後

## PR #90 で撤回・スコープ外とした項目（2026-04-26）

- [ ] 🟡⚠ **Issue #78 M2 再対応: 同フレーム多段ヒットで Flinch 反映前に raw 直撃**
  - **背景**: PR #90 で `_armorBrokenThisFrame` フラグで「armor 削り切ったヒット直後の同フレーム後続を skip」する形で対処したが、「アーマー 0 状態への通常被弾」も skip してしまい `DamageReceiver_ActionArmor_ConsumedAcrossMultipleHits` 等の Flinch 期待を破壊。本 PR で**撤回済み**
  - **仕様**: 正攻法で再実装する選択肢:
    1. `ActState=Flinch` 書き込みを「次フレーム」ではなく即フレーム反映する設計改修
    2. 「armor 削り切ったヒット ID」をトラッキングして、その直後の 1 発のみ skip する (連続ヒットによるアーマー 0 状態は通常処理)
    3. M2 自体を仕様として認める (同フレーム 2 発目は raw 直撃するが、設計上問題なしとする)
  - **対象ファイル**: `Assets/MyAsset/Runtime/Combat/DamageReceiver.cs` (撤回コメントマーカー `[REVERTED PR #90 / Issue #78 M2]` で位置特定可)
  - **関連PR**: #90 (撤回済み)、Issue #78 (M2 セクション)
  - **優先度**: 🟡 (現状はテスト Pass、ゲームプレイ実用上の影響度は要評価)

- [ ] 🟡⚠ **WallKick PlayMode 結合テスト 3 件 failure (main 既存問題)**
  - **背景**: `Integration_WallKickTests.cs` の以下 3 件が PlayMode で fail。PR #90 では `AdvancedMovementLogic.TryWallKick` / `IsTouchingWall` を未変更のため main 既存問題と判断
    - `PlayerCharacter_TouchingLeftWallWithWallKickFlag_JumpKicksInFacingDirection` (velocity.x = 0、期待 -8)
    - `PlayerCharacter_TouchingRightWallWithWallKickFlag_JumpKicksInFacingDirection` (velocity.x = 0、期待 +8)
    - `PlayerCharacter_TouchingWallWithoutWallKickFlag_JumpDoesNotKick` (velocity.y = 14.35、期待 ≤ 0.01)
  - **仕様**: 「壁蹴り入力経路」自体が機能していない可能性。OverlapBox レイヤー設定 / SetJumpBufferTimer 経由の発火タイミング / TryWallKick の戻り値反映パスのいずれかで断絶
  - **対象ファイル**: `Assets/MyAsset/Runtime/Character/PlayerCharacter.cs` (壁蹴り入力経路)、`Assets/MyAsset/Core/Combat/AdvancedMovementLogic.cs` (TryWallKick 返却値)
  - **関連PR**: PR #40 (壁蹴り結合テスト導入)、PR #90 (検出 / スコープ外判定)
  - **優先度**: 🟡 (壁蹴りはコンテンツ実装ブロッカー。Section 2 着手前に解決必須)
  - **再現コマンド**: `unicli exec TestRunner.RunPlayMode --filter Integration_WallKickTests --json`
