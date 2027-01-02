# 3D 遠征の UI 制作

[遠征メニューの採用見本・検証手順](../../designs/ui/DESIGN.md) と [画像・書体・操作音の交換先](../../designs/ui/ExpeditionMenuSkin.md) を参照する。個々のアイコンは `python3 -B tools/check_ui.py --json` の `itemSprites` で品目 ID、シート、fileID、Sprite 名を照合できる。

対象は [ProjectVersion.txt](../../ProjectSettings/ProjectVersion.txt) の Unity 6000.7。ゲーム画面には UI Toolkit と Input System を使っている。Unity 7 については 7000.0 の公式マニュアルを比較した。ここで示す移行案は 7 上での動作確認を含まない。

## 最初に画面の接続を調べる

```bash
python3 -B tools/cave.py check ui
python3 -B tools/cave.py ui --element map-close
python3 -B tools/cave.py ui --json
```

[検査ツール](../../tools/check_ui.py)は C# のアドレス定数から [Addressables の登録](../../Assets/AddressableAssetsData/AssetGroups/Core.asset) と UXML の `.meta` をたどる。`--element` はその名前を取得している C# の行と読込先を併記する。たとえば `map-close` は [ExpeditionWorldMap3D.cs](../../Assets/MyAsset/Runtime/UI/ExpeditionWorldMap3D.cs) が `ui/map/expedition-world-map` の [ExpeditionWorldMap.uxml](../../Assets/MyAsset/UI/ExpeditionWorldMap.uxml) から取得する Button。画面を新規追加したら `SCREENS` に定数名・定義元・対象クラスを足す。

| 事前に検出できるもの | 実行時に確かめるもの |
|---|---|
| UXML 構文、Style・Template・Instance の接続、テンプレートの循環、USS・TSS が参照するファイル、共通テーマの GUID と空参照 | USS の適用順、フォントの収録文字、画像のインポート結果 |
| アドレス未登録・重複、対象 UXML の GUID 不一致、グループの登録やビルド対象からの除外、カタログにアドレスを含めない設定 | 非同期ロード完了、画面を閉じた後の再読込 |
| 対象クラスと partial の `Q("名前")`・`Q<T>("名前")`、設定の `Bind`・`BindVolume`・`BindEffect` の直接指定、同名候補の重複 | 文字列の結合・補間、動的に生成する子、クラス名での検索、別のパネル、フォーカスと操作順 |

名前付きの `Button` は一覧を `--json` の各画面の `buttons` に表示する。画面側からも `Q<Button>` の取得と `clicked +=` または `RegisterCallback<ClickEvent>` などの登録をたどる。`Bind`・`RegisterClick`・`BindModeButton`、準備タブ、フレームレートの表にも対応する。準備タブやフレームレートも画面内で名前を一意にする。取得した変数を登録前に別のボタンで上書きしない。コメント、解除、フォーカスだけの処理は登録に数えない。`enabled="false"` や `picking-mode="Ignore" focusable="false"` を指定した要素は除く。

新しい登録方法を使うときは [検査のテスト](../../tools/test_check_ui.py) で正常な例と処理を外した例を確認する。実行時に追加するボタン、無効から有効にするボタン、登録した処理の内容や入力の重複は PlayMode で試す。

検査対象は `Assets/MyAsset/UI` とプロジェクトの Assets 内の参照。基本型 `VisualElement` 以外は UXML の要素型名が一致するかを見る。Instance は TemplateContainer として扱う。C# の任意の派生型・全分岐や、同一テンプレートを複数配置したときの検索範囲は推論しない。検査はコントローラーごとの画面単位で、所持品のページと行を分けている。HUD が `visualTree` から動的に探す別画面の要素は対象外。

## 既存画面の変更

