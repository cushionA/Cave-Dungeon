# 遠征の操作と武器魔法の試遊

対象は `/workspace/Cave-Dungeon` の work、基点 `52ad1cfb4d1c6baaaec6c982a4f55e7ccc06646e` と作業ツリーの変更。Linux 上の Unity 6000.7.0f1 に公式 CLI から接続し、Unity Test Framework で検証した。検証用のシーンは `Assets/Scenes/ExpeditionMock3DScene.unity`。操作表は[入力設計](../../../designs/systems/InputSystem.md)、消費と派生は[魔法設計](../../../designs/systems/MagicSystem.md)に記載した。

## 操作を試すには

新規開始時に受け取る「炎の魔導書」を戦闘準備（View長押し／Tab）で装備する。受け取り済みのセーブでは商人から購入できる。試作盾を使っていると盾の技が優先されるので、△／Gの短押しで両手持ちにすると構えを試せる。最初は技を上書きするコアを外しておく。

| 動作 | パッド | キーボード・マウス |
| --- | --- | --- |
| もう一方の枠の武器に持ち替え | △を0.35秒以上押して離す | Gを0.35秒以上押して離す |
| 近距離の炎、炎の扇 | R1、R2 | 左クリック、Shift＋左クリック |
| 後ろに退いて爆発（6 MP） | L2短押し | 左Ctrl短押し |
| 火球（4 MP）、大火球（9 MP） | L2を押しながらR1、R2 | 左Ctrlを押しながら左クリック、X |
| シスターの連携を選ぶ、発動する | 十字左、十字右 | Z、V |
| 回避、疾走 | ×短押し、移動中に長押し | Space短押し、移動中に長押し |
| 助走後の小ジャンプ | L3 | C |

触媒剣の飛ぶ斬撃を調整する場合は、近接技 `PLACEHOLDER_ExpeditionMoonCut1` と、その `companionProjectile` が指す `PLACEHOLDER_ExpeditionWave` を使う。刀身の範囲と基礎威力を前者で、月刃の大きさと基礎威力を後者で設定する。発射に必要な溜めと追加MPは前者にある。

## 試遊の手順と観測値

実際のシーンに仮想ゲームパッドを接続した。`LiveExpedition_SprintAttackThenCastWithGrimoire` は通常のゲーム進行を有効にし、ほかの判定試験では行動の経過時間を指定して同じ瞬間を比較した。

| 操作 | 観測 |
| --- | --- |
| ×を押し続けて前進し、R1を押して入力を離す | 疾走は秒速7.20 m。弱攻撃で2.16 m進み、0.30秒分の速度を保った |
| 炎の魔導書に替え、L2を構えてR1 | 火球が1発出て4 MPを消費 |
| 触媒剣の溜め強 | 1.35 m先には刀身と月刃が命中。4 m先には月刃だけが命中。MPが0でも刀身は命中 |
| 炎の魔導書でR2短押しから二段目を溜める | 初段はMP消費なし。二段目は4 MPを使い、近接1回と連鎖爆炎3回が命中 |
| L3単独、続いて疾走中にL3 | 単独では跳ばず、疾走時は高さ0.45 m。助走1歩を含む移動は3.17 m |
| 施錠中の宝物庫の正面1.65 mから疾走してL3 | 扉に最接近した位置は手前0.54 m。着地後も箱は取得不可 |
| △を0.41秒押して離す | もう一方の枠の魔導書に持ち替える。空き枠の場合は持ち方も装備も変わらない |
| R2を各段で短押しまたは長押し | 4通りとも二段で終了。騎士の剣は各段25スタミナを使い、初段の最大溜めは威力倍率2.5 |

## レビュー

- 初期設定の競合を調べ、回避とジャンプが同時に出る割り当てを修正した。短押しと長押しで地図・戦闘準備を分ける View だけが共通。
- 強攻撃の二段目に押下と解放を別々に保持する。初段の中断で予約を破棄する。コアで強攻撃や固有技を入れ替えるときは旧技の二段目や構えを引き継がない。
- 追加弾が近接と同じ手の使用権やスタミナを重ねて要求しないようにした。追加弾の攻撃データを別に確定する。連鎖爆炎の追加弾は爆発半径から接触時の爆発を決める。
- 5つの効果音ファイルはすべて信号があり、最大ピークは −5.61 dBFS。近接と弾が両方当たると命中音も重なるため、両方が当たる距離で音量を確認する。

