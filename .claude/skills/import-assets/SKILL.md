---
name: import-assets
description: 素材の新規導入、再インポート、Import Settings の監査・適用、Addressables の新規登録とビルド後の検品に使う。
---

# 素材を受け入れる

利用条件・提供元・用途・変更してよい範囲と、実行版、対象プラットフォーム、読み込みと解放の担当を確認する。第三者製パッケージの中身や非公開素材、取り込み元のファイル、計測ログを公開用の差分に混ぜない。元データと既存の .meta を保持する。既存の変更があれば先に退避先を確認する。

## 1. 作業先と素材を確認する

[開始手順](../cave-session-start/SKILL.md) の後、対象プロジェクトのルートで [公式 CLI と Pipeline](../../rules/unity-hooks.md) を使う。Editor が閉じていればこのプロジェクトを開く。未保存シーン、Prefab 編集、別の試験、別作業ツリーとの取り違えを解消する。

```bash
source scripts/unity-session.sh
unity status --project-path "$PWD" --until-ready
unity command console status
unity command --query import
unity command --query cave
python3 -B tools/cave.py inventory --json
```

新規の場合だけ、未使用のパスを選び、`unity command asset import --source "$source" --path "$path" --dry-run true` で確認後に `--dry-run true` を外す。既存の素材や .meta は上書きしない。納品元の GUID を保つ必要がある場合は対応する .meta を組にして衝突を先に調べる。プロジェクトの管理対象は MyAsset/Data と MyAsset/UI。外部アセット庫は版と権利を確認し、参照元で設定を管理する。

## 2. 設定と差分を読む

以下は既存の静的装備で試せる。未追跡の新規ファイルはステージ前に `intent=new`。素材か .meta のどちらかが追跡済みなら `existing`。Git が必要。1件ずつ処理する。

```bash
path=Assets/MyAsset/Data/FieldRoute/EngineerHi3D/Model/EngineerPackFit.fbx
usage=equipment
intent=existing
unity command cave inspect --path "$path"
unity command asset get_import_settings --asset "$path"
unity command cave import_plan --project "$PWD" --path "$path" --usage "$usage" --intent "$intent" --format json
```

[設定の正本](../../../Assets/MyAsset/Editor/ImportProfiles.cs) と [用途・例外と実測](../../../designs/systems/AssetImport.md) を照合する。FBX は `character` / `equipment` / `terrain` / `animation`、画像は `color` / `normal` / `data` / `ui`、音声は `se` / `bgm` / `ambience`、描画は `material` / `prefab`。用途が不明なら保留し、色・データの使い方やメッシュの読み取り元を調べる。対象のプラットフォーム別設定は公式コマンドの `--platform` でも確認する。

`changes`、`exception`、`identities`、`dependencies`、`address` を読む。既存素材は変更が承認された欄だけを適用する。個別調整を保つときは予定を適用せず、GUID・用途・理由・差分を正本の例外とテストに追加する。予定に不要な変更があれば止める。空の予定は書き込み不要。

```bash
# revision には確認した予定に表示された値を入れる
unity command cave apply_import --project "$PWD" --path "$path" --usage "$usage" --intent "$intent" --revision "$revision" --confirm true
unity command cave import_plan --project "$PWD" --path "$path" --usage "$usage" --intent "$intent" --format json
git diff -- "$path" "$path.meta"
```

再読込後の差分が空で、再実行しても不要な差分が生じないことを確認する。競合時は再取得し、古い承認を引き継がない。設定の復元に失敗した場合は表示された Library/CaveImports 内の控えと現在の .meta を別々に保全し、該当ファイルだけを戻して再インポートする。

## 3. 本体と表示を照合する

[骨格](../../../docs/wiki/骨格の移行.md)・[クリップ](../../../docs/wiki/クリップの移行.md)・[召喚用の表示と試験交換](../../../docs/wiki/素材交換のリハーサル.md) に従う。実際の描画で実寸、前方、足元、色・法線、動作と装備の追従、射出点、当たり判定を照合する。表示専用モデルの判定は利用側の本体で確認する。MotionDefinition の時間とイベント、Root Motion、移動の担当を変えない。

## 4. 直接ロードする場合だけ登録する

[取得経路と現行グループ](../../../docs/wiki/アセット管理.md#3d遠征で使うローカル素材) を読む。親と同じ期間だけ必要な素材は依存先として扱う。次の例は既存登録なので `keep` になる。ラベルは既存名をカンマ区切りで渡す。不要なら省略する。

```bash
icon=Assets/MyAsset/UI/ExpeditionMenuArt/Items.png
unity command cave address_plan --project "$PWD" --path "$icon" --group Shared_UI --address "$icon" --owner 'Inventory UI' --format json
```

グループ、プロファイル、パッキング、ラベル、読み込み・解放の担当を確認する。承認された `add` の場合だけ同じ引数で `address_plan` を `apply_address` に替え、登録予定の `--revision "$revision" --confirm true` を加える。登録後は `keep` を再確認する。失敗時はグループを復元する。復元に失敗したら控えと現在のファイルを保全し、エラーの対象だけを戻す。既存アドレスの交換には [promote](../../../docs/wiki/登録素材の交換.md) を使う。

## 5. ビルドと引き継ぎ

変更前後で同じ Editor、対象、プロファイル、ビルダーを使う。保存済みの作業ツリーで実行し、ローカルのカタログ・バンドル・レポートが更新される。配布中の出力先を使わない。

```bash
unity command script run --file tools/ImportBuildCheck.cs --entry ImportBuildCheck.Build --timeout 1200
unity command script run --file tools/ImportBuildCheck.cs --entry ImportBuildCheck.Analyze --timeout 800
python3 -B tools/cave.py check
unity command console status
```

[Build Layout の比較方法](../../../designs/systems/AssetImport.md) で重複、巨大なバンドル、不要な依存を調べる。Analyze で一括修正しない。現在の Play Mode Script を記録し、Use Existing Build で `AuthoredAddressables_` を PlayMode 実行する。区画の再入場、所有者破棄、戦闘プレハブの先読みと解放を確認し、元の設定に戻す。変更前後のメモリ・ロード条件、未確認の対象、復旧先を記録する。[bind-assets](../bind-assets/SKILL.md) に ID、GUID、local ID と検査結果を渡す。台帳同期の `feature-db.py import-assets` はこの手順とは別に行う。
