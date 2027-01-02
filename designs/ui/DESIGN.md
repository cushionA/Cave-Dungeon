# 暁鐘遠征の画面を作る

最初に読むのは、装備なら「替えると何が変わるか」、所持品なら「何を何個持っているか」、戦闘中なら「誰が危ないか」。[注釈付きの比較をブラウザーで開く](expedition/comparison.html)。リポジトリを取得してローカルで開けば、注釈を消して原寸で確認できる。

| 変更前（3713be06） | 採用した黒鉄案 |
|---|---|
| ![装備の候補](expedition/old-gear.webp) | ![装備中の剣と選択中の弩の差](expedition/gear.webp) |
| ![一覧に薬が入らない](expedition/old-items.webp) | ![装備と回復薬を含む所持品の一覧](expedition/items.webp) |
| ![南門の総力戦](expedition/old-hud.webp) | ![危険域にいる二人と足元](expedition/hud.webp) |

[紙色の写本案](expedition/paper.webp) も同じ UXML と実景に USS を重ねて比較した。明るい紙面では面全体に目を奪われ、日本語の説明と候補の境、操作中の輪郭が弱かった。黒鉄の地では小さい仮名も読みやすく、背景の明暗が変わっても金の下線と水色のフォーカスを追える。

## 装備とアイテムの表示基準

- **品物を選ぶ枠**はアイコンを主役にし、短い品名を添える。品名だけの横長の帯は使わない。数値と解説を切り替えてもアイコンを残す。画像は [表示カタログ](../../Assets/MyAsset/Data/ExpeditionItemPresentation3D.asset) の分類と ID で引く。同じ絵を使う別の品は品名で見分ける。
- **装備**は上に武器 1・武器 2・盾・コア・連携、下に選んだ枠の交換候補を並べる。空きは「＋」と「空き」、使用中の武器は「使用中」で示す。右には選択した品の絵と名前、説明を置き、武器・盾・コアでは現在との差も示す。交換や解除などの操作は品物の枠と分ける。
- **所持品**は[1枠の幅を20%](../../Assets/MyAsset/UI/ExpeditionInventoryPage.uss)とし、同じ寸法の枠を左上から5列に並べる。右上にお気に入り、右下に所持数、品名の下に装備・登録状態を添える。加護の欠片にはお気に入りのボタンを付けない。絞り込み後や最終行も左詰め。長い品名や加護の進捗は右で全文を確認できるようにする。

## 残す情報と削る枠

- 上段の目的と子タブの選択は金の下線と太字。操作中の候補は水色の輪郭と太い左端。選択とフォーカスは同時に示す。無効な操作は枠を落とし斜体にする。暗くするために文字まで半透明にしない。
- 装備は変更前後の補正と符号を右に固定する。重量と攻防は常に表示し、追加補正は変更前後ともゼロなら省く。値が変わる行に水色と矢印を使う。数値は枠単位の補正で、戦闘中の実ダメージではない。[ベルト](expedition/belt.webp) は空きも一枠として示す。登録や解除で消費しない。使用は探索中に行う。
- 所持品は選んだ一件だけ右に詳細を作る。絵がないときは分類名を残す。[加護の欠片](expedition/shards.webp)・[画像と解説](expedition/icon.webp)・[空の分類](expedition/empty.webp)・[長い品名と桁数](expedition/long.webp)
- [ステータス](expedition/status.webp) は左に項目、右に騎士とシスターを並べる。現在と上限、編成済みと予算、確定済みと祭壇での見込みを区別する。[適用中の戦術](expedition/tactics.webp) は上から読む。[連携](expedition/links.webp) は選択中の技・使えない理由・未選択の順。魔法は使用者と使う場所から引く。解放条件の正は [SisterProgression](../systems/SisterProgression.md)。
- HUD は左に二人と部隊、上に目的と敵の情報をまとめる。危険域では対象の欄に「HP低下」「MP低下」を出す。騎士の足元、正面の敵、予告の通り道には常設枠を置かない。戦況をミニマップに頼らない。
- 上段の左右移動でページを選び、パッドの LB・RB でも移動できる。Esc／B で詳細、子画面、呼び出した画面の順に戻る。キー割り当ての待機中は設定側が入力を受け取る。ポーズの初期位置は「再開」。Tab の初期位置は「装備」。[時間と操作表](../systems/InputSystem.md)