## 実行したテスト

結果は作業環境の `Logs/controls/<実行ID>/results.xml` に出力した。通常描画での実行は Unity が SIGILL で終了した。描画なしの初回は Linux のキー表示名取得で SIGSEGV が発生した。描画デバイスのないバッチ実行では入力定義からキー名を取得するようにした。集計には XML が出た実行だけを使う。

| 実行ID | 対象 | 件数 | 成功 | 失敗 | スキップ |
| --- | --- | ---: | ---: | ---: | ---: |
| `EditMode.eMSs5c1x` | 入力・装備 | 26 | 26 | 0 | 0 |
| `PlayMode.hIdw7rak` | 初回の操作確認 | 152 | 142 | 10 | 0 |
| `PlayMode.GDnzZQLa` | 遠征・戦闘の回帰 | 389 | 385 | 4 | 0 |
| `PlayMode.FXJFlLYG` | 詠唱回避・威力の再確認と再試遊 | 35 | 35 | 0 | 0 |
| `EditMode.ChlJFoWY` | 入力・装備の再確認 | 26 | 26 | 0 | 0 |
| `PlayMode.bm14PYvE` | 弱攻撃回避・装備変更・商人など | 23 | 23 | 0 | 0 |
| `PlayMode.QB8N2U3C` | 武器枠・持ち方の切替と戦闘 | 74 | 72 | 2 | 0 |
| `EditMode.bl080eMj` | 武器切替導入後の入力・装備 | 26 | 26 | 0 | 0 |
| `PlayMode.cOBT8Yiy` | 盾・武器切替の再確認 | 33 | 33 | 0 | 0 |

修正後の回帰、再試遊、追加試験および EditMode で、同一テストの最新結果を集計すると 439 件が成功した。対象は今回の変更と関連機能。初回の操作確認は集計外。最後に△／G長押しでの武器切替を追加し、影響する入力と戦闘を絞って再実行した。攻撃中のジャンプを予約する旧テストは、助走のない入力を破棄するテストに変更した。

回帰で残った4件は、詠唱を回避で取り消す3件と、知力による補正を調べる1件。前者は武器の強攻撃に詠唱技を割り当てて確認した。後者は魔法の威力と消費MPに知力補正を含めて照合した。その後、武器枠の切替を導入した際には盾関連の2件が、片手・両手の変更に0.42秒の長押しを使っていた。短押しに変更し、盾の効果と技の選択を再確認した。

### 実行条件

Unity CLI の `unity test` に次のフィルターを指定した。追加のエディター引数は `-nographics -disable-gpu-skinning --burst-disable-compilation` と各回のログ出力先。

<details>
<summary>EditMode.eMSs5c1x</summary>

```text
ExpeditionCombatControlsTests;PlayerCharacterInput3DEditModeTests;ActionCatalogTests;EquipmentDefinitionTests;AttackInfoTests;ExpeditionEquipmentDescriptionTests;WeaponSystemTests;ExpeditionKeyBindingsTests
```

</details>

<details>
<summary>PlayMode.hIdw7rak</summary>

```text
Grimoire_;Catalyst_;SwordHeavy_;SwordLight_ReleasingSprint;SprintJump_;LiveExpedition_;Cooperation_Cycles;ExpeditionDamage_;PlayerJumpInput3DPlayTests;PlayerDodgeInput3DPlayTests;PlayerCharacterInput3DPlayTests;PlayerCombatLoadout3DPlayTests;PlayerMultiLockInput3DPlayTests;PlayerFieldOrderInput3DPlayTests;PlayerInteractionInput3DPlayTests;PlayerCooperationInput3DPlayTests;PlayerItemInput3DPlayTests;ExpeditionKeyBindingsPlayTests;ExpeditionLoadoutPanel3DPlayTests;AuthoredTactics_GuardAndDpad
```

</details>

<details>
<summary>PlayMode.GDnzZQLa</summary>

