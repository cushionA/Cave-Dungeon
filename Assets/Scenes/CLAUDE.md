# Assets/Scenes/ — シーン作業ガイド

Unity シーン（`.unity`）とシーン固有アセット編集時のルール。

## 自動参照される規約

@../../.claude/rules/asset-workflow.md
@../../.claude/rules/git-workflow.md

## このディレクトリ固有のルール

### シーン保存

- シーン変更後は **必ず Unity で保存** してからコミット（`Ctrl+S` / File > Save）
- シーン変更後のコミット前チェック:
  - [ ] シーンが保存されている（Unity タブに `*` がないか）
  - [ ] Console にエラーがないか
  - [ ] Play モードで基本動作が確認できる

### `.meta` セット管理（重要）

- シーンや追加 GameObject/Prefab の追加時は **`.meta` ファイルも必ず一緒にコミット**
- 削除時も `.meta` ファイルの削除を確認
- `.meta` だけが残る/消える事故を避ける
- 詳細: `@../../.claude/rules/git-workflow.md`

### 遠征の区画を再生成するとき

- 床だけを更新するときは、保存済みの1区画をアクティブにし、`Tools > Long Expedition > Preview active reach floors…` で確認する。生成対象は直下の単独床 Court と Crossing の位置・寸法だけ。Galleries は渡り場で形が変わるため除外する。手配置の子・回転・同名物・Prefab 化がある床には適用しない。候補はメモリ内で破棄可能。反映は未保存の Undo 1回分で、途中失敗時は差し戻す。変更後は再確認し、採用したときだけ保存して [区画の検査](../../docs/wiki/開発ワークフロー.md#暁鐘遠征の区画を再生成する前に) を行う。
- 生成用の試験区画と人が仕上げた配置を区別する。`Rebuild selected reaches…` は選択シーンを作り直し、野営地の行先や共有グループも保存する。手配置の保持機能はない。既存の Prefab・Variant の変更は参照元に残し、消したくないシーン固有の調整を先に列挙する。
- [隔離した候補の確認手順](../../docs/wiki/開発ワークフロー.md#暁鐘遠征の区画を再生成する前に) に従い、独立した複製で1区画だけ試す。候補から必要な編集だけを Unity で移し、全ファイルと保存 ID を照合する。手配置の消失、競合、予定外の差分があれば採用しない。

### Addressable 運用

- シーン固有のアセット（タイル、背景、BGM 等）は `Stage_[ID]` グループに登録
- グループ・ラベル・アドレスの命名規則は `@../../.claude/rules/asset-workflow.md`
- 仮素材は名前の目印（オブジェクトは `[PLACEHOLDER]`、ファイルは `PLACEHOLDER_`）だけで区別し、本番と同じグループ・アドレスで登録する。種類や差し替え先は `designs/asset-manifest.json` に書く
- **ランタイムコードでの `AssetDatabase` 使用は禁止**（Editor 拡張のみ許可）

### Prefab の派生

GameObject/Prefab を新しく作る前に、同じ役割の Prefab がないか探し、あれば Prefab Variant として派生させる。
詳細: `@../../.claude/rules/template-usage.md`

### 関連ディレクトリ

- `Assets/MyAsset/` — ゲームコード（別 CLAUDE.md あり）
- `Assets/Tests/` — テストコード（別 CLAUDE.md あり）
- `Assets/Resources/` — Unity 標準 Resources フォルダ。**新規配置は Addressable 優先**（asset-workflow.md 準拠）

### アセット配置の命名規則

```
Assets/
├── Sprites/[カテゴリ]/[アセット名].png
├── Models/[カテゴリ]/[アセット名].fbx
├── Animations/[カテゴリ]/[アセット名].anim
├── Audio/
│   ├── BGM/[アセット名].mp3
│   └── SFX/[アセット名].wav
├── Materials/[カテゴリ]/[アセット名].mat
└── Prefabs/[カテゴリ]/[アセット名].prefab
```

これらディレクトリを新設する場合、配置時に asset-workflow.md の規約に従う。
