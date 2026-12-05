---
date: 2026-12-06
session_topic: 3D AIフェーズ3完了とフェーズ4の戦闘要約への引き継ぎ
status: paused
branch: main
related_pr: 279
last_commit: 1ccfd6b4
---

## 現在地

フェーズ3と旧2D AI経路の撤去は [PR #279](https://github.com/cushionA/Cave-Dungeon/pull/279) で `main` に統合済み。マージコミットは `1ccfd6b4`。統合後のツリーはテストしたPR先端 `da6f0582` と一致する。ノート作成前のCloudチェックアウトは `feature/AI2D経路撤去` の同コミットで、作業ツリーはクリーンだった。フェーズ4の実装は未着手。

- `e363d8d4` で旧2D AI撤去後に残っていた実装・テストのコンパイル参照を修正した。
- `da6f0582` で `GameManagerCore` 所有の `AIActorObservationTable` に識別・状態・攻防の値を共有した。候補、ロックオン、射線、報告は観測者ごとに持つ。同じ固定更新内でも値が変われば後続の観測が新しい行を取り、先に取得した観測はその時点の値を保持する。
- Unity `6000.6.8f1` で EditMode 2,423件、PlayMode 925件成功。PlayModeは通常の924件と明示指定の計測1件を実行した。結果IDは `EditMode.88aoj8FT`、`PlayMode.HankMF59`、`PlayMode.FRnC0azy`。
- 16対32では移行前後の標的・行動・発行回数・射線数が一致した。二人が最低HPの敵を選ぶ条件で、個体データ本体は96行・7,680 Bから48行・3,840 Bになった。暖機後のGC割り当ては0。判定時間は敵の選択で短縮し、32体のカウントでは増加した。比較結果は [設計書の移行記録](../../../designs/systems/AIDataRefactor3D.md#7-移行の手順) にある。結果IDは移行前 `PlayMode.shgPZ9Be`、移行後 `PlayMode.SynpzNVT`。
- [自動レビュー](https://github.com/cushionA/Cave-Dungeon/pull/279#pullrequestreview-6204426962) は修正指摘0件。補足検証として、旧形式の保存値 `InstantAction.InteractObject`（`execType: 2`、`paramId: 4`）をUnity PlayModeの一時テストで読み込み、値を復元できること、3D戦術の実行側が `Unsupported` を返すこと、行動の発行が0件であることを確認した。結果IDは `PlayMode.RaSUwrLv`。

## フェーズ4の目標

[設計書の段階4](../../../designs/systems/AIDataRefactor3D.md#7-移行の手順) に従い、AI用の `ActorCombatSummary` を戦闘値の確定時に更新し、判断用の観測が `CombatStats` 全体を毎回取得して攻防を集計する経路を置き換える。受入条件は、装備や状態異常の前後で、要約が元の値と一致し、標的・行動が従来どおりになること。

- **保持する意味**　攻撃・防御は `ElementalStatus.Total` の整数合計。弱点は属性ごとの防御値が0以下であること。`CharacterInfo.weakPoint` や命中時の状態異常倍率とは別の値として扱う。設計書の8 Bと `short` は型の案であり、値域と測定値を確認してから採用を決める。
- **最初に接続する読者**　`CompanionTactics3D.Capture` の戦闘値集計。`EncounterCombatant3D.TrySelectGuardDuration` の自己観測も同じ投影を使うため、どこまで共通化するか確認する。`AIQueryKernel` が使うのは攻防順の整列と弱点フィルター。ガード判定や命中時の耐性は、それぞれの戦闘処理が元の値を読む。
- **観測の契約**　要約の更新と、フェーズ3の観測行の寿命を分けて扱う。新しい観測は更新直後の要約を取り込み、取得済みの観測は保持していた値を読む。同じハッシュで再登録された個体は、世代付き `ActorRef` で区別する。遭遇の観測直前の空間表同期と、探索の物理同期後の距離・射線を維持する。

## 次セッションでやること

1. `git fetch origin main` で統合済みの `1ccfd6b4` が起点に含まれることを確認し、`origin/main` からフェーズ4の作業ブランチを作る。Unity `6000.6.8f1` の起動手順は [README](../../../README.md#codex-cloudでのunity実行) にある。
2. 戦闘値の確定経路を確認し、要約の所有と更新を決める。実装候補は `SoAEquipmentWorld.CommitActor` のように、正本を書き換えた直後かつ外部通知より前の境界で同期する方法。登録時の初期値、着脱・成長・セーブ復元による再計算、登録解除と世代更新も通す。
3. 要約の更新順序と値の一致を回帰テストで固定する。装備変更イベントのコールバック内、状態異常の付与・解除・期限切れ、同じ固定時刻内の再観測、取得済み観測の値保持、ハッシュ再利用を確認する。その後、探索戦術の取り込みを要約経由へつなぎ、`AIActorCombat` と判断カーネルの既存の入出力を活かす。
4. [既存の16対32テスト](../../../Assets/Tests/PlayMode/CompanionController3DPlayTests.cs#L662) で、本人HP・最低HPの敵・敵32体の条件を再計測し、標的・行動・発行回数・射線と暖機後の割り当てを比較する。関連する装備・状態異常・観測テストから始め、仕上げに `bash scripts/run-unity-tests.sh All` を実行する。呼び出し経路の変更は該当エントリに記録し、`python3 -B tools/feature-db.py check-call-path-references` と `python3 -B -m unittest tools.test_feature_db` で確認する。

## 注意点・判断待ち

- `EquipmentStore.Equip` / `Unequip` は再計算後に `OnEquipmentChanged` を通知し、その後に能力値変更を通知する。能力値変更通知だけに要約の更新を結び付けると、着脱通知を受けた側の同期読み取りが古くなる。初回登録や永久能力の適用にも通知を省く経路がある。
- 状態異常の付与・解除は `CharacterStatusEffects` を集計してから通知する。現在の攻防倍率は命中計算側で適用され、`CombatStats` の素の攻防値への書き戻しは行われない。状態異常の前後で素の値との一致を検証する。AIの評価へ実効倍率を導入する場合は、挙動変更として方針を確認する。
- `GetCombatStats` と `GetCombatStatsByIndex` は書き込み可能な `ref` を返し、テストにも直接代入がある。イベント駆動に移す際は、値を変更する経路の通知方法と、直接代入を使うテストの扱いを決める。フェーズ5のモード調停、フェーズ6の階級・狙われ上限を使う指揮、フェーズ8のSoA熱冷分離は後続段階。
- フェーズ3で更新した検証済み呼び出し経路は `capture-3d-companion-observations-for-active-rules` の1本。以前の引き継ぎにある残りのハッシュ一括更新は判断待ち。
- 現Cloudでは、AnyPortraitのインポーター `.meta` をUnity 6.6で再保存し、ロゴ欠落があるQuest MachineのWelcome Window自動表示をオフにしてある。どちらもローカル環境の調整で、別のCloud環境では元の非公開アーカイブの状態から始まることがある。

## 関連ファイル

- [探索の観測取り込み](../../../Assets/MyAsset/Runtime/AI/CompanionTactics3D.cs#L190)・[遭遇の自己観測](../../../Assets/MyAsset/Runtime/AI/EncounterCombatant3D.cs#L84)・[共有行と値の世代](../../../Assets/MyAsset/Core/AI/Core/AIActorObservationTable.cs#L58)・[現在の値の投影](../../../Assets/MyAsset/Core/AI/Core/AIObservationContext.cs#L25)
- [戦闘値のSoA書き込み](../../../Assets/MyAsset/Core/Equipment/SoAEquipmentWorld.cs#L34)・[能力値の再計算と確定](../../../Assets/MyAsset/Core/LevelUp/CharacterStatsSystem.cs#L128)・[装備通知の順序](../../../Assets/MyAsset/Core/Equipment/EquipmentStore.cs#L54)・[個体の登録と解除](../../../Assets/MyAsset/Core/GameManager/GameManagerCore.cs#L139)・[状態異常の通知](../../../Assets/MyAsset/Core/Damage/StatusEffectSystem.cs#L233)
- [観測の弱点と世代のテスト](../../../Assets/Tests/EditMode/AIObservationContextTests.cs#L323)・[攻防順のテスト](../../../Assets/Tests/EditMode/AICore_TargetSelectorExtendedTests.cs#L147)・[装備着脱・成長・再登録のテスト](../../../Assets/Tests/EditMode/Integration_EquipmentRegistrationTests.cs#L80)・[状態異常の反映順のテスト](../../../Assets/Tests/EditMode/Integration_StatusEffectGameFlowTests.cs#L49)

## 関連リソース

- [フェーズ3の統合PR #279](https://github.com/cushionA/Cave-Dungeon/pull/279)・[フェーズ1〜2の統合PR #278](https://github.com/cushionA/Cave-Dungeon/pull/278)・[2D AI撤去の引き継ぎ](2026-12-05_ai-2d-path-removal.md)
- このCloudで残っているテスト結果は `/workspace/scratch/ai-phase3/`、旧セーブの補足検証は `/workspace/scratch/pr279-legacy-interact/` を参照。
