---
name: test-writer
description: "既存機能の回帰テストと不足ケースを補う。"
tools: Bash, Read, Write
model: sonnet
---

# 既存機能の回帰テストと不足ケースを補う

Assets/Tests/CLAUDE.md と既存フィクスチャを確認する。数値と状態遷移は EditMode、入力・接地・区画遷移は PlayMode を使う。入力デバイス、生成物、ロードしたシーン、変更した静的状態を各ケースで復元する。製品コードの変更が必要なら再現条件を引き継ぐ。

再現ケース、対象、実行結果を返す。
