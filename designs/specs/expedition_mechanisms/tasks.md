# 船着場の確認項目

[仕様の ID](spec.md#behavior) 順に記載。全10種の配置項目は [EditMode](../../../Assets/Tests/EditMode/Integration_ExpeditionMechanism3DTests.cs) で調べる。以下は [仕掛け単体の PlayMode](../../../Assets/Tests/PlayMode/ExpeditionMechanism3DPlayTests.cs) と [遠征デバッグの PlayMode](../../../Assets/Tests/PlayMode/ExpeditionDebug3DScenePlayTests.Dock.cs) を基本とする。現地での視認性、音の聞き分け、初見での経路選択は [試遊手順](../../../docs/wiki/遠征デバッグ.md#船着場の試遊) で別に確かめる。

## 暁鐘遠征の通常区画

[保存された配置](../../../Assets/Tests/EditMode/Integration_LongExpeditionMechanismsTests.cs)と[実際の操作](../../../Assets/Tests/PlayMode/LongExpeditionPlayTests.Mechanisms.cs)は `ReachMechanisms_` で実行する。仕掛けの位置と操作先、出現点と開口の重なり、方向条件の対象を調べる。野営地から対象区画を読み込んで、排水と橋の往復操作、落水復帰、崩落からの脱出、荷箱と門、待ち伏せ、罠の迂回、壁の破壊、時限門の再試行を確認する。

## #693 落水からの復帰

`Recovery_` と `Dock_FromStreamedPassage` で、下層への着地、消えた床、狭い縁、別のオブジェクトが制御する可動橋、閉じた近道、低い天井、区画移動後の復帰、速度と取得記録を調べる。`Dock_WaterRecovery` では落水前の入力を保持しても再落水せず、方向を変えれば動けることを確認する。

## #694 進入方向

[進入の試験](../../../Assets/Tests/PlayMode/OrdinaryEnemySpawner3DPlayTests.AreaEntry.cs) と `Dock_WestApproach` で正面、西、逆走、上下、薄い判定箱の通過と転移、再入場、範囲内でのロード、世代交代を比較する。射手は距離と方向の両方が成立したときだけ一体出る。

## #695 はしご

`RopeLadder_`、`Ladder_`、`Dock_FromStreamedPassage` で下からの開通拒否、上端で展開、往復、着地点の占有・消失、中断、別枠、調べる入力と同行者の位置を調べる。`Dock_UpperRopeLanding` でシスターと工兵2人の合流、`Dock_Regroup` で着地点が空いたときの再試行を確認する。

## #696 感圧床

`Plate_` と `Dock_EngineerHoldsPlate` で二人乗り、重複判定、ジャンプ、召喚解除、工兵への防衛命令、門の固定、集合、復帰時のシスターと工兵の合流、ロードを確認する。

## #697 可動橋

`Bridge_` と `Drawbridge_` で停止姿勢、柵、移動中の床、連打、飛び込み、途中保存を確認する。`Dock_SwingBridge` では片岸から横向きの橋を歩いて対岸に出る。直線移動台は既存の `Elevator_` 群で往復と乗り継ぎを確認する。

## #698 崩落と破壊

[破壊の試験](../../../Assets/Tests/PlayMode/SpatialCombat3DPlayTests.BreakableSurface.cs) で予告中の退避、仲間と敵の落下、壁の遮蔽と近接攻撃、複数の爆風、非凸メッシュの除外、報酬の通知数、ロードと別枠を確認する。

## #699 毒沼と噴炎

[罠の試験](../../../Assets/Tests/PlayMode/SpatialCombat3DPlayTests.Hazards.cs) で上下の床、陣営別の接触、複数人の出入り、再利用された個体、ポーズ、再読込と予告・命中の時刻を比較する。

## #700 水門

`Water_` と `Dock_SluiceStairs` で両岸からの排水と注水、仲間が通路にいる間の拒否、階段と水面の同期、取得記録と水位の枠別復元を確認する。

## #701 荷箱

`Crate_` で押す方向、壁での停止、重しと射線、上面の接地、乗員がいる場合や初期位置が塞がった場合のリセット拒否、箱と仲間の同時載荷、再配置後の門を確認する。`Dock_CrateWalkway` は実際の移動入力で箱を押して階段と高台をつなぎ、箱の上を歩いて渡る。

## #702 時限門

`Timer_` と `Dock_TimedGate` で両側のレバー、門の上下、灯数、期限の更新可否、ポーズ、戸口の占有、隊列が門をまたぐ場合、混乱中の敵、区画の無効化、ロード、恒久開通を比較する。閉門の手前で復元しても通行権は生じず、戸口に身体が残る場合だけ閉鎖が延期される。
