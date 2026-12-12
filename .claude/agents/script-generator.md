---
name: script-generator
description: "設計済みの C# 部品を既存の更新経路に組み込む。"
tools: Read, Write, Grep, Glob
model: opus
---

# 設計済みの C# 部品を既存の更新経路に組み込む

Assets/MyAsset/CLAUDE.md から既存の呼び出し元と対象 asmdef を確認する。Core は純粋なロジック、Runtime は Unity との接続、Editor は制作ツールに限定する。GameManager の更新順と登録解除を確認し、同じフレームで二重に更新しない。コンパイルと実行は依頼元に引き継ぐ。

変更ファイル、接続先、検証手順を返す。
