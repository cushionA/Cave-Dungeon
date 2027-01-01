---
name: build-game
description: Build the Unity game for a target platform
user-invocable: true
disable-model-invocation: true
argument-hint: <Platform> (Linux|Windows|WebGL|Android|iOS)
---

# ゲームをビルドする

1. 対象ブランチのEdit ModeとPlay Modeテストを実行する。失敗した場合はビルドを中止する。
2. `/validate-scene` で配布対象シーンの参照を確認する。
3. リポジトリのルートで Python 3.9以降、Bash、Unity CLIを使い、対象プラットフォームのEditorモジュールを準備する。標準のビルド設定で有効なシーンを、その順序でビルドする。

   ```bash
   python tools/build_player.py --target StandaloneLinux64 --mode release \
     --scenes enabled \
     --output Build/Linux/SisterGame.x86_64 --report Build/Linux-report.json
   ```

   明示的に選択する場合は、`--scenes enabled` に替えて実在する各シーンを `--scene Assets/Scenes/…unity` の形でビルド順に渡す。リリースでは対象シーンとその参照先を `.claude/hooks/pre-build-validate.sh --release` で検査し、仮素材が残っている場合はUnityを起動する前に終了する。

   現行の遠征モックをタイトルから開始する非Development Playerは次のコマンドで作る。

   ```bash
   python tools/build_player.py --target StandaloneLinux64 --mode mock --scenes expedition \
     --output Build/Mock/Expedition.x86_64 --report Build/Mock-report.json
   ```

   `--mode mock` は仮素材を警告として扱い、`--scenes expedition` は起動シーン `Assets/Scenes/ExpeditionBootstrap.unity` を選択する。[暁鐘遠征](../../../docs/reports/experiments/long-expedition-3d.md) は `--scenes long-expedition` で同じ起動シーンから長編タイトルを開く。どちらもタイトルや遠征区画は Addressables で読み込む。`--mode development` はDevelopment Buildを作り、デモ音声も開発時の配置を使う。Linuxのヘッドレス環境では、必要に応じてコマンドに `xvfb-run -a` を付ける。

4. 終了コードを確認する。成功時に `--report` へ出力するJSONで、対象プラットフォーム、シーン順、暁鐘遠征の指定（`longExpedition`）、Development設定、ビルド総バイト数、同梱音声・Resourcesを確認できる。

## PC の IL2CPP を試す

`StandaloneLinux64` と `StandaloneWindows64` は上記コマンドに `--il2cpp` を加えると、ビルド用コピーだけで IL2CPP と Managed Stripping Level の Minimal を指定する。省略時はプロジェクト設定に従う。Linux では固定版 Editor の Linux Build Support (IL2CPP) と対応する SDK・ツールチェーンを先に導入する。出力 JSON の `scriptingBackend` と `managedStrippingLevel` を確認する。ビルド成功後もタイトル、戦闘、保存と再開、Addressables、会話とクエストは Player で確認する。

## プラットフォームと出力

| プラットフォーム | `--target` | `--output` の指定例 |
|---|---|---|
| Linux | StandaloneLinux64 | Build/Linux/SisterGame.x86_64 |
| Windows | StandaloneWindows64 | Build/Windows/SisterGame.exe |
| WebGL | WebGL | Build/WebGL |
| Android | Android | Build/Android/SisterGame.apk または .aab |
| iOS | iOS | Build/iOS |

## プラグイン素材の同梱

ビルダーは一時プロジェクトへAssets、Packages、ProjectSettingsをコピーする。リリースとモックでは、`config/player-demo-audio.txt` の21音源だけを、そのコピーでResourcesの外へ移す。`.meta` と音源は一緒に移動するため、元の参照GUIDで依存を検査できる。選択シーンがそれらの音源を参照する場合、またはBuildReportに対象音源が含まれた場合、コマンドはエラーを返す。配布時はこの入口を使う。Unityの通常のBuildボタンは編集中プロジェクトのResourcesを使用する。

作業中のプラグインと私有アセットは元の場所に残る。出力先の親ディレクトリに一時コピーを作り、そのディスクでアセットをインポートする。元プロジェクトのパッケージとシェーダーのキャッシュがあれば、ビルドコピーへ引き継ぐ。終了時に一時プロジェクトを片づける。

## Rider のパッケージ解決

`com.unity.ide.rider` を Unity 公式レジストリから使う場合は、先に元のプロジェクトを指定の Unity で開き、Package Manager で依存関係の解決を完了させる。ビルダーは manifest・ロックファイル・解決記録とキャッシュの版、取得元、fingerprint を照合し、一時コピー内でだけ Rider を `Packages/com.unity.ide.rider` に移す。これにより隔離ビルドでの Rider の再取得を防ぐ。他の依存関係は通常の Unity の解決手順に従う。

`Cannot reuse com.unity.ide.rider` と表示された場合は、元のプロジェクトで Package Manager が `Packages/manifest.json` の指定版を解決できているか確認してからビルドを再実行する。ビルド用のサインイン情報の追加やグローバル設定の変更は不要。
