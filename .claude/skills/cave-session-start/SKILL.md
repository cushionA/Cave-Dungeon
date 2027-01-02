---
name: cave-session-start
description: Cave-Dungeon のクラウドセッション開始時に使用する。調査、編集、Issue 作成、試遊の前に Unity 認証、対象リポジトリ、GitHub の最新 main との一致を確認する。
---

# Cave-Dungeon の作業開始

対象は `/workspace/Cave-Dungeon`。前のセッションの作業コピー、Unity のインストール状況、ログインの成功だけで版を判断しない。

1. まず `/workspace/.cave-dungeon/unity/official-cli/bin/unity auth status --format json` で認証を確認する。未認証なら同じ CLI の `auth login --format json --no-log-proxy` を開始し、プロセスを維持して一時 URL を本人にすぐ伝える。失敗時も直ちに知らせる。一時 URL はファイルやログに残さず、パスワードやトークンは要求・保存・出力しない。完了後は再度 `auth status` で確認する。認証待ちの間も Git の確認は進められる。
2. 通常はプロジェクト直下で以下を一度実行する。セットアップ済みの環境では `/workspace/.agents/skills/cave-session-start/scripts/check-main.sh` を優先し、古いチェックアウトの手順を実行しない。ログインシェルの自動実行やセッション印だけで完了扱いにしない。ユーザーが別の版を明示した場合はその版を優先し、対象の実際のパスとコミットを照合する。

   ```bash
   bash .claude/skills/cave-session-start/scripts/check-main.sh
   ```

3. 出力のパス、HEAD、origin/main、左右の件数を確認する。右が 0 の場合だけその作業コピーを使う。右が正なら実装、試遊、結果の転用を止める。追跡外ファイル、未保存の変更、独自コミットを消さない。取得した main の AGENTS.md に従い、変更を保護して最新の版に切り替え、そこで再照合する。別の作業ツリーを使う場合はそのディレクトリで `git rev-parse HEAD origin/main` と `git rev-list --left-right --count HEAD...origin/main` を確認する。
4. 同期処理がない場合は古い手順に戻らず、GitHub 連携で照合した main の `scripts/setup-cave-session.sh` を使って復旧する。Git の取得に失敗したら同じ操作を繰り返さず、GitHub 連携から cushionA/Cave-Dungeon の main の完全な SHA を直接取得する。取得した値を `GITHUB_MAIN_SHA` に入れて下のコマンドで照合する。取得不能、不一致、または照合失敗ならその理由を伝え、古い版で作業を始めない。

   ```bash
   bash .claude/skills/cave-session-start/scripts/check-main.sh --github-main "$GITHUB_MAIN_SHA"
   ```

5. 確認した版の AGENTS.md と該当するスキルを読み直す。認証と版の確認後、新しい作業ツリーでは他の非公開アセットを先に復元する。作業開始時にプロジェクト直下で `python3 -B tools/ensure_pixel_crushers.py --download` を実行する。失敗したら原因を伝え、旧版のまま Unity を起動しない。Unity を使うときは次の手順で検査する。ProjectSettings/ProjectVersion.txt の版と実際の Editor、Unity の接続先、作業パスを確認する。別の作業ツリーの実行結果を流用しない。

   ```bash
   source scripts/unity-session.sh
   export DOTNET_ROOT=/workspace/.cave-dungeon/dotnet
   export DOTNET_CLI_HOME=/workspace/.cave-dungeon/dotnet-home
   export PATH="$DOTNET_ROOT:$PATH"
   bash scripts/setup-codex-unity.sh --check "$PWD"
   ```

既存の feature-log.db、Python 環境、非公開アセット、Unity 認証情報を保持する。非公開アセットを Git に含めない。テスト結果には実行したコミットと対象プロジェクトを記録する。
