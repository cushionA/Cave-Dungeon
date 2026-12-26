# System: ConfusionMagic
Section: 3 — 世界の広がり

## 責務
敵を混乱させて一時的に味方化する魔術システム。蓄積型状態異常として実装し、閾値到達で敵の陣営を反転させる。混乱敵はパーティ枠外で独立して行動する。

## 遠征で試す

新規の遠征では「惑わしのコア」(4214) を初期所持する。追加前から続けている遠征では入口の補給箱から受け取れる。コアを装備し、橋の歩兵に攻撃を当てる。耐性のない相手なら1発で頭上に「混乱」と出る。6秒間はその兵が元の仲間を狙う。騎士とシスターの通常攻撃はその兵を敵として扱わない。回復すると元の陣営で攻撃を再開する。初期装備、召喚の一覧と配置枠は維持する。

| 調整箇所 | 役割 |
|---|---|
| [惑わしのコア](../../Assets/MyAsset/Data/PLACEHOLDER_ExpeditionConfusionCore.asset) | 命中対象への混乱蓄積100。ガード成功時は付与しない |
| [混乱の定義](../../Assets/MyAsset/Data/PLACEHOLDER_ExpeditionConfusion.asset) | 効果時間6秒。装備を外しても発症済みの時間は進む |
| [CharacterInfo](../../Assets/MyAsset/Core/ScriptableObjects/CharacterInfo.cs) | 通常の耐性と閾値を使う。`confusionBreakDamage` が正なら味方から巻き込まれて受けた直接ダメージを合算し、設定値で解除する。0なら誤爆による解除はない |
| [PartyManager](../../Assets/MyAsset/Core/Common/Section3Utilities.cs) | 一時的に味方になる敵を同時3体までに制限する。持続更新や別の付与元が同じ対象に重ねても1体と数える |

[遠征 HUD](../../Assets/MyAsset/Runtime/UI/ExpeditionHud3D.cs) は混乱を登録世代ごとに1件表示する。撃破・怯みなどの一時表示が残っていても3人分を表示できる。再接続時はその時点の混乱を全員分取り直す。再付与では増やさず、陣営が戻った時点、死亡時、登録世代の交代時に旧表示を取り除く。

## 戦闘とAI

- [StatusEffectSystem](../../Assets/MyAsset/Core/Damage/StatusEffectSystem.cs) だけが共通の `StatusEffectStore` で持続を管理する。敵の雑兵だけが戦闘所属を変える。ボスと中ボスは免疫。騎士・シスター・召喚中の味方・NPCは陣営を変えない。
- [CharacterFlags](../../Assets/MyAsset/Core/DataContainer/CharacterFlags.cs) の `OriginalBelong` は元の所属、`Belong` は戦闘判定に使う所属。元の所属の下位3ビットはそのままに、61ビット目を混乱に使う。撃破報酬は本来のパーティが倒したときだけ発生する。生存判定が必要な目標は混乱させただけでは完了しない。
- 実際に陣営が切り替わると `OnCombatFactionChanged` で個体の世代を通知。[行動処理](../../Assets/MyAsset/Runtime/Combat/GameActionRuntime.cs) はその個体の攻撃を中断する。既に発射した弾は発射時の所属を保持し、命中先の所属は接触時に確認する。`AttackTargetPolicy` で味方への巻き込みを許可した攻撃は混乱した兵にも当たる。橋の兵の近接技には元仲間の物理レイヤーを含めた。
- [遭遇戦](../../Assets/MyAsset/Runtime/AI/EncounterCombat3D.cs) は古い陣営での目撃・持ち場・操作予約と接近経路を捨て、次の観測で敵を選び直す。視野・射程・攻撃技は兵のものを使う。混乱中は号令・隊列の対象から外し、自律的に戦う。
- 最後の付与元が失効した時、解除時、死亡・再登録時に本来の所属に戻る。スロット読み込み時は未発症の蓄積も含めて混乱だけを破棄する。

## 確認用テスト

- [蓄積・重複・上限・誤爆・復帰](../../Assets/Tests/PlayMode/SpatialCombat3DPlayTests.Confusion.cs)
- [予備動作の中断と敵の再選択](../../Assets/Tests/PlayMode/EncounterCombat3DPlayTests.Confusion.cs)
- [実際のコアと装備変更](../../Assets/Tests/PlayMode/ExpeditionActionAnimationMockPlayTests.Confusion.cs)
- [橋の兵と頭上表示](../../Assets/Tests/PlayMode/ExpeditionMock3DScenePlayTests.Confusion.cs)

## 機能分解

| 機能名 | 説明 | テスト種別 | 優先度 |
|--------|------|-----------|--------|
| ConfusionMagic_Accumulation | 蓄積値加算、耐性軽減、閾値判定 | EditMode | High |
| ConfusionMagic_FactionSwitch | 陣営反転（CharacterFlags操作）、混乱解除時の復帰 | EditMode | High |
| ConfusionMagic_AIOverride | TargetFilterの反転でAIターゲットを切り替え | EditMode | High |
| ConfusionMagic_Duration | 持続時間Tick、一定ダメージ受けでの早期解除 | EditMode | Medium |
| ConfusionMagic_Limits | 最大同時混乱数制限、ボス耐性 | EditMode | Medium |
