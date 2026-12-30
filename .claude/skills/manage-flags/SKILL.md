---
name: manage-flags
description: Manage game flags (global & map-local). List, plan, register, and check the string flag IDs in designs/flags.json against code, scenes, prefabs, and assets.
user-invocable: true
argument-hint: <list|plan|add|check> [args]
---

# Manage Flags: $ARGUMENTS

ゲームのフラグ（グローバルとマップローカル）を一覧・計画・登録・検査する。フラグ ID の正本は [designs/flags.json](../../../designs/flags.json)。

[区画とフラグ](../../../docs/wiki/区画とフラグ.md) の `python3 -B tools/cave.py world <地名またはID> --json` で先に配置箇所とイベント、書き込み元を照合する。コードで組み立てる ID は定義元も確認する。

## フラグの仕組み

フラグは文字列の ID で区別し、真偽値を持つ。ID の書き方は `領域.対象.状態`（小文字、単語はハイフン区切り。例: `expedition.mock.mine-seal-opened`）。

```
FlagManager（Core/Save/FlagManager.cs、セーブ対応）
├── グローバル: Dictionary<string, bool>          SetGlobalFlag / GetGlobalFlag
└── マップローカル: mapId → Dictionary<string, bool>  SetLocalFlag / GetLocalFlag（mapId はシーンごと）

FlagConditionSet（Core/Save/FlagConditionSet.cs、Inspector で設定）
├── mode: All / Any
└── requirements: FlagCondition[]（scope: Global=0 / MapLocal=1、flagId、expectsFalse）
```

ゲーム中は `GameManager.Flags` から使う。シーンでは次のコンポーネントが使う。

| 使う場所 | フラグの範囲 | 役割 |
|---|---|---|
| `ExpeditionFlagState3D.conditions` | 条件ごと（`scope`） | 条件で配置物の有効・無効を切り替える |
| `ExpeditionFlagState3D.MarkGlobalFlag` / `MarkLocalFlag` | グローバル / ローカル | UnityEvent から呼んでフラグを立てる（引数がフラグ ID） |
| `ExpeditionEventEntry3D.completionFlag` | グローバル | イベントを終えたときに立てる |
| `ExpeditionShopCatalog3D` の `purchaseConditions` | 条件ごと | 商品を買える条件 |
| `ExpeditionAidUnlocks` のボス規則 `requiredGlobalFlag` | グローバル | 援軍を解放する条件 |
| ゲートの `requiredClearFlag` | 呼び出し側による | ゲートを開ける条件 |

### 一覧に登録する 2 種類の ID

- **固定の ID**（`flags`）: シーン・Prefab・アセットやコードに、そのまま書く ID
- **接頭辞**（`families`）: コードが `接頭辞 + データの ID` で組み立てる ID。例: `expedition.ally.unlocked.` + 種族 ID。`source` には接頭辞の定数を持つファイルを書き、`suffix` には後ろに付く値の説明を書く

接頭辞で作られる ID（例: `expedition.ally.unlocked.goblin-engineer`）は、固定の ID として重ねて登録しない。

## サブコマンド

### `list` — 登録済みのフラグと使用箇所を一覧にする

1. `designs/flags.json` の `flags` と `families` を読み、範囲ごとに並べる
2. 使用箇所を集める。シーン・Prefab・アセットは `python3 -B tools/check_flags.py` が読む場所と同じ。コードは `Grep` で `SetGlobalFlag|GetGlobalFlag|SetLocalFlag|GetLocalFlag` と、接頭辞の定数を検索する

出力:
```
=== グローバル ===
expedition.mock.mine-seal-opened — モック探索シーンで、鉱山の封印を開くイベントを終えた
  立てる: Assets/Scenes/ExpeditionMock3DScene.unity（completionFlag）
  見る:   Assets/Scenes/ExpeditionMock3DScene.unity（条件）
expedition.ally.unlocked.<仲間の種族 ID> — 援軍として呼べる仲間を解放した（接頭辞）
  組み立て: Assets/MyAsset/Core/AI/Summon/ExpeditionAidUnlocks.cs

=== マップローカル ===
...
```

