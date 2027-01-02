# 機能経路の再確認

[機能経路の記録](call-paths.json) の参照検査は、接続済みの経路に記載されたファイルや識別子を検査する。ゲームを操作した結果は、Unity で各テストを実行して確認する。

## 変更されたファイルを絞り込む

初回はデータベースを初期化する。インポートは既存の別経路を消さないため、ブランチを切り替えた場合は表示されたキーが現在の記録にも含まれるか確認する。作業中のブランチで [feature-db](../tools/feature-db.py) に経路を取り込み、保存済みのハッシュと作業ツリーを比較する。

```bash
python3 tools/feature-db.py init
python3 tools/feature-db.py import-call-paths --file designs/call-paths.json --create-missing-features
python3 tools/feature-db.py call-paths --changed-only
python3 tools/feature-db.py call-paths LongExpedition3D --changed-only
```

`changed_implementation` は実装手順のファイル、`changed_tests` は試験、`changed_related` はハッシュだけが登録された関連ファイルを示す。`changed_files` は全差分を含む。共通ファイル内の別メソッドの変更やファイルの削除でも差分になる。差分があるだけで試験を失敗扱いにはしない。テストの結果は対象コミット、実行環境、フィルターとともに残す。検証状況と対象ファイルのハッシュは、該当する試験を実行して確認した経路だけ更新する。

## 遠征の変更と確認箇所

同じ操作でも遠征モックと暁鐘遠征で初期状態や上限が異なる。PR の説明を読み返すときは、後続の変更を含むシーンと次の試験を照合する。

