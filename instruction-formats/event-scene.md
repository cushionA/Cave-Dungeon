# Event Scene 指示フォーマット（3D）

3Dのイベント（ムービー）の設計書を書くためのフォーマット。AI が `/create-event` でこの形式の設計書を書き、人間が Unity で専用シーンと Timeline を組み立てる。Timeline の新規作成・照合には [JSON 指示を使う制作手順](../docs/wiki/演出制作.md) がある。シーンへの配役や接続は Unity で行う。

## 現行のイベントの仕組み

### 入口（探索シーン側）

- `ExpeditionEventEntry3D` がイベントを始める。調べる操作などから `Play()` が呼ばれると、次の順に進む。
  1. 騎士が生きていて、プレイヤー操作（`Player` の操作マップ）が有効で、まだ再生済みでないことを確かめる
  2. プレイヤー操作を止め、`eventScenePath` の専用シーンを加算ロードする
  3. 探索用のカメラを止め、専用シーンの `ExpeditionEventPlayback3D` に再生を任せる
  4. 再生が終わると、`completionFlag` を立てて専用シーンを外し、操作とカメラを戻す
- 専用シーンは、ビルド設定のシーン一覧か、遠征のシーンカタログ（`ExpeditionSceneLoading` の `s_CatalogPaths` と Addressables の `Expedition_Scenes` グループ）のどちらかに登録する。どちらにもないシーンは読み込まない。
- `completionFlag` はグローバルフラグとして保存される。空にすると、そのシーンにいる間だけ再生済みになる。
- きっかけは今のところ `NpcInteraction3D` の調べる操作だけ。`onInteracted` から `ExpeditionEventEntry3D.Play` を呼ぶ。再生済みになると、入口の `NpcInteraction3D` は無効になる。
- 再生前だけ出す目印は `ExpeditionFlagState3D`（フラグの条件で物体の有効・無効を切り替える）で出し分ける。

### 再生（専用シーン側）

- 専用シーンのルートに、`ExpeditionEventPlayback3D` を付けたオブジェクトをちょうど1つ置く。
- そこに `PlayableDirector`（Timeline を設定）と、イベント用のカメラを割り当てる。カメラは無効の状態で置き、再生中だけ有効になる。
- 同じオブジェクトに `UIDocument` があれば、スキップボタンを出す。
- 終了の合図は、Timeline のシグナルを `SignalReceiver` で受けて `ExpeditionEventPlayback3D.Finish` を呼ぶか、Timeline の再生が止まること。
- `ExpeditionEventPlayback3D` の `roles` に役ごとの設定を書く。`role`（役名）、`sceneActor`（専用シーンに置いたキャラ。騎士とシスターは空）、`standPoint`（立ち位置）、`endPoint`（終了後の位置。空なら開始前の位置）、`cancelWhenAbsent`（不在ならイベントを始めない）。
- 探索シーンの `ExpeditionEventEntry3D` に騎士とシスター（`knight` / `sister`）を割り当てる。消滅中のシスターは不在として扱う。
- キャラクターは `CharacterMotionTrack`（`role` に役名）と `CharacterMotionClip`（`motionName` にモーション一覧の名前）で動かす。クリップの開始で再生し、ループするモーションはクリップの終わりで止める。名前や役が見つからないときは警告を出し、イベントは続ける。終了・スキップでは、イベントで始めたモーションをすべて止めてから位置を戻す。
- `PlayableDirector` は `ExpeditionEventPlayback3D` と同じオブジェクトか、その子に置く。
- 同じ部屋（シーン）で遭遇戦が進行している間は、入口の `Play` は何もしない。
- 専用シーンは探索シーンに重ねて読み込むため、イベントの一式は探索の範囲と重ならない場所にまとめる（現行の例は高さ150）。

