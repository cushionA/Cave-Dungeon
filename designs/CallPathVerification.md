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

### 試験で追加する仕掛け

[戦術の選択画面](../Assets/MyAsset/Runtime/UI/CompanionAISettingsController.Dialogs.ActionPicker.cs) は、対象のシスターにレバーが設定されていないと「レバーを引く」を表示しない。射撃や爆発物の設定が足りないときは「爆発物を撃つ」を無効にし、フォーカスを合わせると理由を確認できる。[戦術卓の試験](../Assets/Tests/PlayMode/CompanionAISettings3DPlayTests.cs) の `ActionPicker_PullLever_SavesTheLeverActionSlotForSisterWithLevers` と `ActionPicker_ShootExplosive_SavesTheExplosiveActionSlot` は、試験中に仕掛けを生成して設定し、行動の保存を調べる。`ActionPicker_PullLever_IsNotListedForSisterWithoutLevers` は設定がないときのレバー操作の非表示と、爆発物への射撃の無効表示・説明を調べる。

通常遠征と暁鐘遠征の初期配置では、シスターのレバー一覧と爆発物一覧は空で、爆発物用の射撃技も未設定。区画内に騎士が操作する仕掛けがあっても、それだけで仲間の戦術に追加されることはない。
