---
name: compound-learn
description: Claude Code で再利用したい知見を記録するとき、選んだ下書きを確認・整理し、人の確認を経て共有する。
disable-model-invocation: true
argument-hint: "下書き名（任意）"
---

# 再現できる知見を残す

1. [既存の知見](../../../docs/compound/README.md) と照合し、再現条件、原因と対策、反例を短くまとめる。下書きがなくても [テンプレート](../../../docs/compound/_template.md) から作れる。
2. 共有設定では会話を収集しない。指定された手元の会話を処理する許可があるときだけ `python3 -B tools/compound-extract.py --transcript "$TRANSCRIPT"` を使う。`docs/compound/_drafts/` 内の指定候補か、未指定ならファイル名の一覧から読む対象を選ぶ。抽出条件未達ならその旨を伝える。
3. 既存項目と重なるものを統合し、機密、個人名、会話の原文、ローカルパスを省く。人が選んだ項目だけを `docs/compound/YYYY-MM-DD_<slug>.md` に要約し、同名ファイルや未採用の下書きを保護する。
4. [昇格基準](../../rules/compound-promotion.md) に照らし、対象規約・設計書・Issue 候補と根拠を示す。下書きの整理、コミットや投稿は明示依頼時のみ。
