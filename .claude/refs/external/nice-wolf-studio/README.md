# Nice-Wolf-Studio/unity-claude-skills 取り込み記録

## ソース

- **Repo**: https://github.com/Nice-Wolf-Studio/unity-claude-skills
- **License**: MIT (Copyright (c) 2026 Nice-Wolf-Studio)
- **取り込み Commit SHA**: `b954dccac894c53b5fea96c9a9e9150222791ec2`
- **取り込み日**: 2026-04-25
- **元 skill 数**: 35 (Core 2 / Domain 18 / Correctness 5 / Architecture 5 / Domain Translation 5)
- **取り込み形態**: ABCD 4 Tier 配分（cherry-pick）

## 適用範囲

Unity 6.3 向けの資料を 2026-04-25 に取り込んだ記録。採用箇所は [帰属表記](../../../rules/_attribution.md)、ライセンスは [MIT](LICENSE) を参照。6.7 以降は [公式 CLI](../../../rules/unity-hooks.md) で取得した対象版の資料、解決済みパッケージとプロジェクトの実装を先に確認する。他のスキル名は当時の出典で、導入は不要。

2027-01-01 に [入力](unity-input-correctness/README.md) と [非同期](unity-async-patterns/README.md) を補足資料へ移した。必要な場合にだけ読む。6.3 のサンプルの API や設定を直接適用しない。

## 初回の選定について

採用・除外した項目の当時の判断は [帰属表記](../../../rules/_attribution.md) に残している。描画、物理、カメラ、音量管理の現行構成は対象シーンとプロジェクト設定で確認する。

## 上流の変更を取り込む場合

上流のコミットとライセンスを確認し、プロジェクトで再現した問題と検査方法に関係する部分に絞る。Unity 公式スキルと既存規約との重複、新たな依存を調べ、必要な場合だけ出典とともに参考資料を更新する。

## License

このディレクトリ配下のファイルは Nice-Wolf-Studio/unity-claude-skills（MIT License）由来。
LICENSE 全文は同ディレクトリの `LICENSE` を参照。
A 抽出 / D リライトを含むすべての利用に対しても、`.claude/rules/_attribution.md` で copyright notice を保持している。
