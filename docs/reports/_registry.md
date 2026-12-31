# Reports Registry

**目的**: SisterGame プロジェクトで生成される各種レポート・引き継ぎノートの索引。
セッション境界を超える知識転送を `pipeline-state.json`（進行状態）+ `docs/compound/`（学習）と並ぶ**第三の柱**として外在化する。

**運用ルール**:
- 新規レポートを作成したら、本ファイルの該当カテゴリの**最上部**に 1 行追加（最新が上）
- レポートファイル名は `YYYY-MM-DD_<slug>.md` 形式
- 6 ヶ月経過したエントリは `_archive/` 配下にアーカイブ（`docs/ARCHIVED_TASKS.md` と同様の運用）

**アクセス手段**:
- セッション開始時: `/registry-check` で本 registry と直近 3 件の handoff を一覧
- セッション終了時: `/handoff-note` で `handoffs/` に新規 entry を生成
- 過去セッション再開時: `/resume-handoff` で前回 handoff note を読み込み state 復元

---

## カテゴリ一覧

| カテゴリ | 用途 | 詳細 |
|---------|------|------|
| [`analysis/`](analysis/README.md) | データ・コード・運用の分析レポート（cost、テストカバレッジ、依存性等） | 分析レポート |
| [`arch/`](arch/README.md) | アーキテクチャ調査・設計検討メモ（`Architect/` への昇格候補） | アーキ調査 |
| [`bugs/`](bugs/README.md) | バグ調査の記録（FUTURE_TASKS.md 登録前段階の調査メモ） | バグ調査 |
| [`experiments/`](experiments/README.md) | 試験的実装・実験結果（採用前の検証） | 実験 |
| [`handoffs/`](handoffs/README.md) | **セッション間引き継ぎノート**（Phase 17 で自動化） | 引き継ぎ |
| [`migrations/`](migrations/README.md) | データ・コード・ツールの移行作業ログ | 移行 |
| [`postmortems/`](postmortems/README.md) | インシデント・障害の事後検証 | 事後検証 |
| [`research/`](research/README.md) | 技術リサーチ（外部ライブラリ、論文、市場調査） | 技術調査 |
| [`reviews/`](reviews/README.md) | PR レビュー結果・コードレビュー記録（自動生成 + 手動） | レビュー |
| [`specs/`](specs/README.md) | 仕様書（`designs/` で扱わない短期スパン仕様） | 仕様 |
| [`surveys/`](surveys/README.md) | ユーザー調査・アンケート結果 | 調査 |

---

## 索引（最新順）

### handoffs/

<!-- 新規 handoff note を作成したら、ここに `- [YYYY-MM-DD タイトル](handoffs/YYYY-MM-DD_slug.md)` を最上部追加 -->

