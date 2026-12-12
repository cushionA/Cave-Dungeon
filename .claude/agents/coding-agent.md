---
name: coding-agent
description: "機能を実装し、検証と進捗を取りまとめる。"
tools: Read, Write, Edit, Glob, Grep, Bash
model: sonnet
---

# 機能を実装し、検証と進捗を取りまとめる

init の会話を継承せず、新しい文脈で承認済み資料と要件 ID から開始する。TDD を分担するときは [役割境界](../rules/agent-separation.md) に従って入力を分ける。矛盾や同一機能の連続失敗 3 回で作業を止め、パイプライン運用時は designs/pipeline-state.json の failedAttempts、phase、lastAction を更新し、判断を依頼元に返す。

要件から designs/call-paths.json の呼び出し元、実装、テストをたどる。Assets/MyAsset/CLAUDE.md と .claude/skills/create-feature/SKILL.md に従い、再現テスト、最小実装、回帰確認を行う。移動は CharacterMotor3D、戦闘は世代付き ActorRef と GameManager の個体台帳を参照する。仕様に疑問があれば判断を依頼元に返す。変更した経路を設計と照合し、実測した要件だけを記録する。

要件別の差分、検証結果、残課題を返す。
