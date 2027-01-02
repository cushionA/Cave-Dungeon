# 部屋の個性を攻略の違いで確かめる

2027-01-01 ・ [#690](https://github.com/cushionA/Cave-Dungeon/issues/690) ・ [経路と起爆位置を切り替える比較図](2027-01-01_room-identity.html) ・ [全72区画の照合表](2027-01-01_room-identity.csv)

**第33区画では日誌を探して戦闘を避け、第34区画では戦う場所を選べる。** 同じ地域にある二つの回遊路を比べた。新しい敵を増やさずにこの違いを伝えるには、選ぶ前の手掛かりと選んだ後の通知を両方残す必要がある。第38区画では、仕掛けを見つけやすそうな位置へ移すと、対象が出現する前に火薬を使い切れた。

[Claude Game Skills の固定版](https://github.com/Xyloforge/claude-game-skills/blob/e5ef9c2359c6b04d28d4f4e09933169a6f249cf6/skills/game-detail-bar/genres/roguelite-runs.md) の Run structure、Rooms with identity、Testing を既存のマップ制作と比較した。MIT、[Copyright 2026 Xyloforge](https://github.com/Xyloforge/claude-game-skills/blob/e5ef9c2359c6b04d28d4f4e09933169a6f249cf6/LICENSE)。原文やサンプル実装は同梱せず、本作の[部屋ごとの設計](../../../.claude/skills/level-design/references/room-identity.md)、[候補生成](../../../.claude/skills/procedural-gen/SKILL.md)、[試遊評価](../../../.claude/skills/evaluate-gameplay/SKILL.md)に反映した。Codex は `.agents/skills` の既存のリンクから読む。

## 同じ課題で比べたこと

`e262cda3` と今回の追記前の作業ツリーで、読み取り専用の2担当が個別に同じ2問を解いた。共通資料は `level-design`、遭遇資料、区画定義・生成処理・ランタイム、保存シーンと試験定義。シェルは両者とも計8回。片方にだけ、装飾を隠した比較、敵と地形の入れ替え、予告から使用後までの位置・状態の照合を追加した。両者の提案を得てから、下記の集計と Unity 試験で確かめた。

| 課題 | 現行の手順 | 追加観点を使った手順 |
|---|---|---|
| 33と34の繰り返し感を減らす | 探索量と交戦場所の選択を区別。見張りの案内を早める | 同じ提案に加え、分岐ごとの守備の差と取り忘れ時の戻りに着目。外見を隠しても目的が分かるかを確認 |
| 38の起爆レバーだけ案内横へ動かす | 出現距離から移設を見送り、矢印を提案。引き返した場合は状態が違う可能性を指摘 | 同じ見送り。走査間隔、起爆できる陣営、一度しか使えない点、失敗後の通常戦を確認。案内文の変更を提案 |

結論は2問とも一致した。どちらも案内を移すと撃破直後の通知が消えることや、中間位置で操作範囲の端だけ失敗することまでは示していない。実機能の比較でこの二点が分かったため、確認手順に加えた。1組の比較で一般的な優劣や人の楽しさは判定できない。

## 形と目的を切り分ける

[区画定義](../../../Assets/MyAsset/Core/Map/LongExpeditionRoute.cs) の `ForEachRoad` をプロジェクト外の .NET 8 で実行した。Unity 固有の初期化属性と名前空間だけを外し、20 mごとの接続を双方向に展開。入口と次のマスをつなぎ、現在地・レバー2本・宝箱の状態を幅優先探索した。[既存の壁と通路の試験](../../../Assets/Tests/EditMode/Integration_LongExpeditionRouteTests.cs)と同じ終点に延ばすと、各章の必須経路と全経由の合計6値が一致した。

- 72区画の通路の接続は全て異なる。保存シーンの `Seal` と `Victory gate` がどの物体を閉じるか、条件の全一致・いずれか、対象フラグを照合した。出口の柵は隊長のみ42、隊長または日誌6、隊長または見張り6、番人18。章末の仕掛けはこの柵の先にある。
- `Hidden record` がある24区画のうち日誌で隊長を避けられるのは6区画。`lookout` の登録も24区画で、代わりに倒して通れるのは6区画。第35区画で実際に日誌を読み、見張りを倒しても柵は閉じたまま。隊長撃破で開いた。第27区画の日誌は次の第28区画で火薬を解放した。
- `python3 -B tools/cave.py master ai --query Reach34` は空配列。`OrdinaryEnemySpawner3D.spawnPoints` と pose、Prefab を照合すると、見張りと隊長は同じ Prefab で別の ID だった。第25〜72区画でレバーが一つで足りる24区画は、前半だけ守備隊の登録がないものと後半だけないものが12件ずつ。両方が必要な24区画では両地点に登録があった。配置数は `patrol-02`、`patrol-06` と各枝番の数。実際に交戦する人数は別途測る。

| 区画 | 中継門までの最短 | 両レバーと宝箱を経由 | 攻略上の差 |
|---|---:|---:|---|
| 33　沈都の屋根道 | 800 m | 920 m | 一方で中継門が開く。両方を操作して日誌を読むと西側から隊長を避けられる。守備の登録は前半0、後半2 |
| 34　魚市場の水路 | 1,000 m | 1,000 m | 両方が必要。宝箱側の見張りで出口を開けても中継門は開かない。前半2、後半4。中継門から前半のレバーに戻る中心線は片道700 m |

第34区画の見張りを倒した後、宝箱が有効なまま出口が開き、中継門は一つ目の操作で閉じたまま、二つ目で開いた。再入場でも両方が開いていた。最短距離に差がなくても誰と戦うかが違うため、[第2区画の寄り道の条件](2027-01-01_skill-coverage.md)を一律に適用しない。

## 案内を早めると何が消えるか

第34区画の入口には既に目的の表示がある。見張り付近の `Outpost` は未撃破時の攻略方法と撃破後の通知を兼ねる。区画内 XZ （単位 m）で現行 (−7, 140)、分岐 (−60, 140) に移す案、現行を残して分岐に未撃破時だけの予告を足す案を比較した。配置変更は PlayMode 中のみ。

| [HUD](../../../Assets/MyAsset/Runtime/UI/ExpeditionHud3D.cs) の案内 | 入口 | 分岐の10 m手前・分岐 | 見張りの位置 | 同じ位置で撃破後 | 分岐へ戻った時 |
|---|---|---|---|---|---|
| 現行 | 目標 | なし | 倒すと開く | 開いた | なし |
| 移設 | 目標 | 倒すと開く | なし | なし | 開いた |
| 予告を追加 | 目標 | 倒すと開く | 倒すと開く | 開いた | なし |

各案で同じ8地点・時点を1回ずつ確認。`hud-mine-guide` の表示状態と文言を読み、[周辺案内](../../../Assets/MyAsset/Runtime/World/ExpeditionFlagState3D.cs)とも照合した。予告の追加は二つの表示を両立した。分岐の目印だけで十分か、繰り返し表示が煩わしいかは初見試遊に残す。

## 危険物を操作範囲の端から試す

第37区画は火薬を直接狙える。第38区画はそれに加えて一回限りの起爆レバーがある。隊長は (0, 400) を中心に19 mで出現判定、消滅は28.5 mを超えた時、走査間隔は0.15秒。レバーは X=−5、操作半径2.5 m。両レバーで中継門を開け、同行者を外し、騎士を指定位置に置いて0.45秒後に操作した。各行は独立した開始から3回。起爆は全18回で成功し、火薬2個を消費した。

| レバーのZ | 初回、0.75 m手前 | 初回、2.40 m手前 | Z388で隊長を出してから0.75 m手前に戻る |
|---|---:|---:|---:|
| 388 現行 | 3/3 | 3/3 | 未実施 |
| 384 中間 | 3/3 | 0/3 | 未実施 |
| 377 案内横 | 0/3 | 未実施 | 3/3 |

表は**爆破で隊長を倒して出口が開いた回数**。Z384での隊長出現点までの水平距離はそれぞれ約17.48 m、19.07 m。Z377の同じ位置でも出現済みなら消滅範囲を超えない。失敗6回は火薬を再使用できず、試験用の撃破処理で隊長を倒すと出口が開いた。手動戦の難しさや、通常の歩行での発見率は未計測。

## 採用範囲と再検証

- **採用**　地形と敵の配置を一緒に比較する。通行目的と任意報酬、初回と再接近、操作範囲の端、予告と結果を分ける。発動した回数と、目的を達成した回数を併記する。
- **本作向けに限定**　[火薬](../../../Assets/MyAsset/Runtime/Combat/ExplosiveProp3D.cs)は起爆者の陣営、物理空間、範囲で対象が変わる。[戦闘試験](../../../Assets/Tests/PlayMode/SpatialCombat3DPlayTests.ExplosiveProps.cs)では敵の近接攻撃で起爆できず、遮蔽物は攻撃を止めても爆風を止めなかった。第4区画の援軍は番人の段階変化で確認した。全陣営に当たる罠、増援を止める巣、落下後の自動復帰、破壊報酬はこの遠征で成立する証拠がなく、常設の作成手順から外した。
- **実施環境**　`/workspace/Cave-Dungeon`、Unity 6000.7.0f1、CLI 1.4.0、`scripts/run-unity-tests.sh`。EditMode 22/22、PlayMode 42/42（既存19、比較用23）。比較用は既存の [遠征試験](../../../Assets/Tests/PlayMode/LongExpeditionPlayTests.Tactics.cs) と同じ隔離セーブ・ロード・操作補助を使用。位置を指定する試験で、入力からの全行程や人の理解は未確認。比較用の一時テストは試験後に取り外した。シーンやゲーム仕様は変更していない。

<details>
<summary>最終実行のフィルター</summary>

```text
EditMode
Integration_LongExpeditionRouteTests;LongExpedition_EachReach_HasPlayableContentAndReciprocalLinks;LongExpedition_BossPhases_ActivateEachRegisteredGuardOnce

PlayMode
Identity690_;Tactics_LogbookLets;Tactics_KillCache;Tactics_FuseChains;Tactics_ReadingPrevious;Chapters_SecondBranchFirst;ExplosiveMelee3D_;ExplosiveChain3D_Melee;ExplosiveProjectile3D_;AuthoredChain_;FirstReach_Minimap_;SecondReach_TwoInteractions_;FourthReach_KnightSword;SecondReach_GuideAndSisterPrompt_
```

</details>