- [2026-12-08 仮素材検査・セキュリティ検査・文書の実態合わせ（PR #353・#359・#360）](handoffs/2026-12-08_issues-pr353-360.md) — resolved / branch: main
- [2026-12-06 影響範囲の小さいイシュー5件（PR #302）をUnityで検証する](handoffs/2026-12-06_low-impact-issues-pr302.md) — resolved / [検証結果](https://github.com/cushionA/Cave-Dungeon/pull/302)
- [2026-12-05 2D AI経路の撤去（#271のAI部分）とフェーズ3着手前の整理](handoffs/2026-12-05_ai-2d-path-removal.md) — needs-review / branch: feature/AI2D経路撤去
- [2026-12-05 3D AIの空間表・射線変更とフェーズ3の観測計測](handoffs/2026-12-05_ai-dataflow-3d-phase1.md) — in-progress / branch: feature/AIデータフロー整理
- [2026-11-24 マルチロック魔術と攻撃予告の実装ハンズオン](handoffs/2026-11-24_multilock-and-attack-warnings.md) — in-progress / branch: codex/ai-terrain-decision-dataflow
- [2026-04-25 Wave 2-4 全 PR マージとブロッカー対応](handoffs/2026-04-25_session-end-blockers-resolved.md) — resolved / branch: main
- [2026-04-25 Wave 5 (高度パターン) 6 PR 完成](handoffs/2026-04-25_wave5-6phases-complete.md) — in-progress / branch: feature/wave5-handoff-2026-04-25
- [2026-04-25 Wave 4 完了 / 最終 handoff](handoffs/2026-04-25_wave4-complete-final.md) — resolved / branch: feature/wave4-phase12-adversarial-review
- [2026-04-25 Wave 3 完了 / Wave 4 着手前](handoffs/2026-04-25_wave3-complete-wave4-start.md) — in-progress / branch: main
- [2026-04-25 Wave 2 Phase 17 implementation](handoffs/2026-04-25_wave2-phase17-handoff.md) — in-progress / branch: feature/wave2-phase17-handoff

### analysis/

- [2026-12-08 引き継ぎノート運用の効果記録](analysis/2026-12-08_handoff-registry-effect.md) — #344 P17-T9
- [2026-04-25 ccusage 評価メモ](analysis/2026-04-25_ccusage-evaluation.md) — Phase 15 P15-T4

### arch/

- *エントリなし*

### bugs/

- *エントリなし*

### experiments/

- [2026-12-30 3D遠征の仕様と動作確認](experiments/2026-12-30_3d-spec-verification.md)

- [2026-12-27 遠征の操作と武器魔法の試遊](experiments/2026-12-27_expedition-combat.md)

- [2026-12-26 3D遠征の試遊　移動と同時押し、全機能の確認](experiments/2026-12-26_3d-playtest.md)
- [2026-12-24 東橋の試遊記録 08　背後への反転と溜め中の回避](experiments/2026-12-24_expedition-reversal.md)
- [2026-12-24 東橋の試遊記録 07　左スティックの向き直しと追尾弾の発射](experiments/2026-12-24_expedition-aim.md)
- [2026-12-24 東橋の試遊記録 06　シスターのMP、射線と反撃、弱攻撃からの回避](experiments/2026-12-24_expedition-tempo.md)
- [2026-12-24 東橋の試遊記録 05　弱初段の踏み込み、隊長の追尾弾、折り返し](experiments/2026-12-24_expedition-step.md)
- [2026-12-24 東橋の試遊記録 04　走って詰めた最初の一振りと弾の回避](experiments/2026-12-24_expedition-approach.md)
- [2026-12-24 東橋の試遊記録　剣の初撃とダッシュ時の間合い](experiments/2026-12-24_expedition-melee-reach.md)
- [2026-12-19 遠征のUnity動作確認10件](experiments/2026-12-19_unity-acceptance.md)
- [2026-12-05 3D戦闘の固定更新と衝突設定の計測](experiments/2026-12-05_3d-combat-tick-profile.md)
- [2026-12-05 遠征シーンと生成素材のAddressables構成](experiments/2026-12-05_expedition-addressables-layout.md)
- [2026-12-03 Skill & Attack Indicators と遠征の地面予告](experiments/2026-12-03_skill-attack-indicators.md)
- [2026-11-25 3D遠征モックの確認範囲](experiments/2026-11-25_expedition-mock-3d.md)
- [2026-11-24 戦闘中に装置を使うAIの実験](experiments/2026-11-24_ai-terrain-gimmicks.md)

### migrations/

- [2026-12-06 旧2D実行経路の撤去](migrations/2026-12-06_remove-2d-runtime.md) — #271

### postmortems/

- *エントリなし*

### research/

- [2026-04-25 外部 skill 輸入評価](research/2026-04-25_external-skills-evaluation.md) — Phase 22 P22-T5〜T7、結論: 全候補見送り
- [2026-04-25 claude-mcp CLI 調査](research/2026-04-25_claude-mcp-cli.md) — Phase 22 P22-T1、結論: UniCli backend で代替済
- [2026-04-25 Claude Code /cost hook 仕様](research/2026-04-25_claude-code-cost-hook.md) — Phase 15 P15-T2 拡張、transcript_path 解析方式

### reviews/

- [2026-12-31 ゲームシステム全体レビュー（実装一覧・品質・シナジー・欠陥・考慮漏れ＋2D原典突き合わせ）](reviews/2026-12-31_local_game-system-review.md) — 対象 `4f4946d`（原典 `fb6b8685` / 2D末期 `5dc9fc85` 照合含む）。近接単体命中・6秒無限JG＆自傷アーマー逆転バグ・72区画号令断絶・シスター回復不可・ボスフェーズ不変・2D原典からの取り込み方針を整理
- [2026-12-30 PR #637 Unity 6.7 移行修正とキャラクター SoA](reviews/2026-12-30_pr637_parallel.md) — 生成器の破棄処理、テストの Burst 参照、検証記録
- [2026-12-27 PR #482 遠征デモのレビュー](reviews/2026-12-27_pr482_parallel.md) — 予備MPの端数、フォントの同梱、剣と盾のガード、2D物理の依存検査
- [2026-12-26 PR #455 持ち方と装備のレビュー](reviews/2026-12-26_pr455_parallel.md) — 旧盾の補正で現在HPが減る条件と回帰テスト

### specs/

- [2026-04-25 settings.json コスト最適化変更案](specs/2026-04-25_settings-cost-optimization.md) — Phase 15 P15-T5/T6、コスト測定 1 週間後に反映
- [2026-04-25 TDD-Guard 導入手順書](specs/2026-04-25_tdd-guard-installation.md) — Phase 6、ユーザー導入意思確定済

### surveys/

- *エントリなし*

---

## 関連ドキュメント

- [`designs/pipeline-state.json`](../../designs/pipeline-state.json) — パイプライン進行状態（外在化の柱 1）
- [`docs/compound/`](../compound/README.md) — Compound Engineering 学習エントリ（外在化の柱 2）
- 本 registry — レポート索引（外在化の柱 3、Phase 17 で導入）
- [`docs/FUTURE_TASKS.md`](../FUTURE_TASKS.md) — 将来タスク管理
- [`docs/WAVE_PLAN.md`](../WAVE_PLAN.md) — Wave/Phase 計画 source of truth
