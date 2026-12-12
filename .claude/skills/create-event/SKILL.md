---
name: create-event
description: Write a 3D event (cutscene) design document from dialog and staging notes, with a checklist for a human to assemble the event scene and Timeline in Unity. Does not build scenes or Timelines.
user-invocable: true
argument-hint: <event_id or description>
---

# Create Event: $ARGUMENTS

台詞と演出のメモから、3Dのイベント（ムービー）の設計書を書く。設計書には、人間が Unity で専用シーンと Timeline を組み立てるための作業一覧を添える。シーンや Timeline の自動構築はしない（CLAUDE.md のパイプラインの範囲外）。

## 前提
- 書式は `instruction-formats/event-scene.md` に従う。現行の仕組み・規約・未実装の部品もそこにまとめてある。
- 記入例: `designs/events/mock-mine-seal-opens.md`

## 手順

1. **材料を受け取る**
   - 台詞・地の文（形式は自由。台本、箇条書きなど）
   - 登場キャラクター、場所、きっかけ（どこで何を調べると始まるか）
   - 見せたい場面（門が開く、お辞儀をする、など）
   - 足りないものは推測で埋めず、ユーザーに聞く

2. **戦闘の途中の場面でないか確かめる**
   - 遭遇の進行中はムービーを流さない（2026-12-07 決定）。戦闘の途中の場面なら、操作を止めない台詞と演出（遭遇に付ける `EncounterCues3D`。[イベント設計書のフォーマット](../../../instruction-formats/event-scene.md) に説明がある）を勧め、このスキルでは扱わない。

3. **現行の部品と照らし合わせる**
   - 入口・再生の仕組み: `Assets/MyAsset/Runtime/World/ExpeditionEventEntry3D.cs` と `ExpeditionEventPlayback3D.cs`
   - 会話のアクター名: Dialogue System のデータベース（`Assets/MyAsset/Data/` の `*Dialogue*.asset`）
   - 既存のフラグ名: 同じ探索シーンの入口や `ExpeditionFlagState3D` の設定
   - キャラクターのモーション一覧（`CharacterActor3D` の `motionCatalog`）に、使う名前があるかを確かめる。なければ追加する動きとして書く

4. **設計書を書く**
   - `designs/events/<event_id>.md` に、フォーマットの全セクションを書く
   - 台詞は Dialogue System の会話（`Events/<event_id>`）として書く。モーションは一覧の名前（例: `bow`）で指定する
   - 登録済みのキャラクター（`CharacterActor3D`）には Animation トラックを使わず、モーションクリップで書く。小道具とカメラは Animation トラックでよい
   - ユーザーが指定していない演出は控えめにする（固定ショット、フェードなし）
   - `status: draft` にする

5. **組み立ての作業一覧を書く**
   - `Build Checklist` に、人間が Unity で行う作業を確認できる単位で並べる（フォーマットの「Build Checklist」の必須項目を含める）
   - 新しい部品が必要なら、作業一覧に書いたうえでイシューを起票する（`.claude/rules/issue-workflow.md`）

6. **ユーザーに確認する**
   - 設計書を見せ、ショット・立ち位置・演出の調整が要るかを聞く
   - 承認されたら `status: approved` にする。Unity で組み立て終わったら `built` にし、作業一覧にチェックを付ける

## ルール
- 台詞と地の文は、ユーザーが書いたまま使う
- キャラクターを勝手に足したり減らしたりしない
- 実在しない部品・メニュー・手順を書かない
- 騎士とシスターは代役を置かず、探索中の本人を役名（`knight` / `sister`）で使う（#348）

## 出力先
- `designs/events/<event_id>.md`
