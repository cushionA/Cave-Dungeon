# System: SaveSystem
Section: 1 — MVP

## 責務
セーブポイントでのデータ永続化、回復、ファストトラベル。ISaveableインタフェースにより各システムが独立してシリアライズ/デシリアライズする。

### 3D区画の仕掛け

[船着場の仕掛け](../specs/expedition_mechanisms/design.md)では縄ばしごの展開、内側からの開通、壁の破壊、一度限りの進入と橋・水門の確定済みの停止状態を区画フラグに記録する。復帰位置の履歴、箱の位置、接地人数、罠の周期、時限門の残り時間は保存しない。

### 野営地を直接起動したときの復元失敗

[野営地の保存地点](../../Assets/MyAsset/Runtime/World/ExpeditionSavePoint3D.cs) は、起動時に野営地がアクティブなら直ちに、加算ロード中ならアクティブになった時点で復元を試す。加算ロードでは待機を始める時点と有効化した時点で、起動時の枠に本体かバックアップがあれば保護する。騎士の身体などが一時的に無効なときは、準備が整ったら一度だけ復元を再試行する。待機中に枠を選び直した場合（元の枠に戻した場合を含む）、周回やセーブ管理が変わった場合、野営地を離れた場合は古い復元を取り消す。[起動と到着保存の試験](../../Assets/Tests/PlayMode/LongExpeditionPlayTests.SaveProtection.cs)

起動時のスロットを復元できず、本体またはバックアップが残っている場合は、その枠への手動保存、自動保存、次周の開始を保留する。保護は別の枠を選んで戻っても残る。復元に成功した場合、または明示的な削除で両ファイルがなくなった場合に解除する。最初から両方がない枠には初回保存できる。

## 依存
- 入力: ISaveable実装システム群、MapSystem（ファストトラベル先）
- 出力: セーブデータファイル、回復処理、ファストトラベル実行

## コンポーネント構成
| コンポーネント | 責務 | MonoBehaviour? |
|--------------|------|---------------|
| SaveManager | セーブ/ロード統括 | No (GameManager保持) |
| SavePoint | セーブポイントオブジェクト | Yes (IInteractable) |
| SaveDataStore | セーブデータの構造・シリアライズ | No |

## スロットの読み込み

登録済みの保存項目を復元できた時点で、アクティブスロットとロード世代を確定する。物語データの形式や復元に必要なQuest Machineの準備状態は、ゲーム内の状態を変更する前に確認する。途中で例外が発生した場合は、変更を試みた項目を直前の保存可能な状態へ戻す。`Loaded` は確定後に購読先ごとに通知し、例外はログに記録する。通知中は保存・ロード・スロット変更を拒否する。通知を受けてこれらの操作が必要な場合は、通知終了後に実行する。

保存候補には作成時の枠番号を保持する。別の番号を指定して登録・復元する操作は、保存済みの参照と世代を更新せずに拒否する。タイトルの一覧には本文を持たない `ExpeditionSlotSummary` を渡す。初回ロード後に物語のブリッジが登録されるまでは、保存候補に読み込み済みの物語原文を繰り越す。次周開始時は繰り越さない。

ファイルの `entries` で項目全体が JSON の `null` なら、そのファイルを破損と判定する。本体が破損したときは同じ枠の正常な `.bak` から全項目を読み込む。両方とも読めなければ再開を止める。新しい版の本体を古いバックアップで置き換えない。保存処理が `typeName="null"` と書いた項目は値が null の項目として参加者に渡し、キーがない旧形式だけを欠損時の処理に回す。[ファイルの復元](../../Assets/MyAsset/Core/Save/SaveDataStore.cs)

成長項目は型、レベル、経験値、残りポイントと6能力の配分を適用前に検証する。レベルは1から設定上限まで。経験値は0以上かつ次レベルの必要量未満で、最大レベルでは0。各配分と残りポイントは非負で、現世代の騎士の能力上限が利用できる場合は個別上限も守る。振り直し後を含め、合計はレベルの3倍まで許す。項目がなければ初期値を使い、存在する不正な項目は別枠の成長を残さずロード全体を中止する。[成長の検証](../../Assets/MyAsset/Core/LevelUp/LevelUpLogic.cs)

武器2枠の形式では、使用中の枠に `-1` を保存した場合、復元時もその枠を空で選択する。旧単一武器形式、範囲外の枠番号、未所持・重複による無効化では所持している有効な枠を優先する。復元後の確定に失敗した場合も所持品から順に戻し、連携設定の世代を巻き戻す。失敗前の入力は同じ操作者・入力マップ・設定が続く限り有効で、成功したロードでは破棄する。[装備と連携の復元](../../Assets/MyAsset/Core/Inventory/PlayerCombatLoadoutSelection.cs)

古いセーブや空のスロットに `FlagManager` の項目がなければ、グローバル・マップローカルの両フラグを初期化する。これにより別スロットで進めた物語や探索のフラグが混ざらない。保存項目がある場合はフラグの形式を事前検証し、不正なら他の項目を復元する前にロードを中止する。保存時のクリア記録は対象スロットに対応するものを使う。[セーブ管理](../../Assets/MyAsset/Core/Save/SaveManager.cs)・[フラグ保存](../../Assets/MyAsset/Core/Save/FlagManager.cs)

周回番号の保存項目がない旧セーブは初周として復元する。保存項目がある場合は、1以上かつ `int` の範囲内の整数を受け付ける。値が不正な場合は他の保存項目を復元する前にロードを中止し、現在の周回とスロットを保持する。[周回番号の復元](../../Assets/MyAsset/Core/Save/ExpeditionPlaythrough.cs)