1. [画面と操作の規約](../../.claude/rules/game-ui.md) を読み、画面の状態を持つクラス、開閉操作、戻り先、止める入力を決める。ゲームの進行と表示の状態を分け、キャンセルで戻せる編集値は確定まで保持する。
2. UXML に構造と安定した名前、USS に外観とフォーカス・押下・無効の状態を書く。共通の色や余白は [ExpeditionMenuSkin.uss](../../Assets/MyAsset/UI/ExpeditionMenuSkin.uss) と各画面のカスタムプロパティを再利用する。[GamePanelSettings](../../Assets/MyAsset/UI/GamePanelSettings.asset) は 1920×1080 を基準とし、[GameRuntimeTheme.tss](../../Assets/MyAsset/UI/GameRuntimeTheme.tss) から共通スキンと日本語フォントを読む。入力割当行は [設定](../../Assets/MyAsset/UI/ExpeditionConfigPanel.uxml) と [行のテンプレート](../../Assets/MyAsset/UI/ExpeditionConfigBindingRow.uxml) が例になる。
3. 既存の UIDocument は有効化・無効化でツリーが更新される。[ExpeditionDocumentTemplates3D](../../Assets/MyAsset/Runtime/UI/ExpeditionDocumentTemplates3D.cs) は HUD・戦術・編成に Addressables の読込後にテンプレートを割り当てる。起動直後の `visualTreeAsset` が空でも有効な経路がある。[HUD](../../Assets/MyAsset/Runtime/UI/ExpeditionHud3D.cs) のようにツリーを取得できた段階で必要な要素をまとめて検索し、再構築時には取り直す。一時的に隠すだけなら `display: none` を使い、入力とフォーカスも戻す。
4. ボタンなどの購読と解除を対にし、再表示したときも一入力で一回だけ処理する。UI が消費したクリックや決定ボタンを同じフレームの攻撃に流さない。適用先を探すときは [入力実装](../../Assets/MyAsset/Runtime/Input/PlayerCharacterInput3D.cs) と [実際のモーダル入力試験](../../Assets/Tests/PlayMode/ExpeditionMock3DScenePlayTests.ModalInput.cs) を合わせて読む。

## 新規の独立画面と Unity 7 への準備

Unity 6.7 と 7 のマニュアルはいずれも既存の UI Document を引き続きサポートし、新規には **Panel Renderer** を案内している。現行の遠征は UIDocument の参照と `RequireComponent` に依存する。既存画面への小さな追加は同じツリー内で行う。独立した新しいパネルを作るとき、次の手順で検証できる。

- Panel Renderer に Panel Settings、Source Asset、Sort Order を設定する。フォーカスを共有する画面は同じ Panel Settings を使う。兄弟同士の重なり順が重要なら Sort Order を分ける。
- `Awake` で `RegisterUIReloadCallback`、`OnDestroy` で `UnregisterUIReloadCallback` を呼ぶ。コールバックの引数は `PanelRenderer`、`VisualElement root`、`int version`。初回・UXML 再読込・Source Asset 変更時に要素を取り直す。再有効化では同じツリーが保持されるため、同じ version に購読を重ねない。無効化時に購読解除する実装では再有効化時に購読を戻す。
- 既存の画面を移す場合は UIDocument への SerializeField、型での探索、非同期ロード、入力の抑止、テスト側でのルート取得も一緒に確認する。画面単位で変更し、旧画面と同じ入力・戻り先・配置が成立することを確認する。

## 操作と見た目を実測する

Editor が閉じている Linux では [テスト手順](../../.claude/skills/run-tests/SKILL.md)に従う。下の例は戦闘準備と設定、地図を絞り込む。表示用のファイル名とテストクラス名が異なるためテスト名で指定している。

```bash
UNITY_TEST_FILTER='PreparationButtons_Gamepad;Title_ConfigOffersDeviceAndControlSettingsAndReturnsToTheSlotScreen;AuthoredExpedition_Config;AuthoredMap_PlayerShortcutShowsVisitedAreasAndClosingRestoresGameplay' bash scripts/run-unity-tests.sh PlayMode
```

起動中は [Unity Pipeline の接続確認](../../.claude/rules/unity-hooks.md) 後、テストと Game ビューの撮影を分ける。Unity が提供するコマンド名と引数は `unity commands --grep capture` で照合する。

