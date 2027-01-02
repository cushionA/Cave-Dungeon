---
name: cost-report
description: Claude Code の手元の集計済みログから期間別の推定費用とトークン数を確認するときに使う。
disable-model-invocation: true
argument-hint: "month | 7d | all | YYYY-MM-DD"
---

# 利用費用を確認する

- 許可された環境の `.claude/cost-log.jsonl` を対象に `python3 -B tools/cost-report.py --period month` を実行する。期間指定、`--threshold` と `--format json` は [集計ツール](../../../tools/cost-report.py) のヘルプを確認する。
- 対象期間・件数・推定額・入力と出力・キャッシュ・閾値超過を要約する。ファイルなし、空、環境変数の代替値のみの場合は実測不明と記す。費用の見積もりと実際の請求額は分ける。
- 共有設定の Stop には登録していない。新たに収集する場合は所有者の明示許可を得る。[任意のローカル記録](../../../docs/SKILL_LIFECYCLE.md#任意のローカル記録) を参照する。会話、セッション識別子、ログを公開しない。