遠征のシスターの予備MPは消滅中も含め、[枠ごとの残量](../../Assets/MyAsset/Core/AI/Companion/ExpeditionCompanionReserve.cs)を小数のまま保存する。再開・再挑戦では、チェックポイントと同じ枠の予備MP、薬の在庫、ベルトの割り当てを復元する。野営地に再配置するときは補給せず、探索区画から野営地に戻った時点で予備を全快する。項目のない旧セーブと新しい周回は初期値から始める。[再開・帰還の試験](../../Assets/Tests/PlayMode/LongExpeditionTitlePlayTests.cs)

通常のシーン切り替えでは、同じスロットとロード世代の間だけ会話・依頼の進行をメモリ上で次のブリッジへ引き継ぐ。アプリの終了通知を受けた場合は、破棄中の Quest Machine に進行を問い合わせず登録を解除する。次回起動では最後に保存した状態を読み込む。

### タイトルに表示する3枠

通常遠征では起動シーン `ExpeditionBootstrap` と遠征の敗北画面から本編タイトル `ExpeditionTitle` を開く。本編のステージができるまでは、新規開始と再開の行き先は遠征モックで、保存先のフォルダもモックと共有する。本編のステージを追加したら、タイトルの新規開始シーンと再開可能なシーン、各ステージの保存地点とオートセーブ対象を設定する。[本編タイトル](../../Assets/Scenes/ExpeditionTitle.unity)

Editor の[遠征デバッグ](../../docs/wiki/遠征デバッグ.md)では、Play ごとに `Temp/ExpeditionDebug3D` 以下の新しい保存先を作る。遠征のロード時に保存地点と次周パネルへ同じ保存先を渡し、通常の遠征スロットから分離する。再挑戦と次周で保存先を引き継ぎ、`restart` では空の保存先をタイトルに渡す。

タイトルは先に設定ボタンを表示し、最大3枠のファイル検証をワーカーに渡す。新しい遠征セーブは周回番号・保存日時・行き先を同じJSONの先頭に記録する。一覧では固定長バッファで本文との整合性を確かめ、所持品や物語のオブジェクトを生成せずに各枠を表示する。要約のない旧形式や外部編集で要約と本文が食い違うファイルは、従来の検証で内容を調べる。同じタイトルで再表示するときは、内容が同じファイルの判定を再利用する。[スロット一覧](../../Assets/MyAsset/Core/Save/SaveDataStore.ExpeditionSummary.cs) 要約の指紋はファイル内容の変化を検出するために使う。選択した枠は本文から復元して検証する。