- [戦闘準備の試験](../../Assets/Tests/PlayMode/ExpeditionPreparationTabs3DPlayTests.cs) はパッドで隣の所持品タブに移動して決定し、キャンセルで探索に戻る。開き直してマウスで「閉じる」を押した後も `Player` に戻ることを確かめる。
- 設定は再割当中の取り消し、保存、開き直し、タイトルのスロット画面への復帰、遠征操作への復帰を試す。戦術・編成は決定を長押ししてフィールド入力への漏れを確認する。
- 例として 1280×720 と基準の 1920×1080、横長または縦長で、長い日本語と最大桁数を使う。Game ビューの実寸で撮影し、フォーカスの枠、表示範囲外へのはみ出し、地名と地図ピンの重なりを見る。HUD は明暗両方の背景で確認する。
- レイアウト確定後の `worldBound` 同士と親の表示領域を比較する。幅・高さ、入力機器、画面状態、テスト名、結果、撮影先を記録する。切り替え前のスクリーンショットを使い回さない。

### Pipeline で画面と要素を撮り分ける

[Pipeline 1.0](https://docs.unity3d.com/Packages/com.unity.pipeline@1.0/manual/index.html) には、実行中の UIDocument と Panel Renderer の両方を対象にできる `capture runtime_element` がある。次は通常遠征で HUD を表示し、Game ビューを 1280×720 にした場合の例。HUD の GameObject 名と #name で切り出し、ゲーム画面全体の画像と見比べる。要素の結果には PNG の base64 も含まれるため、そのままチャットに貼らない。

```bash
mkdir -p Temp/UIReview
unity command capture runtime_element --project-path "$PWD" --panel '[PLACEHOLDER] 3D warning HUD' --selector '#hud-knight' --output-path "$PWD/Temp/UIReview/knight.png" --format json > Temp/UIReview/knight.json
unity command capture game_view --project-path "$PWD" --source screen --width 1280 --height 720 --output-path Temp/UIReview/game.png
```

## 参照した Unity マニュアル

- UI Document からの移行手順 [6.7](https://docs.unity.com/en-us/engine/6000.7/manual/uitoolkits/uielements/uie-support-for-runtime-ui/uie-render-runtime-ui/uie-create-ui-document-component) / [7](https://docs.unity.com/en-us/engine/7000.0/manual/uitoolkits/uielements/uie-support-for-runtime-ui/uie-render-runtime-ui/uie-create-ui-document-component)
- Panel Renderer の再読込とバージョン [6.7](https://docs.unity.com/en-us/engine/6000.7/manual/uitoolkits/uielements/uie-support-for-runtime-ui/uie-render-runtime-ui/panel-renderer-component) / [7](https://docs.unity.com/en-us/engine/7000.0/manual/uitoolkits/uielements/uie-support-for-runtime-ui/uie-render-runtime-ui/panel-renderer-component)
- UQuery [6.7](https://docs.unity.com/en-us/engine/6000.7/manual/uitoolkits/uielements/uie-structure-ui/uie-uxml/uie-uquery) / [7](https://docs.unity.com/en-us/engine/7000.0/manual/uitoolkits/uielements/uie-structure-ui/uie-uxml/uie-uquery)、[テンプレートの再利用](https://docs.unity.com/en-us/engine/6000.7/manual/uitoolkits/uielements/uie-structure-ui/uie-uxml/uie-reuse-uxml-files)
- [Panel Settings](https://docs.unity.com/en-us/engine/6000.7/manual/uitoolkits/uielements/uie-support-for-runtime-ui/uie-render-runtime-ui/uie-runtime-panel-settings)、[TSS](https://docs.unity.com/en-us/engine/6000.7/manual/uitoolkits/uielements/uie-uss/uie-tss)、[USS プロパティ](https://docs.unity.com/en-us/engine/6000.7/manual/uitoolkits/uielements/uie-uss/properties/reference)、[カスタムプロパティ](https://docs.unity.com/en-us/engine/6000.7/manual/uitoolkits/uielements/uie-uss/variables/custom-properties)、[イベント](https://docs.unity.com/en-us/engine/6000.7/manual/uitoolkits/uielements/uie-events)
