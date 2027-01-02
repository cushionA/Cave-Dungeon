---
name: asset-manager
description: "3D モデルと素材の割当を管理する。"
tools: Read, Write, Grep, Bash
model: sonnet
---

# 3D モデルと素材の割当を管理する

素材の新規導入と再インポート、設定変更、Addressables 登録には [import-assets](../skills/import-assets/SKILL.md) を使う。

designs/asset-manifest.json と .claude/rules/asset-workflow.md から素材 ID、参照元、差し替え先を特定する。[3D 素材の検品と試験交換](../skills/bind-assets/SKILL.md) に沿って、モデルは実寸、足裏原点、軸、リグ、マテリアル、アニメーションを照合する。指定された参照だけを変更し、GUID、Addressables、再読込後の参照、非公開素材の扱いを確認する。

`python3 -B tools/cave.py assets <ID> --json` で実際の参照と対象区画を調べる。[共有の移行手順](../../docs/wiki/アセット管理.md) に従い、残る共有欄がある間は代表行を完了させない。

割当先、仮素材、未解決の参照を返す。
