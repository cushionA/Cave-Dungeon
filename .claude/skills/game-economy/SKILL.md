---
name: game-economy
description: レベルアップ、店の価格、通貨、戦利品や補給量を設計し、遠征のどこで何を買えるか、稼ぎや周回で収支が崩れないかを検証するときに使う。
---

# 次の装備が手に入るまでを測る

1. 目標を区画と選択で表す。例は「最初の番人までに補給を買うと、武器更新がどこまで遅れるか」。[原文の比較方法](references/sources.md) を区画単位に直し、店・[通貨](../../../Assets/MyAsset/Core/Economy/CurrencyManager.cs)・[成長](../../../Assets/MyAsset/Core/DataContainer/CharacterGrowth.cs)・[撃破報酬](../../../Assets/MyAsset/Core/AI/Enemy/LootRewardDistributor.cs) の現行値と入手条件を確認する。
2. 同じ開始セーブから直行、寄り道、反復稼ぎを分ける。初回限定と再取得可能な報酬を分け、各区画の開始残高、入手、売却、購入、喪失、終了残高と残り消耗品を記録する。抽選はドロップごとの試行数と実際の分布を示す。
3. 初めて買える地点と実際に買った地点、必要経験値を正味の経験値毎分で割った所要時間、次の有用な購入までの不足額を比較する。取得ゼロは到達不能と明記。時間の分母には移動、補給、死亡後のやり直しを含める。未達の試行も残す。
4. [売買](../../../Assets/Tests/PlayMode/ExpeditionShop3DPlayTests.cs)、[成長](../../../Assets/Tests/EditMode/LevelUpSystemCoreTests.cs)、[抽選](../../../Assets/Tests/EditMode/EnemySystem_DropTableTests.cs) を照合する。満杯時の買い戻し、残高不足、保存失敗と再開で品物と残高の片方だけ増えないか調べる。反復で増えた分を正規の報酬と重複取得に分ける。
5. 一項目だけ変え、元の条件と未使用の区画で [攻略を再比較](../evaluate-gameplay/SKILL.md)。価格・供給量の案、利点を失う選択肢、実測と仮定を返す。試験用の設定とセーブを復元する。