## 素材を用途から探す

編集値と相対パスの正は [共通 USS](../../Assets/MyAsset/UI/ExpeditionMenuSkin.uss)・[TSS](../../Assets/MyAsset/UI/GameRuntimeTheme.tss)・[HUD](../../Assets/MyAsset/UI/HUD/ExpeditionHud.uss)・[交換先一覧](ExpeditionMenuSkin.md)。下表の未設定欄は制作予定。存在するファイルだけを [仮素材台帳](../asset-manifest.json) と [通常素材台帳](../asset-inventory.json) で扱う。

| 用途と使用先 | 参照・状態 | 取り込みと未設定時 |
|---|---|---|
| 全面背景、準備・設定・タイトルのパネルとボタン | 共通 USS の backdrop / panel / button の art。未設定 | 背景は基準解像度の比率で中央を残して cover。面とボタンは地色と罫線。現在の画像分割は全辺 0。枠の絵を入れる際は不変の角の幅を各辺の slice 値に指定し、最小のボタンで左右・上下の合計が収まることを確認 |
| 装備・アイテム・設定、ステータス | 共通 USS の loadout / items / settings / status の icon。先の3枚は通常、status は未設定 | 既存の透過 PNG と同じ正方形。32×32 を contain、ラベルを常に残す |
| HUD の二人とボスの枠・ゲージ | hud-frame / hud-gauge。未設定 | 枠は角を固定した9スライスを使用可。細いゲージは中央を伸ばす。現行は地色と可変幅の塗り。空・満量・危険域・復帰を確認 |
| 所持品・装備・店の解説 | ExpeditionItemPresentation3D の category、itemId、icon。現行シートは仮素材 | 既存の64角の区画を維持。複数 Sprite は GUID と符号付き fileID を照合。画像が空なら分類名。絵は縦横比を保って表示 |
| ゲームの日本語書体 | GameRuntimeTheme.tss の NotoSansJP-Regular.ttf。通常 | 仮名・漢字・全角句読点・英数・矢印・星・乗算記号・長音を確認。差し替え前の書体を復元可能にする。既定書体任せの欠字は不可 |
| 遠征4タブ内の操作音 | [出力設定](../../Assets/MyAsset/Data/Audio/ExpeditionAudioRouting.asset) の menuMove / menuConfirm / menuBack / menuRejected。4枠とも未設定 | 先頭に無音のない短い単発クリップ。空なら無音。既存の SE グループと端末音量を使う。重複イベントを同一フレームにまとめる |

### 新規登録・交換・復元

