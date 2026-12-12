---
name: drawio
description: "draw.io 用の図を編集可能なローカルファイルとして作成する。"
disable-model-invocation: true
argument-hint: "[diagram-type] [description]"
---

# draw.io ダイアグラム生成

図の用途、構成要素、関係を特定する。指定がなければ編集可能な .drawio 形式で作る。Mermaid と CSV はインポート用ソースとして指定があるときに使う。

## 引数

```
$0 = 図の種別（省略可）: architecture / flowchart / sequence / er / network / state / class / mindmap / org / gantt
$1+ = 図の説明（自然言語）
```

例: `/drawio architecture AWS上のサーバーレスAPIシステム`、`/drawio flowchart ユーザー登録フロー`

---

### 図の種別ごとの推奨方式

| 図の種別 | 第1推奨 | 第2推奨 |
|---------|---------|---------|
| AWSアーキテクチャ | xml | — |
| フローチャート | mermaid | xml |
| シーケンス図 | mermaid | — |
| ER図 | mermaid | xml |
| ステート図 | mermaid | xml |
| クラス図 | mermaid | xml |
| 組織図 | csv | xml |
| ネットワーク図 | xml | csv |
| マインドマップ | mermaid | — |
| データ駆動の図（20+ノード） | csv | — |
| ガントチャート | mermaid | — |
| パイプライン図 | mermaid | xml |

---

## 作成と確認

1. 下表の資料からテンプレートを選び、指定の出力先に UTF-8 で保存する。既存の図を無断で上書きしない。
2. .drawio は XML として解析し、セル ID の重複や接続先の欠落を確認する。Mermaid は .mmd、CSV は .csv として保存する。
3. 利用可能ならローカルの draw.io でレイアウトを確認する。出力先と確認範囲を報告する。

## デザイン原則（全方式共通）

1. **標準記法を使う**: 広く認知されたアイコン・記号を使用
2. **全要素にラベルを付ける**: アイコン、グループ、コネクタすべてに明確なラベル
3. **一貫性を維持**: 色・サイズ・線の太さ・矢印の形状を統一
4. **正確性を優先**: 見た目のために正確さを犠牲にしない
5. **凡例を提供する**: 独自の表記ルールは必ず説明
6. **1枚に詰め込まない**: 複雑な図は段階的に分割
7. **コネクタ種別で意味を区別**: 実線=同期、破線=非同期、太線=メインフロー

---

## 参照ドキュメント

詳細は `references/` フォルダ内のファイルを参照。

| ファイル | 内容 |
|---------|------|
| [references/formats.md](references/formats.md) | 対応形式（Mermaid構文、CSV構文、XML必須ルール） |
| [references/xml-templates.md](references/xml-templates.md) | XML テンプレート集（図形・矢印・グループ） |
| [references/aws-icons.md](references/aws-icons.md) | AWS アイコンカタログ（80+ サービス） |
| [references/layout-guidelines.md](references/layout-guidelines.md) | レイアウトパターン・配色パレット |
| [scripts/find_drawio_icon.py](scripts/find_drawio_icon.py) | AWSアイコン検索スクリプト |

**重要**: 参照ファイルを丸ごと読み込まず、必要な部分のみ参照すること。
AWSアイコンは `find_drawio_icon.py` で必要なもののみ取得する。
