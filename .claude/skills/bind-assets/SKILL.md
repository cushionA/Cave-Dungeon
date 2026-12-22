---
name: bind-assets
description: Bind placed assets to placeholder GameObjects, replacing temporary references
user-invocable: true
disable-model-invocation: true
---

# Bind Assets

差し替え待ちの素材を本番の素材に差し替え、完了を記録する。

## 素材一覧（正本）

差し替え待ちの素材は `designs/asset-manifest.json` にまとめ、リポジトリで共有する。ローカルの `feature-log.db` は、この一覧を取り込んだ作業用のコピー。

| 項目 | 内容 |
|---|---|
| `id` | 素材ID |
| `feature` | 所属機能 |
| `type` | 種類（`instruction-formats/asset-request.md` の Type 一覧。シーンの仮オブジェクトは `Model` / `UI`） |
| `description` | 説明 |
| `priority` | `high` / `medium` / `low`。初期データでは、リリースの仮素材検査で検出されるものを `high`、それ以外を `low` にした |
| `path` | 本番素材の置き場所（決まっていなければ省略） |
| `placeholder` | いま代わりに置いてある仮素材ファイル |
| `target` | 差し替え先。`file`（シーン・Prefab・アセット）、`object`（階層のパス）、`component`、`property` |
| `status` | `pending`（差し替え待ち）/ `placed`（差し替え済み） |

- `add-asset` と `bind` は、DB と一覧ファイルの両方を書き換える。書き換わった一覧ファイルはコミットする。
- 一覧ファイルに書けない値（空の説明、プロジェクトの外を指すパスなど）は、DB に書く前に拒否する。
- 旧版で登録した DB の行は、任意の項目の空文字を「なし」として扱う。それ以外で一覧に書けない行があると、`export-assets` や `bind` は素材 ID を表示して止まる。一覧ファイルにその素材の正しい項目を書き（なければ追加し）、`import-assets` で取り込む。DB の値は一覧の値で上書きされ、差し替え済みはそのまま残る。
- 一覧にある素材を取り込むと、DB 側の内容は一覧の内容で上書きされ、上書きした素材の ID を表示する。ただし、手元の進み具合は戻さない。
  - 一覧に `path` がない素材は、DB の置き場所を残す。
  - DB で `placed`（差し替え済み）の素材は、一覧が `pending` でも `placed` のまま残し、ID を表示する。一覧にも反映するには `export-assets` を実行する。差し替え済みを差し替え待ちに戻すコマンドはない。
- 項目を直すときは一覧ファイルを編集して取り込む。
- DB と一覧ファイルの書き込みは、DB の確定後に一覧ファイルの順で行う。一覧ファイルの書き込みに失敗したときは、原因を取り除き、`import-assets` より先に `export-assets` を実行する。
- DB にだけある素材（一覧ファイルの導入前に登録したもの）は `export-assets` で一覧に加える。一覧にだけある素材は消えない。

## Unity から差し替える（#323）

1. 差し替える前に未保存の変更を保存し、対象のシーンや Prefab を閉じる。
2. Unity の **Game → 制作 → 仮素材の差し替え** を開く。一覧は `designs/asset-manifest.json` の `pending` の行。ID、機能名、説明や参照先で検索できる。「配置済みのみ」は本番の `path` にファイルがある行に絞る。
3. 1 行を選び、表示された本番素材と差し替え先の階層・型・欄を確認する。`path` が空のときは「本番素材」へ Project から割り当てる。ファイル内で型が一致する素材が複数あると自動では選べない。
4. **この欄に差し替えて保存・検査** を押す。Unity が保存済みの参照を再読込し、成功した 1 件だけの `path` と `status` を正本に反映する。既存の参照がない欄に入れる場合は、階層末尾が `[PLACEHOLDER]` で始まる対象を使う。差し替え後にその名前から目印が外れる。仮ファイルを参照する欄では、ほかの参照がないことを確認し、旧ファイルは GUID を維持して同じフォルダの `Retired_` で始まる名前に退避する。別途登録されたキャラクター本体などの目印はその行の作業まで残る。
5. ローカル DB に正本を取り込み、ビルド前検査と同じ `tools/check_build_placeholders.py --mode release` の結果を表示する。未配置の行と、リリース対象に残る仮素材は別々に確認する。「リリース検査」だけでも再検査できる。Python 3 が必要。DB の取り込みに失敗した場合は下記手順 1、検査に失敗した場合は手順 4 を実行する。
6. 見た目とプレイ時の挙動を確認し、差し替え先・退避したファイル・`.meta`・本番素材・一覧を一緒にコミットする。自動処理は Unity の Undo 対象外。戻すときもこの一式をそろえる。

