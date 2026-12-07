---
date: 2026-12-07
session_topic: リモートのイシューを順に処理する（#318完了・#80クローズ・#349着手前）
status: in-progress
branch: ccr-2f599e0a-nm5wph
related_pr: null
last_commit: 2df068c
---

## 依頼と決定事項

- 依頼: リモートのGitHub Issuesを順に処理する。Unityのテストができない環境では、動作確認用のイシューを立て、確認対象を追記していく。
- ユーザーの決定（2026-12-07）:
  - 変更は作業ブランチ `ccr-2f599e0a-nm5wph` に積み、**最後にPRを1本**作る。PR本文に処理したイシューの `Closes #N` を並べる。
  - 仕様確定（✓）のイシューを先に処理し、判断が必要な ⚠/🔶 のイシューは**後で優先度順にまとめて質問**する。
- ユーザー設定: 長いコードを書く前に方針を確認する。回答は日本語。

## 現在地

- **完了**:
  - `2df068c` #318 リリース前の仮素材検査で `PLACEHOLDER_` で始まる素材を検出する（`tools/check_build_placeholders.py`、`tools/test_pre_build_validation.sh`、`.claude/rules/unity-hooks.md`）。シェルテストが成功し、旧コードで追加テストが失敗することも確認済み。コミットに `Closes #318` を書いた。
  - #351 を起票した: [🟡✓] クラウドのセッションで処理したイシューの変更をUnityで確認する。C#の変更ごとに「確認対象」へ追記する。まだ項目はない（#318はPythonのみでここで検証済み）。
  - #80 を調査結果のコメント付きで閉じた。L1・L2は対応済み、L3・L4・L6・L7は対象ファイルが撤去済み、L5（`ManagedCharacter`）はSoA生成器の `classType` と破棄済み参照の判定のために残す。
  - #307 に、`ChallengeManager`・`LeaderboardManager` が `ISaveableWithMissingEntry` を未実装である旨をコメントした。
- **進行中**: #349（文書の書き直し）に着手する直前。まだファイルは変更していない。
- **未着手（✓、この順で処理する）**: #349 → #347 → #348 → #350 → #325

## 次セッションでやること

1. `git fetch origin ccr-2f599e0a-nm5wph && git checkout ccr-2f599e0a-nm5wph` で本ブランチに入る。
2. Unity Editorと非公開アセットが使えるか確認する（`ls /workspace/.cave-dungeon/unity/editors`、`bash scripts/setup-codex-unity.sh --check`）。使えれば、C#の変更はコンパイルとテストまで行い、#351 への追記は不要になる。
3. **#349**: `instruction-formats/event-scene.md` と `.claude/skills/create-event/SKILL.md` を3Dの現行の仕組み（`ExpeditionEventEntry3D`・`ExpeditionEventPlayback3D`・Dialogue System）に合わせて書き直す。`CLAUDE.md` の「イベントシーン」の行（`event_zone`）も直す。出力先 `designs/events/` を作り、既存の「封印の門が開く」（`Assets/Scenes/ExpeditionEvent3DScene.unity`）を新しいフォーマットで書き起こして確認する。
4. **#347**: 着手前に方針をユーザーに確認する（規模が大きい）。モーション一覧のScriptableObject、Dialogue Systemのシーケンサーコマンド `Motion(name, target)` / `MotionStop(target)`、会話で `Time.timeScale` を止めない、遭遇中は会話を始めない、工兵長への `CharacterActor3D` 付与。
5. **#348**（#347の後）、**#350**、**#325** の順に進める。C#を変えたら、Unityで確かめる対象を #351 の「確認対象」に追記する。
6. ✓ の処理後、⚠/🔶 のイシューの判断事項を🔴から順にまとめて質問する（下の仕分けを参照）。
7. 最後にPRを1本作る。本文に `Closes #318` と処理したイシューを並べ、#351 を関連として書く。

## 残りのイシューの仕分け（2026-12-07時点）

| 区分 | イシュー |
|---|---|
| ✓ ここで進める | #349, #347, #348, #350, #325 |
| ✓ だがUnityが必要 | #326（実行確認）、#335・#333・#336（計測）、#328（本編のステージ待ち）、#327（AI地形の実験） |
| 🔴 判断が必要 | #317, #316, #315, #314, #313, #312, #311, #310 |
| 🟡 判断が必要 | #329, #324, #322, #321, #320, #319 |
| 🟢 判断が必要 | #345, #344, #343, #342, #341, #340, #339, #338, #337, #334, #331, #330, #323, #307, #273 |

## 注意点・ブロッカー

- このセッションのコンテナは、ユーザーが更新したセットアップスクリプトより前に作られた。`/workspace` がなく、Unity Editorも非公開アセット（Pixel Crushers・Sirenix・AnyPortrait・SensorToolkit）もない。
- .NET SDK 8.0.428 はスクラッチパッドに入れたが、コンテナとともに消える。Unity Editorのインストールは自動モードの判定で拒否された（ユーザーには未報告のまま中断）。
- `Assets/Integration/` にはasmdefがなく、Pixel Crushers と同じ Assembly-CSharp でコンパイルされる。非公開アセットがない環境では、#347 のシーケンサーコマンドはコンパイル確認できない。
- `python3 tools/check_build_placeholders.py --mode dev`（シーン指定なし）は、URPのLitシェーダー（GUID `933532a4fcc9baf4fa0491de14d08ed7`）が `Library/PackageCache` にないため失敗する。#318 の変更前から起きる、クローン環境だけの事象。
- #347 の注意: 会話開始時に `DialogueSystemBridge` が `Time.timeScale = 0` にしている（`Assets/Integration/DialogueSystemBridge.cs:88`）。戦闘準備（`ExpeditionLoadoutPanel3D.cs:141`）とワールドマップ（`ExpeditionWorldMap3D.cs:139`）は `Time.timeScale <= 0` で会話中を判定しているので、置き換えが必要。

## 関連ファイル

- `tools/check_build_placeholders.py:15` — 仮素材の名前の判定（`PLACEHOLDER`、`is_placeholder`）
- `tools/test_pre_build_validation.sh` — 末尾に #318 のテストを追加
- `instruction-formats/event-scene.md` / `.claude/skills/create-event/SKILL.md` — #349 の対象
- `Assets/MyAsset/Runtime/World/ExpeditionEventEntry3D.cs` / `ExpeditionEventPlayback3D.cs` — 現行のイベントの仕組み
- `Assets/MyAsset/Runtime/Combat/GameActionRuntime.cs:118` — `PlayMotion`（#347・#348）

## 関連リソース

- 関連イシュー: #351（Unityでの確認対象）、#326（既存経路の実行確認）
- 処理済み: #318（コミット済み、PRで閉じる）、#80（クローズ済み）