### `plan` — 必要なフラグを対話で洗い出す

ユーザーと対話して、必要なフラグを洗い出す。

確認項目:
1. **ストーリー進行**: ボス撃破、エリア解放、キーアイテム入手
2. **イベント**: 会話イベントの再生済み、選択肢の結果
3. **収集**: 宝箱の開封、アイテム取得、隠し要素の発見
4. **ギミック**: スイッチ操作済み、扉の解錠済み

フラグごとに、ID・範囲（グローバル / マップローカル）・説明・立てる場所・見る場所を決める。結果は `add` で一覧に登録する。計画を文書に残す場合は、ステージやイベントの設計書（`designs/stages/`、イベント設計書）に書く。

### `add` — 一覧に登録する

1. 既存の ID と接頭辞を確認し、同じ意味のフラグがないか探す
2. 範囲を決める。マップをまたいで参照するならグローバル
3. `designs/flags.json` に追加する
   - 固定の ID: `flags` に `id`・`scope`（`global` / `local`）・`description`
   - 接頭辞: `families` に `prefix`（`.` で終わる）・`scope`・`suffix`・`description`・`source`。コードでは接頭辞を `const string` で持つ
4. シーンや Prefab にフラグ ID を書いたら、`check` を実行する

### `check` — 一覧と使用箇所を照合する

```bash
python3 -B tools/check_flags.py
```

PR の CI（`reference-links.yml`）でも実行する。次を検出すると終了コード 1、一覧ファイルが壊れていると 2 を返す。

| 検出 | 原因 |
|---|---|
| 未登録のフラグ ID | 書き損じ、または登録漏れ |
| 範囲の食い違い | 一覧と違う範囲で使っている（例: グローバルのフラグを `scope: 1` の条件で見る） |
| どこからも使われていない ID | 使う側を消したのに一覧が残っている |
| 接頭辞が `source` にない | 接頭辞の定数を変えたのに一覧が古い |

検査の対象は `scanRoots` の下にある `.unity`・`.prefab`・`.asset`。読むのは、条件の `flagId`、`completionFlag`、`requiredGlobalFlag`、`requiredClearFlag`、`MarkGlobalFlag` / `MarkLocalFlag` を呼ぶ UnityEvent の引数、これらの欄を上書きする Prefab の変更。Prefab の変更で上書きした UnityEvent の引数と、コードの中で文字列を組み立てる処理は読まない。コードは接頭辞の定数を `source` で照合する。接頭辞はコードが組み立てる ID なので、シーンやアセットに書かれていなくても、`source` に定数が残っていれば使われているとみなす。固定の ID は、シーン・Prefab・アセットの値か、`scanRoots` の下の C# に `"ID"` の文字列があれば使われているとみなす（`Assets/Tests` は対象外）。

## ルール

- **ID は一覧に登録し、`check` で照合する**: シーンや Prefab に書いた ID は C# の定数では守れないため、一覧との照合で書き損じと更新漏れを見つける
- **マップローカルはシーン単位**: マップをまたいで参照するフラグはグローバルにする
- **データから組み立てる ID は接頭辞で登録する**: 敵の配置点やファストトラベル地点のように、データの数だけ ID が増えるもの
- **使わなくなったら一覧から消す**: `check` が検出する

## 関連ファイル
- `designs/flags.json` — フラグ ID の一覧（正本）
- `tools/check_flags.py` — 一覧と使用箇所の照合（テストは `tools/test_check_flags.py`）
- `Assets/MyAsset/Core/Save/FlagManager.cs` — FlagManager（グローバルとマップローカルのフラグ、セーブ対応）、FlagSaveData
- `Assets/MyAsset/Core/Save/FlagConditionSet.cs` — FlagCondition（範囲・フラグ ID・期待値）、FlagConditionSet（All / Any）
- `Assets/MyAsset/Runtime/World/ExpeditionFlagState3D.cs` — 条件に応じて配置物の有効状態を切り替え、フラグを立てる
- `Assets/MyAsset/Runtime/World/ExpeditionEventEntry3D.cs` — イベントの完了フラグを立てる