| 変更 | 現在の仕様 | 確認に使う試験 |
| --- | --- | --- |
| [#681](https://github.com/cushionA/Cave-Dungeon/pull/681)・[#707](https://github.com/cushionA/Cave-Dungeon/pull/707) | [ミニマップ](systems/MapSystem.md)はカタログに通路指定があれば優先する。暁鐘遠征では設定で有効にする。 | [第1区画の分岐と壁](../Assets/Tests/PlayMode/LongExpeditionPlayTests.Hud.cs) |
| [#671](https://github.com/cushionA/Cave-Dungeon/pull/671)・[#710](https://github.com/cushionA/Cave-Dungeon/pull/710) | [被弾](systems/DamageSystem.md#ダメージ計算式)では表示するダメージと実際のHP減少量を分ける。通常ガードの消費はガード削りと受け値から求める。 | [整数境界](../Assets/Tests/EditMode/DamageCorCalcTests.cs)・[東橋での盾とバリア](../Assets/Tests/PlayMode/ExpeditionMock3DScenePlayTests.BridgeGuard.cs) |
| [#686](https://github.com/cushionA/Cave-Dungeon/pull/686)・[#687](https://github.com/cushionA/Cave-Dungeon/pull/687)・[#718](https://github.com/cushionA/Cave-Dungeon/pull/718)・[#734](https://github.com/cushionA/Cave-Dungeon/pull/734) | [騎士の装備](systems/ItemIdentity3D.md)では武器とコアで魔法を決める。連携火球はシスターの技。短剣を持って始めるのは遠征モック。 | [武器と魔法](../Assets/Tests/PlayMode/ExpeditionActionAnimationMockPlayTests.WeaponMagic.cs)・[当身と追撃](../Assets/Tests/PlayMode/ExpeditionActionAnimationMockPlayTests.Dagger.cs) |
| [#689](https://github.com/cushionA/Cave-Dungeon/pull/689)・[#721](https://github.com/cushionA/Cave-Dungeon/pull/721) | [召喚](systems/SummonSystem.md)の役割別コスト例と実際の上限を区別する。暁鐘遠征の4隊は予算を共有し、南門にも通常編成で出る。 | [野営地の出撃地点](../Assets/Tests/EditMode/Integration_LongExpeditionTests.cs)・[南門での指揮と撤退](../Assets/Tests/PlayMode/LongExpeditionPlayTests.Purification.cs) |
| [#710](https://github.com/cushionA/Cave-Dungeon/pull/710)・[#728](https://github.com/cushionA/Cave-Dungeon/pull/728) | [加護](systems/SisterProgression.md)の欠片は初回撃破で集まり、成長は祭壇で確定する。加護の確定と倉庫の出し入れでは[保存](systems/SaveSystem.md)されない。 | [所持枠が満杯のとき](../Assets/Tests/PlayMode/ExpeditionInventory3DPlayTests.cs)・[許しを得る](../Assets/Tests/PlayMode/ExpeditionFastTravel3DPlayTests.cs)・[倉庫](../Assets/Tests/PlayMode/ExpeditionFastTravel3DPlayTests.Storage.cs) |
| [#710](https://github.com/cushionA/Cave-Dungeon/pull/710)・[#711](https://github.com/cushionA/Cave-Dungeon/pull/711) | [戦術](ui/CompanionAISettings.md)の待機は加護Lv.2から「祈る」。即時行動で選べるのは「回避」。 | [旧番号の読み込みと候補の説明](#廃止した即時行動) |
| [#729](https://github.com/cushionA/Cave-Dungeon/pull/729)・[#731](https://github.com/cushionA/Cave-Dungeon/pull/731) | [遠征メニュー](systems/UISystem_Basic.md#遠征メニュー)の入口で時間停止が変わる。欠片の分類は「貴重品」で、5列の一覧では「大事なもの」から探す。 | [4タブ、装備枠、所持品と入力の復帰](../Assets/Tests/PlayMode/ExpeditionPreparationTabs3DPlayTests.cs) |
| [#730](https://github.com/cushionA/Cave-Dungeon/pull/730)・[#732](https://github.com/cushionA/Cave-Dungeon/pull/732) | [共有素材の交換](systems/AssetBinding.md#共有する仮ファイル)は代表欄の GUID と local ID を照合する。[取り込み](systems/AssetImport.md)では再実行時も同じ素材を参照する。 | [同一ファイル内の別クリップ](../Assets/Tests/EditMode/Integration_PlaceholderBindingTests.cs)・[再取り込みと登録](../Assets/Tests/EditMode/ImportProfilesTests.cs) |
| [#733](https://github.com/cushionA/Cave-Dungeon/pull/733) | [区画の読み込み](systems/LevelStreaming.md#暁鐘遠征の連続試験)では両遠征の工兵・騎士のモデルを共有し、72区画のシーンと床材は個別に扱う。 | [共有モデルと区画別の梱包](../Assets/Tests/EditMode/Integration_LongExpeditionTests.cs) |

## 遠征で優先する PlayMode の確認箇所

以下は既存試験が扱う範囲。実行結果は各 PR を参照する。

| 対象 | 初期配置・操作・再読込の範囲 | テストメソッド |
| --- | --- | --- |
| 周回 | [闘技場](../Assets/Tests/PlayMode/ExpeditionNextPlaythroughScenePlayTests.cs)の番人を試験から撃破し、確認画面の取消と確定を経て、再読込後の周回と選択枠の保存を調べる | `NextPlaythrough_AfterClearAndConfirmation_ReloadsArenaAndSavesActiveSlot` |
| 補給 | [遠征モック](../Assets/Tests/PlayMode/ExpeditionMock3DScenePlayTests.cs)で所持枠を試験用に埋め、配置済みの品を一部だけ取得した後に残りを回収する | `StarterSupplies_WhenOnlyPartFitsNotifyOnceAndAllowCollectingTheRemainder` |
| 補給と使用 | [配置済みの補給品](../Assets/Tests/PlayMode/ExpeditionConsumablesMockScenePlayTests.cs)を調べ、ベルト操作で回復と地面への攻撃を確認する | `AuthoredSupplies_ThroughInteractionAndBelt_AnimateHealAndBlastTheGround` |
| 会話からの出撃 | [遠征モック](../Assets/Tests/PlayMode/ExpeditionMock3DScenePlayTests.cs)で試験用に支援解禁と編成確定を済ませ、シスターとの会話で出撃を決定し、設定時間後に追従へ復帰するか調べる | `AuthoredDialogueModeSync_RestoresFollowAfterTheSceneDeadline` |
| 戦術編集 | 試験で仲間、[戦術卓](../Assets/Tests/PlayMode/CompanionAISettings3DPlayTests.cs)、戦術を生成してルールの順序を保存し、既定行の表示も確認する | `ModeDetails_SavesRulePriorityAndDisplaysTheActualFallback` |

### 廃止した即時行動

[戦術の試験](../Assets/Tests/PlayMode/CompanionAISettings3DPlayTests.cs)で次の2点を確認する。

- `RetiredInstantActions_PickerOmitsGimmicksAndStandaloneWarps` で、遠征用・試験用のシスターとも「回避」を選べる。即時行動のタブの説明も回避を案内し、爆発物への射撃とレバー操作は説明にも候補にも出ない。
- `RetiredInstantActions_LoadedRuleFallsThroughToGuard` で、旧番号6または7を先頭に置いた戦術を保存して読み込む。旧番号は変わらず、シスターは次のルールの「ガード」を実行する。
