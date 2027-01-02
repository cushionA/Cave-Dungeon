# 遠征メニューの素材を差し替える

装備・アイテム・ステータス・設定の共通スキンは [ExpeditionMenuSkin.uss](../../Assets/MyAsset/UI/ExpeditionMenuSkin.uss) で編集する。タイトルから開く設定にも同じスキンが適用される。Unity の Project ウィンドウでは `Assets/MyAsset/UI` にある。

| 変えたい箇所 | 編集する場所 |
|---|---|
| 画面の背景 | `--expedition-backdrop-art` と `--expedition-backdrop-color` |
| パネルの地と枠 | `--expedition-panel-art`、`--expedition-panel-color`、`.expedition-menu-panel` |
| ボタンの地と枠 | `--expedition-button-art`、`--expedition-button-color`、`.expedition-menu-button` |
| ホバー・フォーカス・選択中タブ | `--expedition-hover-color`、`--expedition-focus-color`、`--expedition-selection-color` |
| 装備・アイテム・ステータス・設定のタブアイコン | `--expedition-loadout-icon`、`--expedition-items-icon`、`--expedition-status-icon`、`--expedition-settings-icon` |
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
| 設定ホーム、音量、画面・描画、キー割り当ての各行 | [ExpeditionConfigPanel.uxml](../../Assets/MyAsset/UI/ExpeditionConfigPanel.uxml)・[ExpeditionConfigBindingRow.uxml](../../Assets/MyAsset/UI/ExpeditionConfigBindingRow.uxml) |
| アイテム一覧と各品の詳細・画像 | [ExpeditionInventoryPage.uxml](../../Assets/MyAsset/UI/ExpeditionInventoryPage.uxml)・[ExpeditionInventoryRow.uxml](../../Assets/MyAsset/UI/ExpeditionInventoryRow.uxml) |

画面レイアウトを編集する際は、全画面背景に `expedition-menu-backdrop`、内側の面に `expedition-menu-panel`、操作ボタンに `expedition-menu-button` を付ける。画像と色は [GameRuntimeTheme.tss](../../Assets/MyAsset/UI/GameRuntimeTheme.tss) が読み込む共通スキンから継承される。動作確認はタイトルの設定と遠征の4タブで行い、パッドで現在のフォーカス枠と選択中タブ下端の印を見分けられることを確認する。

## 音量と画面・描画

タイトルの「設定」と遠征の「設定」タブは同じ端末設定を使う。音量を動かすと再生中の音にも反映される。SE・BGM・環境音はそれぞれ0〜100%で、100%は音源に設定した音量、0%は消音。セーブスロットを替えたりゲームを起動し直したりしても引き継ぐ。

[Expedition.mixer](../../Assets/MyAsset/Data/Audio/Expedition.mixer) の Master 直下に BGM・Ambience・SE を置く。[出力先の設定](../../Assets/MyAsset/Data/Audio/ExpeditionAudioRouting.asset) を Player Settings の Preloaded Assets に登録し、起動時に 3 グループを読み込む。タイトル曲は BGM、遠征の環境音は Ambience、攻撃・危険近接警告・番人の合図は SE に送る。音源ごとの音量は基準音量 × フェード係数 × 端末のカテゴリ音量。ミキサー側は初期値 0 dB とし、スライダーの値を二重に掛けない。クロスフェードの出力先を個別指定したときはその指定を優先し、解除すると既定グループに戻る。

遠征メニューの移動・決定・戻る・操作不可の短い SE は出力設定の `menuMove`、`menuConfirm`、`menuBack`、`menuRejected` に割り当てる。未指定は無音。同じフレームでは操作不可、戻る、決定、移動の順に一つを再生する。[用途別の交換手順と確認項目](DESIGN.md)戦闘 SE は `AttackInfo`・`CharacterInfo` が持つクリップ参照を維持し、同じ音源を区画をまたいで使う場合は共有バンドルにまとめる。BGM と環境音の Addressables 再生では `ExpeditionMusicAmbiencePlayer3D` が各音源の再生終了までハンドルを保持する。

仮音源を差し替えるにはタイトルの Title camera、遠征の Main Camera にある Audio Source のクリップを変更する。各シーンの基準音量と、再生中に操作するチャンネルはそのまま使える。[音源フォルダ](../../Assets/MyAsset/Data/Audio)

「画面・描画」の「暁鐘遠征のミニマップ」は[初期オフ](../systems/MapSystem.md#3d遠征のミニマップ)。全体マップと通常遠征のミニマップには影響しない。ブルーム（明るい部分の光のにじみ）とビネット（画面周辺の陰影）を個別に切り替える。「画面効果を既定に戻す」を選ぶとシーンの演出に戻る。フレームレートの「既定」はゲーム本来の表示設定を使う。デスクトップでは30・60・120 FPSの上限、無制限、ディスプレイに合わせる垂直同期を選べる。端末の性能により実際に描画できるフレーム数は変わる。
