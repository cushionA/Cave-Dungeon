# Unity 6.7 の操作と検証

## 作業ツリーとスキル

1. AGENTS.md の最新版の確認を済ませる。ルートで `source scripts/unity-session.sh` を実行する。`unity self-update --check --format json` と `unity skill install --list --local --format json` で導入状況を確認する。
2. 未導入の場合は `bash scripts/setup-unity-skills.sh` で Codex 用の実体をプロジェクト内に導入し、Claude Code からリンクで参照する。既存の編集を強制上書きしない。クラウドの `using-unity` からも公式の手順を参照できる。
3. CLI 全般は `unity-cli`、Editor 操作は `unity-pipeline`、パッケージの変更は `unity-package-management` に従う。`unity status --project-path "$PWD" --format json` で対象を確認し、別の作業ツリー、未保存シーン、起動中のテストに干渉しない。

## API と設定の確認

- [Editor 版](../../ProjectSettings/ProjectVersion.txt) と [解決済みパッケージ](../../Packages/packages-lock.json) を確認する。描画は [GraphicsSettings](../../ProjectSettings/GraphicsSettings.asset) と [QualitySettings](../../ProjectSettings/QualitySettings.asset) をともに読む。
- API を使う直前にプロジェクト直下で `unity docs --content UnityEngine.Rigidbody.linearVelocity` や `unity docs --package com.unity.inputsystem --content` の対象を置き換えて公式資料を開く。同梱資料がない場合は `--content` を `--url` に替え、対象版の資料を参照する。
- Editor が閉じている場合は [validate-scene](../skills/validate-scene/SKILL.md) で保存済みのシーンと参照を照合する。

## Editor を開いている場合

- `unity command --project-path "$PWD" --query scene --format json` で接続先が提供する操作と引数を確認する。`unity command scene list_open --project-path "$PWD" --format json` で所属を照合する。
- `unity command console status --project-path "$PWD" --format json` の cursor を記録する。変更後は `unity command script recompile` と `unity command script recompile_status` で完了とエラーを確認する。再接続時に操作を重複実行しない。
- `unity command console get -- --since "$cursor"` で新規ログを確認する。既存ログは消去しない。Safe Mode やコンパイル失敗時の古いアセンブリで合否を判断しない。

## プロジェクト固有の検証

- [PR の参照検査](../../.github/workflows/reference-links.yml) は静的検査と補助ツールの試験を行う。EditMode・PlayMode は認証済みの Codex Cloud かローカルで対象版を固定し、[run-tests](../skills/run-tests/SKILL.md) を使う。操作再現は [playtest](../skills/playtest/SKILL.md)、性能測定は `bash scripts/run-unity-performance.sh All`。
- [ビルド](../skills/build-game/SKILL.md) は tools/build_player.py が対象シーンと依存素材を検査して隔離コピーで行う。遠征モックと release の合格条件を分ける。
- 手動フックの unity-console-check.sh は C# 変更後の状態確認用。UNITY_HOOK_PHASE=error のとき確認不能またはエラーで終了値 2。pre-build-validate.sh はシーンと参照素材を確認し、post-build-test.sh は Editor を閉じた状態で PlayMode を実行する。

## 手動の差分確認

settings.json には登録しない。同じシェルで編集前に次を実行する。

```bash
hook=.claude/hooks/unity-console-check.sh
UNITY_CONSOLE_CURSOR=$(UNITY_HOOK_PHASE=error bash "$hook" --baseline)
export UNITY_CONSOLE_CURSOR
```

編集と再コンパイルの完了後、対象パスを指定して実行する。

```bash
printf '%s\n' '{"tool_input":{"file_path":"Assets/Example.cs"}}' | UNITY_HOOK_PHASE=error bash "$hook"
```

累計件数は使わない。Editor の再起動、ログ欠落、未接続、基準なし、コンパイル中・失敗時は確認不能として扱う。既定の warn では確認不能時は静かに終了し、新規エラーのみ通知する。厳密な検証では前後とも error を指定する。