- 会話・イベント中もゲームの時間は止めない（2026-12-07 決定）。戦闘の途中の場面はムービーにせず、遭遇に付ける `EncounterCues3D` で見せる。きっかけ（経過秒数・残りの敵の数・体力の割合・ボスの段階・フラグ）ごとに、操作を止めない台詞（`CombatLineDisplay3D`。文章は会話と同じデータベースに置き、会話タイトルとエントリ ID で指定）・モーション・救援の登場（演出用オブジェクトを有効にし、画面外なら `EdgeDirectionMarker3D` が画面端に方向を示す）・効果音を並べる。同じきっかけは1回の挑戦で一度だけ出し、遭遇が終われば止める（救援の登場は、合図の前に無効だったオブジェクトだけを無効に戻す）。フラグのきっかけは、遭遇の開始前に立っていれば開始直後に出る。
- Timeline から会話を始めるときは、Dialogue System の Timeline 連携（`USE_TIMELINE`）は使わず、シグナルで自前の `ExpeditionEventConversation3D` を呼ぶ（#352）。再生オブジェクトに `ExpeditionEventConversation3D` を付け、Signal トラックのシグナルを `SignalReceiver` で受けて `StartConversation(<会話タイトル>)` を呼ぶ。話し手・聞き手は `actorRole`・`conversantRole` に役名で設定する（話し手の既定は `knight`）。
  - 会話の間は Timeline を止め、会話が終われば続きから再開する。会話の時間は Timeline の長さに含めない。
  - スキップやイベントの終了では、進行中の会話も終える。
  - この部品で始めた会話では、騎士と相手を向き合わせない（立ち位置と向きは Timeline の演出に任せる）。会話が終わっても、操作はイベントの終了まで戻らない（入口がイベントの間プレイヤー入力を止めているため）。

## 規約

- 登録済みのキャラクター（`CharacterActor3D`）は、Timeline 標準の Animation トラックで動かさない。キャラクターの姿勢は `CharacterAnimationController` が合成するため、標準トラックとぶつかる（#348）。モーションクリップを使う。
- 門・カメラなど、キャラクター以外の小道具は Animation トラックで動かしてよい。
- イベントに登場するキャラクターは `CharacterActor3D` を付けて登録する。騎士とシスターは代役を置かず、探索中の本人を使う（#348）。
- モーションはイベントごとに作らない。キャラごとの一覧の名前で指定し、一覧にない動きだけ追加する（#347）。
- 台詞は Dialogue System の会話として書く。文章の置き場所を分けない。

## フォーマット

````markdown
# Event: <event_id>

## Meta
- name: <イベントの表示名>
- scene: <専用シーンのパス（例: Assets/Scenes/<Name>.unity）>
- registration: <catalog | build_settings>
- completion_flag: <グローバルフラグ名 | none>
- skippable: <true | false>
- duration: <Timeline の長さ（秒）>
- end: <signal:<秒> | timeline_end>
- status: <draft | approved | built>

## Trigger
- type: <interact>
- entrance: <探索シーン上の入口オブジェクト名>
- scene: <入口を置く探索シーンのパス>
- prompt: <調べる操作の表示文>
- radius: <m>
- markers: <再生前だけ表示する物体 | none>
- requires: <前提のフラグ | none>

## Cast
- <役名>:
  - source: <exploration | prefab:<Prefabのパス>>
  - mark: <立ち位置の地点名>
  - end_mark: <終了後の地点名 | none>
  - absent: <continue | cancel>
  - note: <見た目・装備などの補足>

## Props
- <オブジェクト名>: <役割と動き>

## Shots

### <連番>
- time: <開始秒>-<終了秒>
- target: <役名 | 地点名 | 小道具名>
- framing: <wide | medium | close>
- move: <stay | cut | pan | dolly>
- note: <画角・高さなどの補足>

## Timeline

| トラック | 種類 | 対象 | 内容 |
|---|---|---|---|
| <トラック名> | <animation | motion | signal | activation | audio> | <対象> | <時刻と動き> |

## Dialogue
- conversation: <Dialogue System の会話タイトル | none>
- database: <データベースアセットのパス>
- actors: <役名 = Dialogue System のアクター名, ...>
- start: <会話を始める時刻（その時刻に `StartConversation` を呼ぶシグナルを置く）>
- roles: <話し手の役名（既定 knight）>, <聞き手の役名 | 空>

### <連番>
- speaker: <役名>
- listener: <役名>
- text: "<台詞>"
- sequence: <Motion(<名前>, speaker) など | Delay(<秒>)>

## Build Checklist
- [ ] <人間が Unity で行う作業>
````

### 項目の説明

#### Meta

| 項目 | 説明 |
|---|---|
| event_id | 小文字とハイフンの識別子。設計書のファイル名（`designs/events/<event_id>.md`）にも使う |
| scene | 加算ロードする専用シーン |
| registration | `catalog`: 遠征のシーンカタログに登録する。`build_settings`: ビルド設定のシーン一覧に登録する |
| completion_flag | 再生済みを保存するグローバルフラグ。`none` ならシーン内でだけ覚える |
| skippable | `true` なら再生オブジェクトに `UIDocument` を付けてスキップボタンを出す |
| duration | Timeline の長さ。固定長にする |
| end | `signal:<秒>`: その時刻のシグナルで `Finish` を呼ぶ。`timeline_end`: Timeline の再生が止まったら終える |
| status | `draft`（設計中）/ `approved`（承認済み）/ `built`（Unity で組み立て済み） |

#### Trigger

