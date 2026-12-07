# 将来タスク（移行済み）

後で対応するタスクは、2026-12-07 から [GitHub Issues](https://github.com/cushionA/Cave-Dungeon/issues) で管理する。起票・タグ・完了の規約は [イシュー運用](../.claude/rules/issue-workflow.md) を参照する。このファイルには新しい項目を追加しない。

移行直前の内容（完了済みの項目と経緯を含む）は [移行時点のファイル](https://github.com/cushionA/Cave-Dungeon/blob/00c3ce1c4e125e768d9bab38caf732647e2cb6fb/docs/FUTURE_TASKS.md) に残っている。以下の行番号はそのファイルの行番号。

## 未完だった項目の移行先

### 3D遠征のアイテム・経済・進行条件（2026-11-28）

| 行 | 旧項目 | 移行先 |
|---|---|---|
| L59 | アイテム配置と拾得 | [#325](https://github.com/cushionA/Cave-Dungeon/issues/325)（鍵アイテムの残り） |
| L64 | 敵撃破時のドロップ | 移行せず（3経路すべて実行テスト済み） |
| L68 | ショップの購入・売却 | [#326](https://github.com/cushionA/Cave-Dungeon/issues/326)（売却の実行確認だけが残る） |
| L72 | フラグ条件とシーンの連動 | 移行せず（4経路すべて実行テスト済み） |

### 3D化前のデータフロー整合（2026-10-26）

| 行 | 旧項目 | 移行先 |
|---|---|---|
| L160 | 監査修正のUnity検証 | [#326](https://github.com/cushionA/Cave-Dungeon/issues/326) |
| L165 | AIの必要MP/SPの単位を統一（AI-08） | [#314](https://github.com/cushionA/Cave-Dungeon/issues/314) |
| L170 | 未接続入力・serialized設定の契約を整理 | [#312](https://github.com/cushionA/Cave-Dungeon/issues/312) |
| L175 | 装備snapshotとcallback再入の契約（STATS-04/05） | [#316](https://github.com/cushionA/Cave-Dungeon/issues/316) |
| L180 | Jobs導入前にNative借用寿命を定義 | [#334](https://github.com/cushionA/Cave-Dungeon/issues/334) |
| L197 | 標的・行動ルールの発動確率（AI-05） | [#313](https://github.com/cushionA/Cave-Dungeon/issues/313) |
| L202 | 3Dで評価できない戦術条件（AI-09） | [#315](https://github.com/cushionA/Cave-Dungeon/issues/315) |
| L218 | AI一括判定の規模別性能を計測 | [#335](https://github.com/cushionA/Cave-Dungeon/issues/335) |
| L225 | キャラAIの判断データフローと地形行動を統合 | [#327](https://github.com/cushionA/Cave-Dungeon/issues/327) |
| L300 | DF-02 装備変更→SoA書き戻し | [#311](https://github.com/cushionA/Cave-Dungeon/issues/311)（重量と持ち方の残り） |
| L311 | DF-03 通常攻撃・魔法の威力入力契約 | [#310](https://github.com/cushionA/Cave-Dungeon/issues/310) |
| L340 | DF-07 シミュレーションの更新段階 | [#330](https://github.com/cushionA/Cave-Dungeon/issues/330) |
| L356 | DF-09 ゲーム通知からAI用イベント | [#331](https://github.com/cushionA/Cave-Dungeon/issues/331) |
| L362 | DF-10 判断器へ渡す共通観測Context | [#332](https://github.com/cushionA/Cave-Dungeon/issues/332)（地形・知覚・イベント履歴の残り） |
| L378 | DF-12 行動照会の所有者別索引 | [#333](https://github.com/cushionA/Cave-Dungeon/issues/333) |
| L384 | DF-13 シスターの被弾・バリア・消滅状態 | [#317](https://github.com/cushionA/Cave-Dungeon/issues/317) |

### 3DのAIと指揮のデータフロー

| 行 | 旧項目 | 移行先 |
|---|---|---|
| L396 | 3D個体の共有観測と判断を接続する | 移行せず（26経路すべて実行テスト済み） |
| L398 | 3Dの指揮・任務・陣形を接続する | [#326](https://github.com/cushionA/Cave-Dungeon/issues/326)（コンパイル確認までの5経路） |

機能DBへの経路の取り込みは `python tools/feature-db.py import-call-paths --file designs/call-paths.json --create-missing-features` で行う。

### Runtime橋渡し・飛翔体・設計改善

| 行 | 旧項目 | 移行先 |
|---|---|---|
| L467 | Audio | 移行せず（遠征の音声チャンネルと攻撃演出の音がある） |
| L471 | VFX/エフェクト | 移行せず（被弾エフェクトのプールなど、演出の仕組みがある） |
| L475 | StatusEffect表示 | [#326](https://github.com/cushionA/Cave-Dungeon/issues/326)（アイコン表示の実行確認だけが残る） |
| L523 | 出現・移動開始遅延（二分化） | [#329](https://github.com/cushionA/Cave-Dungeon/issues/329) |
| L532 | 弾丸スポーン位置（アンカー統合） | [#329](https://github.com/cushionA/Cave-Dungeon/issues/329) |
| L561 | Event/Dialog | 移行せず（3Dのイベントシーンと会話・依頼の連携がある） |
| L605 | DamageReceiver `_actionArmorConsumed` | 移行せず（該当するフィールドがなくなった） |
| L611 | AnimationBridge の浮動小数点 dirty 判定 | [#336](https://github.com/cushionA/Cave-Dungeon/issues/336) |
| L702 | BossPhaseManager の `invincibleTime` | 移行せず（3Dのボス戦でフェーズ移行時の無敵に接続済み） |

### 統合待ち・UI / QoL・セーブ

| 行 | 旧項目 | 移行先 |
|---|---|---|
| L901 | 本編のセーブ開始・再開を配線する | [#328](https://github.com/cushionA/Cave-Dungeon/issues/328) |
| L920 | ポーズ ↔ `Time.timeScale` 連動ポリシー | [#337](https://github.com/cushionA/Cave-Dungeon/issues/337) |
| L924 | マップピン / ミニマップ | [#337](https://github.com/cushionA/Cave-Dungeon/issues/337) |
| L925 | インベントリの並び替え / お気に入り / カテゴリフィルタ | [#337](https://github.com/cushionA/Cave-Dungeon/issues/337) |
| L927 | ショップの買戻し機能 | [#337](https://github.com/cushionA/Cave-Dungeon/issues/337) |
| L931 | オートセーブ | 移行せず（区画の読み込み・番人戦の勝利で保存する仕組みがある） |
| L932 | スロットメタデータ | [#338](https://github.com/cushionA/Cave-Dungeon/issues/338) |
| L933 | バージョンマイグレーションレイヤー | [#338](https://github.com/cushionA/Cave-Dungeon/issues/338) |

### 開発環境

| 行 | 旧項目 | 移行先 |
|---|---|---|
| L952 | security-patterns.json の False Positive 抑止 | [#342](https://github.com/cushionA/Cave-Dungeon/issues/342) |
| L964 | TDD-Guard Spike モードの解除忘れ対策 | [#343](https://github.com/cushionA/Cave-Dungeon/issues/343) |
| L982 | P15-T5 `/model opusplan` デフォルト化 | [#339](https://github.com/cushionA/Cave-Dungeon/issues/339) |
| L988 | P15-T6 環境変数による thinking 制限 | [#339](https://github.com/cushionA/Cave-Dungeon/issues/339) |
| L994 | P15-T8 1 週間コスト計測 | [#339](https://github.com/cushionA/Cave-Dungeon/issues/339) |
| L999 | P15-T2 拡張: stop-cost-log.sh の実 token / cost 捕捉 | [#339](https://github.com/cushionA/Cave-Dungeon/issues/339) |
| L1007 | P12-T7 既存 PR 3 本でリトロスペクト試験 | [#340](https://github.com/cushionA/Cave-Dungeon/issues/340) |
| L1012 | Phase 12 Opus model 使用許可確認 | 移行せず（2026-04-25 に確認済みと記載） |
| L1036〜L1043 | 残作業（実時間タスクのみ） | [#344](https://github.com/cushionA/Cave-Dungeon/issues/344)（P15-T8・P12-T7・TDD-Guard は上記の各イシュー） |
| L1051 | P14-T2/T3 拡張: Stryker .NET 実環境検証 | [#341](https://github.com/cushionA/Cave-Dungeon/issues/341) |
| L1061 | P14-T5 拡張: create-feature に MUTATION_TESTING 統合 | [#341](https://github.com/cushionA/Cave-Dungeon/issues/341) |
| L1073 | WallKick PlayMode 結合テスト 3 件 failure | 移行せず（旧2Dのテストとともに撤去済み） |

## 移行時に追加したイシュー

移行時の調査で見つかった課題と、旧ファイルに項目がないまま参照されていた予定を起票した。

| イシュー | 内容 |
|---|---|
| [#318](https://github.com/cushionA/Cave-Dungeon/issues/318) | リリース前の仮素材検査が `PLACEHOLDER_` で始まるファイルを検出しない |
| [#319](https://github.com/cushionA/Cave-Dungeon/issues/319) | 差し替え待ちの素材一覧をリポジトリで共有する |
| [#320](https://github.com/cushionA/Cave-Dungeon/issues/320) | 仮素材の目印を一つに決め、規約と実装を揃える |
| [#321](https://github.com/cushionA/Cave-Dungeon/issues/321) | 召喚魔物の見た目を、骨入りのモデルとAnimatorに対応させる |
| [#322](https://github.com/cushionA/Cave-Dungeon/issues/322) | キャラのPrefabを「本体＋見た目」に揃え、ひな形にする |
| [#323](https://github.com/cushionA/Cave-Dungeon/issues/323) | 仮素材の差し替えをエディタのメニューから一続きで行えるようにする |
| [#324](https://github.com/cushionA/Cave-Dungeon/issues/324) | 3Dのステージと遭遇を設計・構築する道具を用意する |
| [#345](https://github.com/cushionA/Cave-Dungeon/issues/345) | 探索・戦闘中に戦術プリセットを切り替える操作を用意する |
