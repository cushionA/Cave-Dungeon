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

- `RetiredInstantActions_PickerOmitsGimmicksAndStandaloneWarps` で、遠征用・試験用のシスターとも「爆発物を撃つ」「レバーを引く」が候補に出ず、「回避」を選べる。
- `RetiredInstantActions_LoadedRuleFallsThroughToGuard` で、旧番号6または7を先頭に置いた戦術を保存して読み込む。旧番号は変わらず、シスターは次のルールの「ガード」を実行する。