1. [UI 制作](../../docs/wiki/UI制作.md) に従い、画面は既存の PanelSettings とテーマを共有する。UXML の name、取得側と入力、戻り先、Addressables のアドレス、必要な場合は `tools/check_ui.py` の SCREENS と PlayMode 試験を合わせて追加する。
2. Unity 6000.7 の [USS 対応表](https://docs.unity.com/en-us/engine/6000.7/manual/uitoolkits/uielements/uie-uss/properties/reference) と [背景](https://docs.unity.com/en-us/engine/6000.7/manual/uitoolkits/uielements/uie-uss/properties/uib-styling-ui-backgrounds) を確認する。配置は Flexbox、重なりは要素順またはパネル順。Web の Grid、backdrop-filter、z-index は使わない。装飾は picking-mode を Ignore にし、共通色・余白・文字階層は変数から引く。警告と選択を色だけに任せない。
3. 参照を変える前にファイルと .meta を一緒に控える。`git grep` で変数名、相対パス、GUID を検索し、`python3 -B tools/check_ui.py --json` の itemSprites で個別の絵を特定する。同じ絵でも別の Sprite の可能性がある。既存の GUID を保つ。取り込みは [#691](https://github.com/cushionA/Cave-Dungeon/issues/691)、共有先の一括変更は [#642](https://github.com/cushionA/Cave-Dungeon/issues/642) の手順と対象を確認する。
4. 画像は USS からの相対参照、書体は TSS、音は出力設定を変更して再インポート。新しい実ファイルの台帳登録は[素材制作ガイド](../../docs/wiki/3D制作.md)に従う。タイトル設定、戦術、編成を含め、欠字・引き伸ばし・折り返し・音量と再表示後の重複を確認する。
5. `python3 -B tools/cave.py check assets manifest inventory ui` と [対象の PlayMode](../../Assets/Tests/PlayMode/ExpeditionPreparationTabs3DPlayTests.cs) を実行。試験用の変更だけを控えた状態に戻し、試験素材とその .meta を外して再読込する。未指定時と元の参照で同じ検査を繰り返す。

## PlayMode での比較記録

装備・アイテム・ベルトの見本は 43fdef54 にアイコン表示を加えた作業ツリーで再撮影した。Unity 6000.7.0f1 の暁鐘遠征で、装備枠と交換候補、一覧と絞り込みを 1920×1080、1600×1000、2100×900 で照合した。品名の省略と個数、登録状態、比較欄の折り返しを確認する。短剣には騎士の剣と同じ絵、光波剣には光の付いた剣、炎の魔導書と連携火球には炎を仮に割り当てた。画像の差し替えはカタログで行う。

### 初回の比較条件（#726）

Linux、Unity 6000.7.0f1、Xvfb、ソフトウェア描画。初回は 3713be06、変更後は加護の欠片を含む e58b3464 に今回の変更を適用した作業ツリー。両方とも隔離した同じ初期条件のセーブを作成し、暁鐘遠征の南門（Z = −27）で工兵4隊16体、騎士 HP 12、ベルトに回復薬5個を用意する。加護は最大。後者には欠片20個の表示が加わる。

- 同じゲームカメラで背景を固定し、実際の GamePanelSettings の出力を 1920×1080、1600×1000、2100×900 で確認した。比較用の静止中だけ時刻を止め、HUD、装備、所持品、二人の能力、設定の順で撮影した。21:9 の縦幅でも一覧はスクロールでき、16:10 でも上段と案内を維持。長い名前と8桁の数は表示要素への試験値で折り返しを点検した。
- [坑道 A](expedition/mine.webp) は遠征モックの実景に環境光の強度を 0.25 にした試験。南門と坑道で危険文の背景、HP、スタミナ、現在 MP、予備 MP と足元を点検。接敵中の予告とボス撃破後の警告は対象の PlayMode で別途確認する。
- 交換試験ではステータスに既存の Items.png、テーマに Noto Serif CJK JP Bold、決定音に既存の PLACEHOLDER_SentinelSignal.wav を一時指定。再読込後のアイコンと書体、金の選択線と水色の操作枠を確認した。メニューを開き直しても出力は一つ。停止中も SE 出力、端末音量 40% で AudioSource.volume = 0.4。実音の聴取は出力機器がないため未実施。3参照を復元し、試験用書体は撤去した。
- 文字は地色とのコントラスト比 4.5 以上。PlayMode の ExpeditionMenuSkinPlayTests で実パネルの通常・選択・フォーカス・ホバー・押下の組み合わせを確認。画像を入れた場合は明るい画素の上でも再点検する。

### 等速での同期処理（アイコン整列前の #726 での計測）

通常の時間倍率で所持枠を99件まで埋め、HUD 更新、Tab と同じ開く処理、全件一覧の生成、20 px スクロール、閉じる処理を7回繰り返した。数値は各回の1操作あたりの中央値。HUD は100回、スクロールは20回ずつ測った。[7回分の測定値](expedition/measurements.csv) は Stopwatch の経過時間と主スレッドの ProfilerRecorder の GC.Alloc 発生回数。バイト数・フレーム全体・描画待ちは含まない。

| 操作 | 以前 μs | 変更後 μs | 以前の割り当て回数 | 変更後の割り当て回数 |
|---|---:|---:|---:|---:|
| HUD 更新 | 32.84 | 34.64 | 2 | 2 |
| 装備を開く | 1,732 | 4,409 | 1,048 | 1,583 |
| アイテム一覧 | 26,494 | 26,205 | 18,312 | 10,882 |
| スクロール | 25.16 | 5.32 | 0 | 0 |
| 閉じる | 4,167 | 2,287 | 224 | 24 |

一覧の各行から非表示の詳細を外し、説明とアイコンの生成を一件に絞った。スクロールでの割り当ては引き続きゼロ。比較欄と4タブを作る開き始めの負荷は増えた。一覧を一度に作る同期処理はこの環境で 16.7 ms を超える。測定は Editor の比較値であり、実機のフレーム時間は未計測。撮影と計測の後にステータスのコードを分割し、詳細欄に移るフォーカスのタイミングを調整した。