各枠には周回・保存日時に加えて、累計プレイ時間（時間:分）と最終位置の名前を表示する（[#338](https://github.com/cushionA/Cave-Dungeon/issues/338)）。プレイ時間は `ExpeditionPlayTime` が固定更新ごとに足し、秒単位の整数でスロットに保存して周回をまたいで引き継ぐ。一時停止中（`Time.timeScale = 0`）は固定更新が止まるので数えない。[遠征メニュー](UISystem_Basic.md#遠征メニュー)を Tab／View 長押しで開いた場合は世界の固定更新を続け、閉じるか無効化するまでプレイ時間の加算だけを止める。Esc／Start から開いた場合は世界の時間も停止する。プレイ時間の項目がない旧セーブは時間を出さず、再開すると0から数える。最終位置は保存地点の ID を、タイトルの `locationLabels` で表示名に置き換える。登録のない保存地点は名前を出さない。[プレイ時間](../../Assets/MyAsset/Core/Save/ExpeditionPlayTime.cs)・[一覧の文字列](../../Assets/MyAsset/Core/Save/ExpeditionSlotText.cs)

本体を読めない場合は同じ枠のバックアップを確認し、両方とも存在しない場合にだけ空き枠を表示する。本体が欠損・空・途中で切断されていた場合、復帰後の最初の手動保存とオートセーブでは、読めた `.bak` とその画像を残して本体だけを置き換える。その次の保存からは正常な本体と画像を前世代へ送る。選択時はその枠の本文を読み、シーン切替中の差し替えは確定前の本文比較で検出する。再挑戦も同じ枠とチェックポイントを再検証する。[起動判定](../../Assets/MyAsset/Core/Save/ExpeditionLaunch.cs)・[タイトル](../../Assets/MyAsset/Runtime/UI/ExpeditionTitle3D.cs)

### 保存時の画像

旧2D試作の `5dc9fc85` には `SaveManager` の3枠、`ISaveable`、`SaveDataStore` の JSON と1世代のバックアップがある。ゲームコードに画像と枠を結ぶ経路は確認できなかった。3D遠征ではこれらの保存単位を維持し、保存日時や最終位置に加えて、どの場所で進めていたかを見分けられるようにした。

[保存地点](../../Assets/MyAsset/Runtime/World/ExpeditionSavePoint3D.cs) の手動保存とオートセーブでは、同じシーンの有効な MainCamera だけを [URP で 160 × 90 に描画する](../../Assets/MyAsset/Runtime/World/ExpeditionScreenshot3D.cs)。手動保存と、GPU からの非同期読み出しに対応しない環境では、その場で画素を読み取る。

対応環境のオートセーブでは、[保存地点](../../Assets/MyAsset/Runtime/World/ExpeditionSavePoint3D.cs) が同じフレームでカメラの描画と [AsyncGPUReadback.Request](https://docs.unity.com/en-us/engine/6000.7/script-reference/unityengine/rendering/asyncgpureadback/request) を要求し、[保存候補](../../Assets/MyAsset/Core/Save/ExpeditionCheckpoint.Autosave.cs) に取得時点の進行状況と騎士の資源を固定する。画像を待つ間の操作は今回の保存に含めない。読み出し完了時にコールバック内で RGBA の画素を保存用の RGB 配列へ直接転記し、一時テクスチャを解放する。同期読み出しも同じ変換を使い、元の画素への参照は残さない。次の保存要求へ画像を渡すことはない。

[保存処理](../../Assets/MyAsset/Runtime/World/ExpeditionAutosave3D.cs) は各フレームで読み出しの完了を調べる。失敗時と 30 回目の確認でも未完了の場合は、画像なしで本文を書き込む。終了時は GPU の応答を待たず、未処理の予約に対する撮影も省略する。枠の選択・ロード・保存先の変更で失効した予約や破棄した予約では、後から画像が届いても保存しない。後続の要求は先行する保存が完了してから処理する。

[画像ファイル](../../Assets/MyAsset/Core/Save/SaveDataStore.Screenshot.cs) は `slot_N.json.preview` と `slot_N.json.bak.preview`。RGB 各 8 ビットの 43,200 バイトと、保存内容と画素の取り違えを検出する 8 バイトの指紋を記録する。JSON の版と登録済みの保存項目は変えない。本体の書き込み成功後、同じスロットの書き込みロック内で画像の世代を進める。ファイル単位での置換なので中断時に画像が欠けることはある。画像の破損・欠落、旧版の保存、描画できない環境でも、本体の復元可否と文字の表示を維持する。撮影を伴わない周回開始などの書き込みには前の場面の画像を流用しない。スロット削除時には画像も両世代から取り除く。

[一覧の検証](../../Assets/MyAsset/Core/Save/SaveDataStore.ExpeditionSummary.cs) で採用した本体またはバックアップに対応する画像だけを、長さと指紋を確認して読み込む。[タイトル](../../Assets/MyAsset/Runtime/UI/ExpeditionTitle3D.cs) が表示中のテクスチャを所有し、非表示と再構築の際に解放する。[世代・破損・失効の EditMode 試験](../../Assets/Tests/EditMode/Integration_ExpeditionScreenshotTests.cs)・[撮影とタイトルの PlayMode 試験](../../Assets/Tests/PlayMode/ExpeditionTitle3DPlayTests.Screenshot.cs)

## 3D区画の進行フラグ

[遠征モック](../../Assets/Scenes/ExpeditionMock3DScene.unity) は次の進行状態をスロットごとに独立して記録する。

| 区画 | 成立条件 | 復元する状態 |
|---|---|---|
| 入口 | 真鍮の鍵（KeyItem 9130）を持って解錠 | `expedition.mock.vault-open` で扉を撤去。鍵は消費せず、宝箱の取得は別に記録する。 |
| 防衛橋 | 隊長を倒し、騎士が北の目標に到達 | `expedition.mock.bridge-cleared` で戦闘終了。制圧前の撤退では記録しない。 |
| 番人の広間 | 番人撃破 | `expedition.mock.sentinel.defeated` で番人、左右の術者、北の封印を撤去。境界を越えると [残響の洞穴](../../Assets/Scenes/ExpeditionEchoGrotto3D.unity) を加算ロードする。 |
| 残響の洞穴 | 現地の転移地点を調べる | `expedition.mock.echo-grotto` への転移を解放。 |
| 残響の洞穴 | レバー操作または攻撃で誘爆 | `expedition.grotto.chain` で岩壁、レバー、爆発物を撤去。衛兵の撃破は `expedition.enemy.defeated.echo-west` と `expedition.enemy.defeated.echo-east` で個別に記録する。 |

[通し検証](../../Assets/Tests/PlayMode/ExpeditionMock3DScenePlayTests.FieldRoute.cs)

`ExpeditionFlagState3D` を区画内の有効なオブジェクトに置く。各条件でフラグID、`Global` または `Map Local`、真偽を指定し、全条件の成立には `All`、いずれかの成立には `Any` を選ぶ。未設定のフラグは偽として扱い、`Expects False` で判定を反転する。条件が空の `All` は常に成立する。成立時と不成立時に有効にする対象を、それぞれ `Active When Met` と `Active When Unmet` に設定する。例えば、閉扉のメッシュとコライダーは不成立側に、条件達成後に出現する敵や宝箱は成立側に置く。状態を管理するコンポーネントは切替対象の外に置く。[条件の評価](../../Assets/MyAsset/Core/Save/FlagConditionSet.cs) [シーンへの反映](../../Assets/MyAsset/Runtime/World/ExpeditionFlagState3D.cs)

マップ条件はフラグを読む物体の区画を参照する。区画IDにはシーンのアセットパスを使い、生成したシーンではシーン名を使う。既存の `SetLocalFlag` が参照する活動区画は到着が成立した時点で更新される。先読みでは出発側の選択を保ち、スロットの復元後は活動中の区画の保存状態を反映する。シーンの再読込時は再配置された物体に同じ条件を適用する。[ストリーミング連携](../../Assets/MyAsset/Runtime/Streaming/LevelStreamingController.cs)

旧版のゲーム内には区画ローカルフラグを書き込む経路がなく、保存済みのシーン名をアセットパスへ割り当てる処理は設けない。同名のシーンにも別々のアセットパスを使用する。

依頼やイベントで既に保存する進行フラグを条件に指定できる。ボス戦の `On Completed` などの確定通知は `Mark Global Flag` または `Mark Local Flag` へつなげる。宝箱を一度だけ受け取れるようにするには、取得成功後に取得済みのフラグを立て、宝箱の出現条件にそのフラグの偽を追加する。条件反映は対象の有効状態を設定する。商品の行単位の出現条件は3Dショップの取引画面から同じ `FlagConditionSet` を評価する経路で扱う。

遠征モックの石碑では、イベントの通常終了とスキップで保存する既存の完了フラグを、頭上の操作案内にも適用する。完了前のスロットでは案内を表示し、完了済みのスロットでは非表示にする。[遠征モック](../../Assets/Scenes/ExpeditionMock3DScene.unity)・[石碑のPlayMode試験](../../Assets/Tests/PlayMode/ExpeditionEvent3DScenePlayTests.cs)

坑道奥の[区画B](../../Assets/Scenes/StreamingAreaB3DTestScene.unity)で巻き上げ機に近づき、「調べる」を押すと、レバーが倒れて区画Bの `test.streaming.optional-chest-ready` が立つ。ゴブリン工兵の解放済みフラグも揃うと通用口が開き、回復薬の宝箱を取れる。工兵を編成に入れる必要はない。先にレバーを引いた場合は工兵長の依頼を案内する。測量を報告して戻ると、レバーは解除済みのまま通用口が開く。[遠征での入力・再訪試験](../../Assets/Tests/PlayMode/ExpeditionMock3DScenePlayTests.MineLever.cs)

レバーの状態は区画フラグから復元する。解除前のスロットに戻ると再び操作できる。閉扉のコライダーと石像に使う試験個体も複合条件に合わせて切り替え、区画の解放や未達成スロットの復元で古い個体の登録世代を失効する。回復薬の取得履歴は配置IDで記録する。取得済みのスロットでは区画を読み直しても再取得できない。[区画の切替試験](../../Assets/Tests/PlayMode/LevelStreaming3DPlayTests.cs)

## 次の周回を始める

指定したクリアイベントを `ExpeditionNextPlaythroughPanel.MarkCampaignCleared` へつなぐ。遭遇を指定する場合は `Completed` でクリアを記録する。パネルで「次の周回へ」を選んで確認すると、次周回の状態を適用し、現在のスロットへディスク保存できた時点で確定してシーンを切り替える。適用または書き込みに失敗した場合は直前の周回とクリア状態に戻る。確認後にスロットやロード状態が変わった場合は、もう一度選び直す。[パネルの実装](../../Assets/MyAsset/Runtime/UI/ExpeditionNextPlaythroughPanel.cs)

騎士の敗北が確定した時点で次周の確認を閉じる。次周の選択時と決定時にも騎士の生存と死亡状態を確認し、敗北した騎士の所持品や残高を次周へ保存しない。次周の保存が確定した後に開始シーンの読み込みだけが失敗した場合は、前の騎士を操作できなくても、同じ枠と周回の「開始シーンを開く」を選べる。[再挑戦の回帰試験](../../Assets/Tests/PlayMode/ExpeditionTitle3DPlayTests.cs)

次周の確認と[装備画面](../../Assets/MyAsset/Runtime/UI/ExpeditionLoadoutPanel3D.cs)は、画面を開いたときの枠番号、ロード世代、枠の選択世代を照合する。別の枠を経由して元の枠に戻ると選択世代が変わり、以前の操作は無効になる。同じ枠を選び直しただけなら、既に開いた画面で操作を続けられる。

次周の保存が確定した時点で旧シーンの騎士を無効にし、操作・接触や旧地点の探索記録を止める。開始シーンを開けなかった場合も旧シーンでは探索を再開せず、周回パネルの「開始シーンを開く」で再試行する。開始シーンで新しい騎士が有効になると、操作と探索記録が再開する。[場面切り替えと再開の試験](../../Assets/Tests/PlayMode/ExpeditionMock3DScenePlayTests.CycleIsolation.cs)

試作では、解放済みの召喚種、隊番号を含む通常編成とデッキ、確定した加護レベルと撃破済み配置ID、倉庫の中身を引き継ぐ。工兵を引き継いでも、通常遠征の店で[重弩を買う条件](ShopSystem.md)となる測量報告は周ごとにやり直す。Quest Machine の進捗と Dialogue System の変数は、同じ依頼や会話を次周でやり直せるよう両方とも初期化する。周回をまたぐ物語の条件は、作者が `carryGlobalFlags` に指定したゲーム側のグローバルフラグに記録する。マップローカルフラグも初期化する。周回ごとに初期化する保存項目は `IResetOnNextPlaythrough` を実装する。[保存処理](../../Assets/MyAsset/Core/Save/ExpeditionNextPlaythrough.cs)・[物語データの連携](../../Assets/Integration/PixelCrushersSaveSlotBridge.cs)

「坑道の番人」の試作シーンは、撃破後に同じ部屋を次の周回の開始地点として開き直す。本編ではエンディングのクリア通知と開始シーンを指定する。[試作シーン](../../Assets/Scenes/BossArena3DTestScene.unity)

## 現在地での保存と祭壇

[遠征メニューの「セーブ」](../../Assets/MyAsset/Runtime/UI/ExpeditionLoadoutPanel3D.Preparation.cs)は、騎士の足元の床が属する区画、位置、向きと残りのHP・MP・スタミナ・アーマーを保存する。休息や転移地点の解放は発生しない。足場がない、跳躍の予約中、はしごの使用中、区画の有効化待ち・解放中、訓練場にいる場合は保存できない。

ポーズ中も保存を押した時点で[戦闘中かどうか](../../Assets/MyAsset/Runtime/World/ExpeditionSaveSafety3D.cs)を判定する。遭遇が進行中のほか、騎士が撃った攻撃弾が飛行中でも拒否する。回復弾だけなら妨げない。条件を満たさない場合と書き込みに失敗した場合は案内を分け、成功したときだけ「現在地でセーブしました。」と表示する。

通常ロードでは[保存した区画の床](../../Assets/MyAsset/Runtime/World/ExpeditionSavePoint3D.FieldSave.cs)を確かめてから騎士を配置する。保存先の区画や床が失われた場合と、死亡時の「再挑戦」は拠点から再開する。後のオートセーブには以前の手動保存位置を残さない。[現在地・向き・残量と再挑戦の試験](../../Assets/Tests/PlayMode/ExpeditionSavePointMockPlayTests.FieldSave.cs)・[区画の読込順](../../Assets/Tests/PlayMode/ExpeditionTitle3DPlayTests.FieldSave.cs)

転移地点の祭壇では「許しを得る」、[倉庫](InventorySystem.md#祭壇の倉庫)、ファストトラベルを利用できる。[シスターの加護](SisterProgression.md)は「許しを得る」を選んだ時だけ上がる。「許しを得る」と倉庫での移動だけではファイルに書き込まない。例えば加護Lv.1で欠片1個のまま保存し、祭壇でLv.2に上げても、次の保存前に読み直すとLv.1・欠片1個に戻る。再び許しを得て保存に成功すればLv.2・欠片1個で再開する。[祭壇での操作](../../Assets/Tests/PlayMode/ExpeditionFastTravel3DPlayTests.cs)・[加護の復元](../../Assets/Tests/PlayMode/ExpeditionSavePointMockPlayTests.cs)

## セーブポイント機能

遠征の試作シーンでは入口の `SAVE` に近づき、「休息してセーブ」の案内が出たら「調べる」を押す。初期設定はキーボードの E またはゲームパッドの右ボタン（Xbox の B／PlayStation の ○）で、長押しは不要。Y／△は短押しで持ち方、長押しで武器枠を切り替える。割り当てを変更した場合は画面の案内に従う。

押してから操作を処理するまでにロードや保存枠の変更があった場合は、元の枠に戻していても保存と転移メニューの表示を取り消す。変更後の枠に保存するには、もう一度押す。工兵訓練のタイムアタック中は休息と転移が使えない。[入力・再保存の試験](../../Assets/Tests/PlayMode/ExpeditionMock3DScenePlayTests.Recovery.cs)

「休息してセーブ」で現在のスロットへの書き込みが成功すると、騎士のHP・MP・スタミナが全回復し、目印が `SAVED` に変わる。保存には通常の遠征編成、物語の進捗、現在の周回と再開地点が含まれる。休息で保存した枠の再開時は同じシーンの同じ `Save Point Id` に対応する `Resume Anchor` に騎士を配置する。[3Dセーブポイント](../../Assets/MyAsset/Runtime/World/ExpeditionSavePoint3D.cs) [試作シーン](../../Assets/Scenes/ExpeditionMock3DScene.unity)

指定区画への到達や指定遭遇の勝利では、同じスロットに現在のHP・MP・スタミナ・アーマーをオートセーブする。戦闘で消耗していれば「つづきから」でもその残量を現在の上限内で引き継ぐ。再開地点には消耗した騎士が安全に行動を始められる場所を指定する。入口で手動保存する場合は、休息による回復後の値を保存する。[オートセーブ](../../Assets/MyAsset/Runtime/World/ExpeditionAutosave3D.cs)

一覧表示は保存項目への参照を持たない `ExpeditionSlotSummary` を使う。公開中の枠は、差し替えに加えて項目の追加・置換・削除・全消去、保存日時の変更でも世代を進める。項目内の配列やオブジェクトは読み取り専用として扱い、更新時は項目単位で置き換える。旧枠の変更は後任の予約を失効させない。[枠の変更](../../Assets/MyAsset/Core/Save/SaveSlotData.cs)・[予約の失効試験](../../Assets/Tests/EditMode/ExpeditionAutosaveWriteTests.cs)

区画の到達・勝利を通知した次のフレームに、同じフレームで付与された報酬と騎士の資源を取得する。保存サービスは管理データのコピーと、Quest Machine・Dialogue Systemから取得した不変の文字列をワーカーに渡す。物語用の外側のJSONもワーカーで既存形式に組み立てる。独自の保存参加者が生のコレクションを返す場合はゲームスレッドで切り離す。ワーカーがJSONを組み立て、予約ごとの一時ファイルを書き終えると、ゲームスレッドが騎士・スロット・ロード世代を再確認する。ワーカーが同じ保存先の書き込みや削除と順序をそろえてファイルを原子的に確定し、その成功後にメモリのスロットを公開する。 依頼・会話から取得した文字列を持つ専有データは、取得後にワーカーだけがJSON化する。確定後に同じ枠の世代が進んでいれば、直後の手動保存やロードで得た状態を優先する。 拡張保存項目の値を元の型で複製できない場合は、その項目IDを記録して前のチェックポイントを保持する。

書き込み中の新しい到達や勝利は次の予約にまとめる。手動保存・ロード・削除やスロット切り替えによって失効した予約は破棄する。準備または置換が失敗した場合、以前のチェックポイントとバックアップを保持する。遠征を閉じる側は `WaitForPendingSave()` の完了後にシーンを外し、アプリ終了時は受理済みの予約を最後まで処理する。

遠征編成とデッキのプリセットは、読み取り専用の種族IDと人数を独立した配列に複製し、ワーカーに渡す。取得時のゲームスレッドではこの配列をJSONに変換しない。外部の保存項目には従来どおり複製と型の検証を行う。

### 3D遠征の敗北からの再挑戦

遠征シーンの `UIDocument` に `ExpeditionDefeat3D` を置き、騎士と同じ遠征の保存地点、タイトルシーンを指定する。登録世代を照合した騎士の死亡で「再挑戦」を表示する。選択すると、敗北時と同じスロットの有効なチェックポイントを読み直す。タイトルを先に開いて行き先を確認し、前回の遠征と管理対象の区画を閉じてから、タイトルの再開経路で新しい遠征を読み込む。騎士、敵、ボス、前試行の召喚は前回と別のシーン個体になる。保存した通常編成の選択を新しい遠征へ復元する。

再挑戦でタイトルを加算ロードするときは、旧遠征の入力を残したまま、タイトル側の EventSystem、入力モジュールと音声の起動を保留する。引き継ぎに失敗したら敗北画面で再度操作できる。旧遠征を解放したらタイトルの入力と音声を戻し、遠征のロード中は通常の開始時と同じ手順で停止する。[再挑戦と転移の入力試験](../../Assets/Tests/PlayMode/LongExpeditionTitlePlayTests.cs)

物語の保存ブリッジは登録時にシリアライザーを用意する。依頼の復元では、Quest Machine がメッセージ受信を1フレーム後、通常の依頼処理を2フレーム後に再開する。ブリッジは3フレーム後に、最新の復元を担った構成が退場していれば、その復元状態を解除する。この確認はゲームのフレーム更新で行うため、常駐の保存サービスを無効にしたまま遠征とその管理者を閉じても、次の遠征で依頼のメッセージを受け取れる。

初回の未保存枠、または開始記録だけの次周で敗北した場合は、同じ操作でタイトルのスロット選択へ戻る。未保存枠は最初から、開始記録はその周回から再開する。次周を続けて開始した場合の敗北は、読み直した遠征シーンの騎士と保存地点を使う。

保存ファイルがあり、本体と利用可能なバックアップのどちらからも再開できない場合は、敗北画面に「再挑戦」と「タイトルで枠を選ぶ」を表示する。再挑戦は同じ保存内容の読み取りをやり直す。枠選択へ戻るときは、保存ファイルと残高を変更せず、読み込めない枠を無効にする。[破損と一時的な読込失敗の回帰試験](../../Assets/Tests/PlayMode/ExpeditionTitle3DPlayTests.DefeatRecovery.cs)

引き継ぎ前にタイトルが無効になった場合は、元の遠征を保持する。遠征を閉じ始めた後にタイトルが無効になった場合は、遠征を閉じる処理を完了し、タイトルを有効にした後の明示操作で再挑戦する。

未保存の購入・売却・買い戻しはまとめて取り消す。所持品、有限在庫、拾得履歴を最後に確定したチェックポイントに戻す。通貨は保存残高に撃破報酬など取引以外の収支だけを発生順に反映し、敗北時点の基準額からその5分の1を切り捨てて一度だけ引く。保存時120、取引なしで敗北時67なら再挑戦時は54になる。同様に、回復薬3個を保存した後に67円を得て店で1個を1円で売った場合、敗北時は68円と薬2個になり、再挑戦時には54円と薬3個に戻る。[店頭での売却後の再挑戦試験](../../Assets/Tests/PlayMode/ExpeditionTitle3DPlayTests.cs)[取引の扱い](ShopSystem.md)・[残高管理](../../Assets/MyAsset/Core/Economy/CurrencyManager.cs)

保存の取得ごとに、所持品と同時点の残高を再挑戦用の候補にする。書き込み中も候補には取引以外の収支だけを反映し、ディスク確定と公開に成功した候補を採用する。失敗・取消時は候補を捨てる。敗北時に保存処理が残っていれば確定済みの残高と各候補の基準額をその時点で固定し、処理完了を待って採用額を選ぶ。これらの候補や世代はファイルに残さない。[手動保存](../../Assets/MyAsset/Core/Save/ExpeditionCheckpoint.cs)・[非同期保存](../../Assets/MyAsset/Core/Save/ExpeditionCheckpoint.Autosave.cs)

再挑戦用の残高は、保存・復元が確定した枠番号と採用したファイルの SHA-256 を組にしてメモリで保持する。バックアップを採用したときは本体の状態も記録する。敗北時の基準と、再挑戦で読める本文が違う場合は代金も罰金も書き込まず、タイトルの枠選択へ戻る。例えば薬3個を売って24を保存した後に本体が壊れ、売却前のバックアップだけが読めるときは、薬3個に20を加える処理をしない。タイトルからバックアップを通常再開した後は、それを基準に再挑戦できる。オートセーブの準備前に同じ枠のファイルが差し替えられた場合も、以前の基準での予約は破棄する。[再挑戦の回帰試験](../../Assets/Tests/EditMode/ExpeditionLaunchTests.cs)

敗北から再挑戦した騎士は、成長と装備を適用した後の最大HPで復帰する。MP・スタミナ・アーマーは保存値を各上限まで復元する。通常の「つづきから」はHPも保存値を使う。ロード通知中に騎士が再登録された場合は、現世代の成長と装備を確認してから保存量を適用する。新しい騎士を保存地点へ配置でき、対象スロットの書き込みに成功したときに再挑戦を確定する。配置や書き込みを確定できない場合は保存項目を巻き戻す。仮配置した騎士が同じ登録世代で残っていれば、位置・向きと現在のHP・MP・スタミナ・アーマーを元に戻す。再挑戦画面から同じ処理をやり直せる。読み込み中にスロットが上書きされた場合は、変更後の保存内容を維持して予約を解除し、タイトルから他のスロットを選べる。[敗北画面](../../Assets/MyAsset/Runtime/UI/ExpeditionDefeat3D.cs)・[再挑戦の保存処理](../../Assets/MyAsset/Core/Save/ExpeditionRetry.cs)

```
セーブポイント使用時:
1. HP/MP/スタミナ全回復
2. セーブデータ書き出し
3. エリア内の敵リスポーン
4. ファストトラベルメニュー表示（開通済みポイント一覧）
```

## セーブデータ構造
```csharp
[Serializable]
public class SaveDataStore
{
    public string currentSavePointId;
    public string currentAreaId;
    public int playerLevel;
    public int[] statAllocation;        // STR, DEX, INT, VIT, MND, END
    public int currency;
    public float playTime;
    public Dictionary<string, SaveData> systemData; // ISaveable.SaveIdをキーに各システムのデータ

    // ISaveable実装例:
    // - EquipmentSystem → 装備中のアイテムID
    // - InventorySystem → 所持アイテムリスト
    // - MapDataManager → 訪問済みエリア・探索率
    // - FlagManager → フラグ状態（Section2以降）
}
```

### 保存形式の版と移行

セーブファイルは版（`version`）を持つ。現在の版は `SaveDataStore.k_CurrentVersion`（1）。版の欄がないファイルは版 1 として読む。

- 版を上げるときは、前の版から次の版への変換を `ISaveFileMigration` として作り、`SaveFileMigrator.Default` に足す。変換は型に戻す前の JSON（ファイル全体）に対して、古い版から順に 1 段ずつ適用する。
- 変換した内容はメモリ上だけで使い、次に保存したときに現在の版で書き戻す。読み込みだけではファイルを書き換えない。
- 変換が例外を投げた場合は、壊れたファイルと同じく `.bak` を試す。
- 現行の `entries` の型へ変換する前に、ルートの版を読む。ゲームより新しい版のファイルは読み込まず、古い版の `.bak` にも切り替えない。そのスロットは読み込めない扱いになる。古いゲームで開いて上書きし、新しい版で増えた内容を失うことを防ぐ（2026-12-13 決定、#338）。`.bak` で再開させると、その後の保存で新しい版の内容が `.bak` からも消えるため。タイトルの要約も、本文の版が現在の版のときだけ見出しを使い、それ以外はロードと同じ検証に回す。読み込めないスロットはタイトルで空きにも再開可能にもならないため、タイトルからは上書きされない。`SaveManager` で直接そのスロットへ保存する経路は防がない。

### 依頼の保存形式を更新するとき

[遠征の固定スロット](../../Assets/Tests/PlayMode/ExpeditionStory-QuestMachine-1.2.67.json)は、Unity 6000.7.0f1、Quest Machine 1.2.67、Dialogue System 2.2.68 の遠征で作成した。手書き依頼 `test.mine-survey` を受けて目的地まで進み、工兵長への報告前に会話変数 `SentinelCover` を「岩壁」に設定した。外側のファイルは JSON で、内側の依頼は `staticQuestData` の123バイトに保存されている。この旧形式を残すため、製品を更新してもこのスロットは作り直さない。

[PlayMode の互換性試験](../../Assets/Tests/PlayMode/ExpeditionMock3DScenePlayTests.StoryMigration.cs)では、このファイルをテスト専用の保存先へコピーして読み、報告を完了して会話変数を「石柱」に変更し、別の枠に保存する。その後に元の枠を挟んで新しい枠を読み直す。元の枠では報告待ち・岩壁・工兵未加入、新しい枠では報告済み・石柱・工兵加入を確認し、二重報告も拒否されることを確かめる。

製品更新後は同じ `ExpeditionStory_FromQuestMachine1267_` を実行して比較する。更新前の製品同士での成功だけでは、[更新後の互換性](https://github.com/cushionA/Cave-Dungeon/issues/364)は未確認のままとする。

## ファストトラベル

3D遠征では訪ねた転移地点を、ゲーム全体で一意の地点IDで同じセーブスロットのフラグに記録する。配置を移動したりシーン名を変えたりするときも、既存の地点IDは維持する。保存地点ではチェックポイントと訪問フラグを同じ書き込みで確定する。転移専用の地点では、メニューを開いた時点で訪問を記録し、次に通常保存するまでメモリに保持する。[地点IDと訪問記録](../../Assets/MyAsset/Runtime/World/ExpeditionFastTravel3D.cs)

地点は有効な間だけ地点IDで登録する。調べる操作では、騎士の永続シーンと遠征が加算して利用を始めた区画で、同じIDの有効地点が一つある場合に距離を比較し、最寄りを選ぶ。外部が同じシーンパスを加算した場合や先読みだけの区画では、操作でメニューを開いたり訪問を記録したりできない。区画移動、無効化、アンロードで候補が変わる。[転移地点の登録](../../Assets/MyAsset/Runtime/World/ExpeditionFastTravelPoint3D.cs)

区画が未ロードなら先に加算ロードし、同じ遠征の区画であることと着地点の床・空きを確認してから、登録世代を保った同じ騎士を配置する。中止した場合はその転移のためにロードした区画を解放する。通常の移動がその区画を要求した場合は、そのまま通常の遷移に利用する。移動した時点の持ち物と能力値を引き継ぐ。[3Dファストトラベル](../../Assets/MyAsset/Runtime/World/ExpeditionFastTravel3D.cs)

[区画管理](../../Assets/MyAsset/Runtime/Streaming/LevelStreamingController.cs) が次周の通知元を作り直すときは、古い購読と到着待ちを解除し、新しい区画への要求から受け付ける。区画名は要求時と到着時に同じ完全パスへ解決し、短い名前と完全パスで同じ区画が二重に保存されるのを防ぐ。到着までに騎士の登録、選択中の枠、読み込み世代のいずれかが変わっていれば、訪問も保存も取り消す。[次周の試験](../../Assets/Tests/PlayMode/ExpeditionMock3DScenePlayTests.ArrivalAutosave.cs)

先読みした区画への転移が成立し、その区画が活動中のマップになった時点で、通常移動と同じ到達通知を一度送る。オートセーブ対象の区画なら、現在の資源で保存する。先読み中や中断時には通知しない。ロード済みで到達通知を送った区画に戻る場合は、ロード完了通知を再送しない。[区画の到達通知](../../Assets/MyAsset/Core/Streaming/LevelStreamingOrchestrator.cs)・[オートセーブ](../../Assets/MyAsset/Runtime/World/ExpeditionAutosave3D.cs)

```
1. SavePoint使用 → ファストトラベルメニュー表示
2. 開通済みSavePointを一覧表示
3. 選択 → LevelStreamingManager経由でエリア遷移
4. 遷移先SavePointの位置にプレイヤー配置
```

### 暁鐘遠征の到着記録

[ビルドコマンド](../../tools/build_player.py) で `--scenes long-expedition` を選ぶと、Player のコンパイル時にだけ `CAVE_LONG_EXPEDITION` を追加する。[起動シーン](../../Assets/MyAsset/Runtime/Streaming/ExpeditionBootstrap.cs) は Addressables から `LongExpeditionTitle` を開く。`--scenes expedition` と既定の起動シーンは従来どおり `ExpeditionTitle` を開き、`ExpeditionMock3D` に保存する。

[長距離試験](../../docs/reports/experiments/long-expedition-3d.md) のタイトルと野営地は専用の `LongExpedition3D` フォルダーを使う。野営地の `ExpeditionAutosave3D` に `arrivalTravel` が設定されていれば、騎士の入力が停止中でも、区画の到着通知で野営地と該当区画の転移地点を開放してから同じスロットへ保存する。転移メニューの操作には入力の再開が必要になる。各番人の区画フラグ `long-expedition.boss.defeated` が初めて立ったとき、撃破報酬・宝箱・仕掛けを含むスロットを保存する。復帰地点は野営地のまま。残った弾で騎士が死亡しても、撃破時に取得した内容の書き込みを続け、再挑戦には通常の所持金ペナルティを一度適用する。暁鐘の番人を倒しただけでは次周に進めない。第24区画で鐘を鳴らすと踏破フラグ `long-expedition.complete` が立ち、現在のスロットと周回で次周を解禁して再度保存する。旧セーブでは踏破フラグから解禁状態を復元する。到着保存が書き込み中でも撃破時・踏破時にそれぞれの内容と通貨を取得し、順に確定する。鐘の記録だけが取得や書き込みに失敗した場合、再開・再挑戦では撃破までの進行を復元し、踏破と次周解禁は含めない。[撃破と鐘の保存試験](../../Assets/Tests/PlayMode/LongExpeditionPlayTests.VictoryBoundary.cs)

保存枠の往復や再読込で古い要求は無効になる。復元中の変更は踏破に数えず、読み込みが成功したときだけ判定の基準を復元値に更新する。[到着・踏破の試験](../../Assets/Tests/PlayMode/LongExpeditionPlayTests.ArrivalAutosave.cs)

タイトルの空き枠からだけ訓練場に入る。訓練を終えるか省略して野営地へ戻ると、選んだ枠の最初の自動保存を行う。訓練場に独立した保存先や転移先はない。既存の保存枠、次周の開始データ、死亡後の再挑戦では訓練場を要求しない。[新規開始・訓練・再開](../../Assets/Tests/PlayMode/LongExpeditionTitlePlayTests.cs)

第25区画以降の任意の配達は受注・発見・報告を別々の全体フラグに記録する。先に荷物を発見した場合も報告可能。日誌の探索報酬フラグは同区画の迂回または次の番人戦の備蓄に使う。宝箱のそばの見張りと隊長は別々のマップ内討伐フラグを持ち、どちらか一方の討伐で出口を開ける区画がある。行商の残数は店舗と品目ごと、報酬箱は配置ごとに保存する。いずれも次の自動保存または野営地での手動保存に含まれる。[区画別の条件](../../docs/reports/experiments/long-expedition-chapters.md)

第48区画の潮灯は `long-expedition.tide.complete`、第72区画の投影台は `long-expedition.stars.complete` を立て、同じ枠に踏破時点の状態を保存する。旧セーブで暁鐘を鳴らしていれば第24区画の北門は開いた状態で再開する。次周への移行は任意で、物語を続ける場合は北へ歩く。[章末と再訪の試験](../../Assets/Tests/PlayMode/LongExpeditionPlayTests.Chapters.cs)

暁鐘の前後を問わず、撃破記録の取得や書き込みに失敗すると、周回欄に「未保存」と自動再保存の案内を出す。元の枠・読み込み世代・周回・騎士・保存先が有効で、騎士が生存中なら、3秒後に現在の進行を自動で保存する。失敗が続く場合も3秒空ける。保存が成功したら表示を消し、鐘の操作後は踏破記録の保存に切り替える。

踏破記録の取得中に例外が発生した場合やディスクへの書き込みに失敗した場合は、周回表示に「未保存」と「踏破記録を再保存」を表示する。周回パネルの再有効化時にも同じ野営地の自動保存の状態を参照し、保存に成功したときとロード時に失敗の記録を消す。元のスロット・読み込み世代・周回・騎士と保存先が有効なことを再確認し、現在の状態で保存する。枠の変更などで予約が取り消された場合には失敗を表示しない。[書き込み](../../Assets/MyAsset/Core/Save/ExpeditionCheckpoint.Autosave.cs)・[再試行の試験](../../Assets/Tests/PlayMode/LongExpeditionPlayTests.CompletionRetry.cs)

レバーのフラグと宝箱の識別子には区画番号を含め、隊長と番人の撃破は区画ごとに記録する。

[再開試験](../../Assets/Tests/PlayMode/LongExpeditionTitlePlayTests.cs) の復元先は野営地。転移で訪問済みの入口へ戻れる。`unloadDepartureOnTravel` が有効な場合、転移成功後に出発地点の加算区画を解放する。通常の遠征モックの設定は変更しない。

## 機能分解
| 機能名 | 説明 | テスト種別 | 優先度 |
|--------|------|-----------|--------|
| セーブデータ書出 | JSON or Binary でファイル保存 | EditMode | High |
| セーブデータ読込 | ファイルからの復元 | EditMode | High |
| HP/MP/スタミナ回復 | セーブポイント使用時の全回復 | EditMode | High |
| ファストトラベル | 開通済みポイント間の移動 | PlayMode | Medium |
| 敵リスポーン | セーブポイント使用時の敵再配置 | PlayMode | Medium |
| セーブスロット管理 | 複数セーブスロット | EditMode | Low |

## 設計メモ
- セーブ形式: JSON（開発中）→ バイナリ（リリース時）
- セーブデータのバージョニング対応（フィールド追加時の後方互換）
- 暗号化はリリース時に追加（開発中はプレーンテキスト）
