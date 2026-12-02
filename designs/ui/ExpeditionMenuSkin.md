# 遠征メニューの素材を差し替える

戦闘準備・アイテム・設定の共通スキンは [ExpeditionMenuSkin.uss](../../Assets/MyAsset/UI/ExpeditionMenuSkin.uss) で編集する。タイトルから開く設定にも同じスキンが適用される。Unity の Project ウィンドウでは `Assets/MyAsset/UI` にある。

| 変えたい箇所 | 編集する場所 |
|---|---|
| 画面の背景 | `--expedition-backdrop-art` と `--expedition-backdrop-color` |
| パネルの地と枠 | `--expedition-panel-art`、`--expedition-panel-color`、`.expedition-menu-panel` |
| ボタンの地と枠 | `--expedition-button-art`、`--expedition-button-color`、`.expedition-menu-button` |
| ホバー・フォーカス・選択中タブ | `--expedition-hover-color`、`--expedition-focus-color`、`--expedition-selection-color` |
| 戦闘準備・アイテム・設定のタブアイコン | `--expedition-loadout-icon`、`--expedition-items-icon`、`--expedition-settings-icon` |
| アイテムごとの絵・説明 | [ExpeditionItemPresentation3D.asset](../../Assets/MyAsset/Data/ExpeditionItemPresentation3D.asset) の各エントリーの `icon`、`displayName`、`flavorText` |

背景やボタンに画像を使うには、画像を Unity の Project ウィンドウから取り込み、該当する `none` を USS からの相対パスに変更する。例えば、`ExpeditionMenuArt/Panel.png` に置いた画像は次のように指定する。

```css
--expedition-panel-art: url("ExpeditionMenuArt/Panel.png");
```

タブには [ExpeditionMenuArt](../../Assets/MyAsset/UI/ExpeditionMenuArt) の透過PNGを使う。既存のファイルを同じ場所で差し替えるか、別の絵を指定する。タブ名は画像とは別のラベルなので、新しいアイコンにも名前が添えられる。大きさは `.expedition-menu-tab-icon` で変更できる。

Unity の UI Builder では次の UXML を開いてレイアウトを編集する。C# は要素の `name` で操作やデータを結び付けるため、位置や装飾を変更するときは既存の `name` を維持する。

| 画面 | UI Builder で開くファイル |
|---|---|
| 遠征のタブと戦闘準備の枠 | [ExpeditionPreparationTabs.uxml](../../Assets/MyAsset/UI/ExpeditionPreparationTabs.uxml) |
| 設定とキー割り当ての各行 | [ExpeditionConfigPanel.uxml](../../Assets/MyAsset/UI/ExpeditionConfigPanel.uxml)・[ExpeditionConfigBindingRow.uxml](../../Assets/MyAsset/UI/ExpeditionConfigBindingRow.uxml) |
| アイテム一覧と各品の詳細・画像 | [ExpeditionInventoryPage.uxml](../../Assets/MyAsset/UI/ExpeditionInventoryPage.uxml)・[ExpeditionInventoryRow.uxml](../../Assets/MyAsset/UI/ExpeditionInventoryRow.uxml) |

画面レイアウトを編集する際は、全画面背景に `expedition-menu-backdrop`、内側の面に `expedition-menu-panel`、操作ボタンに `expedition-menu-button` を付ける。画像と色は [GameRuntimeTheme.tss](../../Assets/MyAsset/UI/GameRuntimeTheme.tss) が読み込む共通スキンから継承される。動作確認はタイトルの設定と遠征の3タブで行い、パッドで現在のフォーカス枠と選択中タブ下端の印を見分けられることを確認する。