| 項目 | 説明 |
|---|---|
| type | `interact`: `NpcInteraction3D` の調べる操作。ほかのきっかけ（範囲に入る、フラグの変化など）は部品がまだないため、使う場合は別に起票する |
| entrance | `NpcInteraction3D`・`ExpeditionEventEntry3D`（・`ExpeditionFlagState3D`）を付けるオブジェクト |
| markers | 再生前だけ表示する目印。`ExpeditionFlagState3D` の `activeWhenUnmet` に入れる |
| requires | このフラグが立つまでイベントを出さない場合に書く |

#### Cast

| 項目 | 説明 |
|---|---|
| 役名 | 小文字の英字。騎士は `knight`、シスターは `sister` |
| source | `exploration`: 探索中の本人（騎士とシスター）。`prefab:<パス>`: 専用シーンに置く Prefab。どちらも `CharacterActor3D` で登録する |
| mark | イベントの立ち位置。専用シーン内に地点のオブジェクトを置く |
| end_mark | `exploration` の役だけ。終了・スキップ後の位置。`none` ならイベント開始前の位置 |
| absent | その役が不在（シスターの消滅中など）のとき。`continue`: その役のトラックを何もしないまま続ける。`cancel`: イベントを始めない |

#### Shots

| 項目 | 説明 |
|---|---|
| framing | `wide`: 場所全体 / `medium`: 人物の上半身 / `close`: 顔や小道具の寄り |
| move | `stay`: 固定 / `cut`: 前のショットから切り替え / `pan`: 向きを回す / `dolly`: 位置を動かす |

カメラはキャラクターではないため、Animation トラックで動かしてよい。

#### Timeline の種類

| 種類 | 説明 |
|---|---|
| animation | Timeline 標準の Animation トラック。小道具とカメラだけに使う |
| motion | キャラクターのモーションクリップ（`CharacterMotionTrack` / `CharacterMotionClip`）。役名とモーションの名前（例: `bow`）を書く |
| signal | シグナル。終了の合図（`Finish`）や会話の開始（`StartConversation`）などに使う |
| activation | 物体の表示・非表示 |
| audio | 効果音・BGM |

#### Dialogue

- `conversation` は `Events/<event_id>` のように、イベントの会話だと分かるタイトルにする。
- `sequence` のモーション指定は #347 のコマンドを使う（例: `Motion(bow, speaker)`）。ループするモーションは `MotionStop(speaker)` で止める。
- 台詞のないイベントは `conversation: none` にして、以下を省く。

#### Build Checklist

人間が Unity で組み立てる手順を、確認できる単位のチェックリストで書く。少なくとも次を含める。

- 専用シーンの作成と登録（`registration` に合わせる）
- 再生オブジェクト（`ExpeditionEventPlayback3D`・`PlayableDirector`・カメラ・必要なら `UIDocument`）の設置
- Timeline の作成と、トラックのバインド（キャラクターは `CharacterMotionTrack` の `role`、小道具とカメラは Animation トラック）
- `roles` の設定（立ち位置・終了後の位置・不在時の扱い）と、入口への騎士・シスターの割り当て
- 終了の合図（`SignalReceiver` → `Finish`）
- 台詞があれば、`ExpeditionEventConversation3D` の設置（`actorRole`・`conversantRole`）と、会話を始めるシグナル（`SignalReceiver` → `StartConversation`、引数に会話タイトル）
- 探索シーンの入口（`NpcInteraction3D` の `onInteracted` → `ExpeditionEventEntry3D.Play`、`eventScenePath`、`completionFlag`、目印）
- 動作確認（台詞があれば、決めた時刻に会話が始まり、会話の間は Timeline が止まり、終わると続きから進む。会話の途中のスキップで会話も終わる。最後まで再生して探索に戻る、スキップで戻る、再生済みのあと入口が無効になる、戻ったあと騎士とシスターが終了後の位置にいてループのモーションが止まっている）

## 記入例

[封印の門が開く](../designs/events/mock-mine-seal-opens.md)（`ExpeditionEvent3DScene`）を書き起こしたもの。騎士が祈る台詞なしのイベントで、[Timeline の指示例](../designs/events/mock-mine-seal-opens.timeline.json) がある。

## 注意事項

- ユーザーが書いた台詞や地の文は変えない。
- 登場キャラクターを勝手に足したり減らしたりしない。
- 未実装の部品に頼る項目は、設計書の該当箇所にイシュー番号を書いておく。組み立ての時点で使えない場合は、人間がその部分を後回しにできるようにする。
- 実在しない部品や手順を書かない。新しい部品が必要なら、設計書に書いたうえでイシューを起票する。