```text
Grimoire_;Catalyst_;SwordHeavy_;SwordLight_ReleasingSprint;SprintJump_;LiveExpedition_;Cooperation_Cycles;ExpeditionDamage_;PlayerJumpInput3DPlayTests;PlayerDodgeInput3DPlayTests;PlayerCharacterInput3DPlayTests;PlayerCombatLoadout3DPlayTests;PlayerMultiLockInput3DPlayTests;PlayerFieldOrderInput3DPlayTests;PlayerInteractionInput3DPlayTests;PlayerCooperationInput3DPlayTests;PlayerItemInput3DPlayTests;ExpeditionKeyBindingsPlayTests;ExpeditionLoadoutPanel3DPlayTests;AuthoredTactics_GuardAndDpad;ExpeditionEmber_;ExpeditionLoot_;ExpeditionVolley_;SwordLight_;SwordTechnique_;AerialSword_;DodgeCancel_;GripMoves_;GuardLight_;CameraLock_;CombatControls_;GroundSpellAnimation_;ItemAnimation_;PracticeShieldBash_;Sprint_GamepadHold;SwordSteer_;AuthoredGrip_;AuthoredForemanConversation_;MineGuide_Follows;FieldRoute_VaultKey;AuthoredExpedition_Equipment;AuthoredExpedition_Weapon;WorldPickups_Unlock;AuthoredSupplyChest_;AuthoredWorldLoot_;AuthoredWarp_Merchant;AuthoredMemorial_;CharacterMotor3DScenePlayTests;SpatialCombat3DPlayTests
```

</details>

<details>
<summary>PlayMode.FXJFlLYG</summary>

```text
DodgeCancel_;ExpeditionLoot_;Grimoire_;Catalyst_;Cooperation_Cycles;LiveExpedition_;SprintJump_;SwordHeavy_
```

</details>

<details>
<summary>EditMode.ChlJFoWY</summary>

```text
ExpeditionCombatControlsTests;PlayerCharacterInput3DEditModeTests;ActionCatalogTests;EquipmentDefinitionTests;AttackInfoTests;ExpeditionEquipmentDescriptionTests;WeaponSystemTests;ExpeditionKeyBindingsTests
```

</details>

<details>
<summary>PlayMode.bm14PYvE</summary>

```text
LightDodge_;Stance_SwordGrip_;Stance_Shield_;Stance_WeaponSwap_;Stance_BowAndShield_;Stance_IronShield_;ExpeditionMelee_ActualArena;LightCombo_EachStep;WeaponAnimation_When;FallenEnemy_Allows;AuthoredAllyAttacks_;Cooperation_FreeAndPaidCasts;KnightReactions_Change;BridgeEnemyMotion_;Confusion3D_ExpeditionOptional;AuthoredMockMerchant_
```

</details>

<details>
<summary>PlayMode.QB8N2U3C</summary>

```text
AuthoredGrip_;SwordTechnique_;GripMoves_;PlayerCharacterInput3DPlayTests;ExpeditionKeyBindingsPlayTests;Grimoire_;Catalyst_;Cooperation_Cycles;LiveExpedition_;GripSwitch_;PlayerCombatLoadout3DPlayTests;SwordHeavy_
```

</details>

<details>
<summary>EditMode.bl080eMj</summary>

```text
ExpeditionCombatControlsTests;PlayerCharacterInput3DEditModeTests;ActionCatalogTests;EquipmentDefinitionTests;AttackInfoTests;ExpeditionEquipmentDescriptionTests;WeaponSystemTests;ExpeditionKeyBindingsTests
```

</details>

<details>
<summary>PlayMode.cOBT8Yiy</summary>

```text
AuthoredGrip_;GripSwitch_;WeaponSkillInput_;PlayerCombatLoadout3DPlayTests
```

</details>

## 未確認項目

- 画面を描画して、暗い場所で剣の軌跡、構え、月刃と命中の区別がつくことを確認する。実機で入力遅延と音量を確認する。クラウドではオーディオ出力機器を初期化できなかった。
- 地形全体については溝・階段・斜面などで想定外の経路がないか個別に調べる。
