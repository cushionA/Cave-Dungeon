# 制作作業からスキルの登録漏れを調べる

2027-01-01 ・ main `e262cda3` ・ [#690](https://github.com/cushionA/Cave-Dungeon/issues/690) ・ [スキル索引](../../../.claude/skills/README.md) ・ [外部候補の初回比較](2027-01-01_external-skills.md)

白紙からマップを描くときの[区画設計](../../../.claude/skills/level-design/SKILL.md#新しいマップを描く)を補い、地形案をまとめて作る [procedural-gen](../../../.claude/skills/procedural-gen/SKILL.md) と、技・装備・個体AIの出所を調べて数値を調整する [edit-master-data](../../../.claude/skills/edit-master-data/SKILL.md) を追加した。既存の [writing-skills](../../../.claude/skills/writing-skills/SKILL.md) は Codex 側に登録がなく、両環境で使う手順に移した。

## 点検の範囲

- Git の第一親を100件（`01bf5e41`〜`e262cda3`）たどり、変更パスを、未完の Issue 20件、[制作 CLI](../../../tools/cave.py) の15操作、スキル索引と実際の登録、今後のマップ制作に照らした。
- UI の実装と UXML・USS に触れた変更は40件、戦闘・AI は34件、遠征シーン・区画定義・生成処理は26件、Data 配下の asset または `tools/master_*.py` は25件、Core の保存処理は14件。分類は重複し、同じ変更が複数に入る。スキルの利用回数は未計測。
- 既存手順で同じ目的と成果物を扱えるものは案内を補った。手元の集計に依存する `cost-report` と `compound-learn` は Claude Code 限定。明示呼び出し用の設定は維持した。

## マップを作るときの比較

**[現行と200案の経路比較図を開く](2027-01-01_reach02.html)**　手元のブラウザで開き、入口から中継門までの経路と往復区間を切り替える。[既存の旅程図と試遊ノート](long-expedition-atlas.html) では区画の出口まで含めるため、この区画は両方の測定値に88 mを加える。

[区画の設計](../../../.claude/skills/level-design/SKILL.md) は手描きの案、実寸、遮蔽、味方の通り方を一緒に検討できる。複数の地形で同じ条件を満たせるかを調べるため、[Awesome Gamedev の原版](https://github.com/gamedev-skills/awesome-gamedev-agent-skills/tree/1963ef1e45628f2e7ade9acf23ef5f2cb09c0c74/skills/disciplines/procedural-gen) を隔離導入した。版を固定した原本、付属資料2件、LICENSE と NOTICE を Git の blob ID で照合した。シードの再現、孤立の検出、複数案の分布を調べる手順を採用した。原版の一般的な接続判定に本作のレバー条件と宝箱への追加距離を加えた。[変更点とライセンス](../../../.claude/rules/_attribution.md)

**第2区画「泥の船着場」で、両レバーを経て中継門に至る距離を保ち、宝箱に寄る意味が残る回遊路を探した。** `world 泥の船着場` と `layout Assets/Scenes/LongExpedition/Reach02.unity` を照合。保存済みの対象1件で配置エラー0件。

[抽選と検査の手順](../../../.claude/skills/procedural-gen/references/long-expedition.md)に従い、プロジェクト外で [LongExpeditionRoute](../../../Assets/MyAsset/Core/Map/LongExpeditionRoute.cs) のコピーから Unity 固有の初期化属性とその名前空間を外し、試験用に区画の値を入れ替えた。`ForEachRoad` は変更していない。.NET SDK 8.0.427 で seed 0〜199 を2プロセスで生成し、全出力が一致。20 mごとの通路を双方向にたどり、位置と取得状態で幅優先探索した。負例として現行の第1レバーへの枝を外すと検査で失敗した。

| 地形 | 両レバー必須 | 宝箱も経由 | 追加 | 独立した環の数 |
|---|---:|---:|---:|---:|
| 現行 | 760 m | 840 m | 80 m | 0 |
| seed 15 | 760 m | 760 m | 0 m | 3 |
| seed 57 | 760 m | 800 m | 40 m | 2 |
| seed 196 | 760 m | 800 m | 40 m | 1 |

200案すべてで接続が異なり、両方の条件で門へ到達できた。必須経路は720〜1,360 m、宝箱経由は720〜1,400 m。103案は宝箱による追加距離がゼロだった。必須経路が現行と同じ13案に絞っても7案がゼロ。さらに回遊路があり、寄り道が40〜80 mという今回の条件を満たしたのは **57 と196の2案**。57は両レバーを通っても来た道を戻らずに済む。196は第1レバーから20 m引き返す。第2レバーでは引き返しても北へ抜けても同じ距離になる。試遊ではこの分岐での敵の射線と味方の追従を見比べたい。

数値は入口から中継門までの中心線。曲がり角を動かすと敵集団の起点や矢印も変わる。各案の実際の壁、射線、仲間の追従、宝箱の操作、帰路、カメラ、所要時間は未確認。Unity シーンの再生成や候補の適用は行っていない。手配置を保護する候補出力は [#650](https://github.com/cushionA/Cave-Dungeon/issues/650)、宝箱とレバーのプリセットは [#649](https://github.com/cushionA/Cave-Dungeon/issues/649) で追う。

## 他の制作作業で見つかったこと

| 作業 | 照合した結果と案内先 |
|---|---|
| 技・装備・個体AIの特定 | `master list --type AttackInfo --query 追尾弾 --format csv` に同名の4件。`master refs PLACEHOLDER_Bolt3D` は直接の参照元29件、参照先1件。GUID と fileID で対象行を絞り、`projectileInfo.speed` を 5.5 から 6 にする `master patch` の予定が1ファイル1項目、`applied: false` と確認できた。[マスタ管理](../../wiki/マスタデータ管理.md)を独立した入口にした。戦術の作成は [#483](https://github.com/cushionA/Cave-Dungeon/issues/483) |
| UI とセーブ | `ui --element map-close` から UXML と呼出元を確認。要素129件、ボタン41件、エラー0件。公式 `create-ui` と [UI 規約](../../../.claude/rules/game-ui.md) を案内。再訪、スロット、将来版セーブの保護は [playtest](../../../.claude/skills/playtest/SKILL.md) に集約 |
| 素材・回帰・性能 | [試験交換](../../../.claude/skills/bind-assets/SKILL.md) と [run-tests](../../../.claude/skills/run-tests/SKILL.md) を接続。`regression --base 700ba8bd --head e262cda3 --json` は新旧合わせて72件のテスト候補を抽出。実行した試験は下記。新規素材の用途別インポートは [#691](https://github.com/cushionA/Cave-Dungeon/issues/691) |
| 音声 | [遠征の出力先と音量](../../../.claude/skills/evaluate-gameplay/references/presentation.md) に、再生時のグループ割り当て、明示指定の優先、フェードと端末設定を分けて確認する手順を追加。聴感は未評価 |

Unity CLI 1.4.0 が提示した37件から、追加で5件を隔離して導入し、説明・手順と現行実装を照合した。`craft-game-floors` は遊べる状態の仕上げ、`initialize-ai-navigation` は NavMesh、`optimize-text-mesh-pro` は TMP が対象。本作の区画生成、移動処理、UI Toolkit で使う場面を確認できなかった。`route-audio-to-mixer-groups` はシーンの音源を分類するため、再生時に出力先を決める遠征では既存の確認手順を使う。`optimize-audio` はインポートと対象機器での計測時に再検討する。公式の常設は9件を維持した。

## 登録と試験

- Codex の `skills/list` で隔離先の原版1件と公式5件を認識。検証後は両方とも0件に戻した。本体では共通21件と公式9件の計30件を認識、読込エラー0件。Claude Code は共有リンクと定義を照合し、クライアント上での自動選択は未確認。
- 比較図は現行を含む201件の通路と402件の最短経路について、図の座標、接続、取得地点、距離、重複する区間を元の計算結果と照合。Node.js で絞り込み、候補送りと経由地点の切り替えを検査した。
- [登録のテスト](../../../tools/test_check_reference_links.py) で共通の索引、[セットアップ](../../../scripts/setup-unity-skills.sh)、相対リンク、定義名を照合する。今後の追加で一方だけ抜けると検知できる。
- Python のテスト419件、`cave.py check` の10項目、機能経路476件の参照、ビルド前の検証スクリプトは合格。文書の参照検査はエラー0件。既存の SaveManager と AttackMotionData の実装変更について要確認が各1件残る。
- Unity 6000.7.0f1、`/workspace/Cave-Dungeon` の既存データで EditMode 34/34、PlayMode 9/9 が成功。地形候補の比較とは独立して実行した。Unity 7 は未検証。

| モード | 実行フィルタ |
|---|---|
| EditMode | `Integration_LongExpeditionRouteTests;ExpeditionWorldCatalogTests;ExpeditionAudioPlayerTests;AttackTargetAuthoringTests;AttackExecutionSettingsTests` |
| PlayMode | `FirstReach_Minimap_;FirstReach_CaptainDefeated_;SecondReach_TwoInteractions_;SecondReach_GuideAndSisterPrompt_;MineLever_PullBeforeSurvey;TitleAudio_ThreeIndependentSliders;SoundEffectsVolume_UpdatesPlaying;MusicAndAmbienceVolumes_Preserve;DirectCamp_FutureSaveSurvives` |