自動処理はシーン、Prefab、`.asset`、`.controller` の指定されたオブジェクト参照 1 つに限る。配列は元の仮素材が一致する 1 箇所、または `Array.data[0]` など明示した欄を使う。別の行やファイルから参照される仮素材、Addressables に登録された仮素材、モデルの階層全体の移植、差し替え先のない素材は次の手順で扱う。目印だけを消して未確認の素材が検査を通らないようにする。

## 手動の手順

1. **一覧を取り込む**（新しい環境、または一覧ファイルを更新したあと）

   ```bash
   python tools/feature-db.py init
   python tools/feature-db.py import-assets --file designs/asset-manifest.json --create-missing-features
   ```

2. **差し替え待ちを確認する**: `python tools/feature-db.py assets --status pending` で、置き場所とファイルの有無、仮素材、差し替え先（`Target` と `In`）を見る。

3. **差し替える**
   - 仮素材ファイル（`placeholder` がある素材）は、次のどちらかで差し替える。
     - 同じ種類のファイルなら、仮素材の中身を本番素材に置き換え、Unity 上でファイル名から `PLACEHOLDER_` を外す。`.meta` ごと名前を変えれば GUID が変わらず、参照元はそのまま本番素材を指す。
     - 種類が変わる場合（`.anim` を FBX のクリップにするなど）は、本番素材を `path` に置き、`target` とほかの参照元の参照を付け替える。説明の「ほか N 箇所」が付け替える参照元の数。
   - シーンの仮オブジェクト（`[PLACEHOLDER]` で始まるオブジェクト）は、本番の見た目に差し替え、名前から `[PLACEHOLDER]` を外す。
   - 差し替え先の欄が空の旧データは、元の配置指示を確認する。Unity 参照を持たない独立素材は、配置指示とファイルの一致を確認する。

4. **確認する**: シーンまたは Prefab を保存し、参照が本番素材を指していることを確かめる。`high` の素材は `bash .claude/hooks/pre-build-validate.sh --release` で検出されなくなったことも確かめる。

5. **完了を記録する**: 確認できた素材ごとに `python tools/feature-db.py bind <asset_id>` を実行する。一覧ファイルの `status` も `placed` になる。ファイルを置いただけで差し替えを確認していない素材は `pending` のまま残す。

6. **一覧ファイルをコミットする**: `designs/asset-manifest.json` を、差し替えたアセットと同じコミットに含める。

7. **結果をまとめる**

```
=== Asset Binding Results ===

BOUND:
- ph-expedition-title-theme-ogg → Main Camera.AudioSource.m_audioClip ✓
- ph-expedition-knight3d-idle-anim → Idle.AnimatorState.m_Motion ✓

STILL PENDING:
- ph-expedition-cave-ambience-ogg — 本番素材が未配置

Summary: 2 bound, 1 still pending
```

## 新しい仮素材を作ったとき

`add-asset` で登録し、一覧ファイルをコミットする。仮素材ファイルは `--placeholder`、差し替え先のシーンや Prefab は `--target-file` で渡す。

`python tools/feature-db.py check-asset-manifest` は、`Assets/` の下で名前が `PLACEHOLDER_` で始まるファイルと、シーン・Prefab の中で名前が `[PLACEHOLDER]` で始まるオブジェクトを探し、一覧にないものを報告する。シーンの仮オブジェクトは、`target` の `file` と、`object`（階層のパス）の末尾の名前で照合する。差し替え待ちのまま仮素材がなくなった素材も報告する。PR の CI で実行され、報告があると失敗する。

```bash
python tools/feature-db.py add-asset <id> <機能名> <種類> "<説明>" --priority <high|medium|low> \
    --placeholder Assets/.../PLACEHOLDER_<名前>.<拡張子> \
    --target "<オブジェクトの階層>" "<コンポーネント>" "<欄>" --target-file Assets/Scenes/<シーン>.unity
```

## 注意
- バックアップ推奨: 差し替え前にシーンを保存し、コミットしておく
- 公式 unity-pipeline で参照元を照合し、指定された割当だけを変更する
- 手動の場合はC#エディタスクリプトを生成して実行
