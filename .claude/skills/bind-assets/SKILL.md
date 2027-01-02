---
name: bind-assets
description: 仮素材の参照を調べ、3Dモデル・骨格・クリップを検品し、試験交換、復元と承認済みの差し替えを行う。
user-invocable: true
disable-model-invocation: true
---

# Bind Assets

差し替え待ちの素材を本番の素材に差し替え、完了を記録する。

## 3D 素材を試す

1. 素材の利用条件、元ファイルと .meta、モデルの単位と向きを確認。Hi3D を使う場合は利用可能な環境で `hi3d_3d_artist` に委任する。使えないときは提供済みモデルや既存 Prefab で進め、候補がなければ必要な寸法・アンカーと未確認点を返す。新規の持ち込みと登録は [#691](https://github.com/cushionA/Cave-Dungeon/issues/691) の対応状況を確認。`python3 -B tools/feature-db.py import-assets` は台帳の同期専用。
2. `python3 -B tools/cave.py assets <ID> --json` と `python3 -B tools/cave.py combat --json` で使用先、同時交換、アドレス、クリップを確認。対象 Editor の `unity command --query cave` で利用可能な操作と引数を確認し、`inspect` と `compare` で GUID、localId（桁を保持）、スケール、足下、武器と射出点を照合する。
3. 動く骨格は [rig と Avatar・Controller](../../../docs/wiki/骨格の移行.md)、モーションは [clip と再生確認](../../../docs/wiki/クリップの移行.md) へ。外見だけなら [visual → create_visual → render_visual](../../../docs/wiki/素材交換のリハーサル.md) で未使用の候補パスに組み立てる。本体の判定・Animator・アンカーを守り、正面・側面・足の接地を見比べる。静止姿勢から関節の追従は判断できない。
4. Editor を閉じ、`python3 -B tools/cave.py rehearse --swap <ID> <候補パス>` で差分とテストを計画。退避後に同じ指定へ `--run` を足し、結果と復元、元ファイル・.meta・台帳の一致を確認する。復元が残ったら追加交換を止め、出力された復旧手順に従う。
5. 既存の登録を引き継ぐときは [promote の予定と復元](../../../docs/wiki/登録素材の交換.md) を確認。承認前には適用しない。個別欄の差し替えには以下の手順を使う。

影響する試験だけを調べるときは [run-tests](../run-tests/SKILL.md) で素材IDまたは変更前後のコミットから回帰候補を確認する。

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
| `binding` | 画面で保存・再読込した本番参照の識別情報。項目と旧形式の扱いは [差し替え設計](../../../designs/systems/AssetBinding.md#変更予定と保存後の照合) を参照 |

- `add-asset` と `bind` は、DB と一覧ファイルの両方を書き換える。書き換わった一覧ファイルはコミットする。
- 一覧ファイルに書けない値（空の説明、プロジェクトの外を指すパスなど）は、DB に書く前に拒否する。
- 旧版で登録した DB の行は、任意の項目の空文字を「なし」として扱う。それ以外で一覧に書けない行があると、`export-assets` や `bind` は素材 ID を表示して止まる。一覧ファイルにその素材の正しい項目を書き（なければ追加し）、`import-assets` で取り込む。DB の値は一覧の値で上書きされ、差し替え済みはそのまま残る。
- 一覧にある素材を取り込むと、DB 側の内容は一覧の内容で上書きされ、上書きした素材の ID を表示する。ただし、手元の進み具合は戻さない。
  - 一覧に `path` がない素材は、DB の置き場所を残す。
  - DB で `placed`（差し替え済み）の素材は、一覧が `pending` でも `placed` のまま残し、ID を表示する。一覧にも反映するには `export-assets` を実行する。Gitで意図的に差し戻した場合だけ、後述の `resync-asset` を使う。
- 項目を直すときは一覧ファイルを編集して取り込む。
- DB と一覧ファイルの書き込みは、DB の確定後に一覧ファイルの順で行う。一覧ファイルの書き込みに失敗したときは、原因を取り除き、`import-assets` より先に `export-assets` を実行する。
- DB にだけある素材（一覧ファイルの導入前に登録したもの）は `export-assets` で一覧に加える。一覧にだけある素材は消えない。

## 共有素材とエージェント操作

`python3 -B tools/cave.py assets <ID> --json` から参照行、連動する台帳 ID、アドレスを調べる。同じ素材の複数欄は [確認したグループの交換と復元](../../../docs/wiki/アセット管理.md#共有素材をまとめて交換する) を使う。保存後は [回帰候補](../../../docs/wiki/アセット管理.md#素材交換後の回帰テスト) と未処理の参照を確認する。一欄ずつ進めるときは [追加の欄と代表欄の手順](../../../docs/wiki/アセット管理.md#共有素材を一欄ずつ交換する) に従う。Pipeline の `preview --key` でも、代表欄と交換元の GUID と local ID が両方一致することを確認する。同じファイルの別クリップは個別の対象として扱う。追加の欄だけ交換したときは元 ID を `bind` しない。追加行の DB 再同期は `resync-asset <追加ID> --insert-only` を使い、同名の別記録があれば先に内容を照合する。Git で追加を取り消した場合も同ページの `--remove-reverted-ref` を参照する。モデルは [比較操作](../../../docs/wiki/アセット管理.md#モデルの寸法と接続点) を先に行う。

## Unity から差し替える（#323）

1. 差し替える前に未保存の変更を保存し、対象のシーンや Prefab を閉じる。
2. Unity の **Game → 制作 → 仮素材の差し替え** を開く。一覧は `designs/asset-manifest.json` の `pending` の行。ID、機能名、説明や参照先で検索できる。「配置済みのみ」は本番の `path` にファイルがある行に絞る。
3. [用途別の設定](../../rules/asset-workflow.md#3d素材の基準) を確認し、行を選ぶ。`path` 未指定の場合や複数Clip・Spriteを含む場合は Project で素材を展開し、目的の子を「本番素材・サブアセット」に指定する。
4. **変更予定を確認** で表示されるファイル、対象、型、欄、配列添字、旧参照と新参照の GUID・local ID、退避先や改名を確認する。停止したときは下記の手動手順を使う。選択や対象を変更したら予定を作り直す。
5. **この欄に差し替えて保存・検査** で1件を保存する。再読込で参照を確認してから共有一覧を確定する。目印のない旧ファイルや共有する仮素材は自動で退避しない。階層の改名では一覧の子も更新する。
6. 結果欄の対象IDごとのDB同期とリリース検査を別々に確認する。DBだけの失敗なら再交換せず次節に従う。検査のやり直しは「リリース検査」。見た目とプレイ時の挙動も調べ、差し替え先、退避したファイル、変更した素材と `.meta`、共有一覧を一緒にコミットする。

Addressables への直接登録を全配置で引き継ぐ場合は、[試験交換](../../../docs/wiki/素材交換のリハーサル.md) と [登録素材の交換](../../../docs/wiki/登録素材の交換.md) で対応形式を確認する。`rehearse` と `promote` は予定を出す。`--run` は一時交換と検証後に復元し、`--apply` は確認した復旧番号で保存する。

この画面の自動処理はシーン、Prefab、`.asset`、`.controller` の確認済みの直接オブジェクト参照に限る。配列は元の仮素材が一致する 1 箇所、または `Array.data[0]` など明示した欄を使う。追加の欄を使っても別の行やファイルから参照が残る仮素材、Addressables に登録された仮素材、モデルの階層全体の移植、差し替え先のない素材は次の手順で扱う。目印だけを消して未確認の素材が検査を通らないようにする。

## 再差し替えと差し戻し

- 本番AからBへ替えるときはツールバーの「再差し替え」で `placed` を選び、Bを指定して変更予定を確認する。現在の欄がAを指していることを確認し、保存・検査する。Aは退避しない。BからAへ新たに交換する場合も同じ操作。
- Gitで戻す場合、まず未保存の変更を保護し、結果欄と `git diff --name-status` で対象一式を照合する。A→Bの変更を取り消すなら参照元と素材・`.meta`・一覧をAの版にそろえる。初回配置も取り消すなら `Retired_` への改名も一緒に戻す。手動の変更が混在していれば先に差分を確認する。UnityのUndoは使えない。
- 再インポート後、対象の保存済み参照と一覧を照合し、`export-assets` より先に `python3 -B tools/feature-db.py resync-asset ph-expedition-body3d-bolt-recover-anim` を実行する。末尾は実際のIDに替える。改名した子のIDも同様に同期する。初回配置の取消なら `pending`、Bの取消なら `placed` とAのGUID・local IDを確認する。画面を再読込し、DBは `assets` で確認する。
- 画面で共有一覧の保存後にDBだけが失敗した場合、ファイルと一覧は確定済み。Python 3、DBの書込権限やロックを確認し、未初期化なら `python3 -B tools/feature-db.py init` を実行してから同じIDだけ再同期する。反対に CLI の `bind` 後に一覧への書き出しだけが失敗した場合は、DB側が新しいので `export-assets` を使う。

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
     - 種類が変わる場合（`.anim` を FBX のクリップにするなど）は、本番素材を `path` に置き、`target` とほかの参照元の参照を付け替える。実際の参照箇所は `assets` と `cave uses` で再照合する。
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
