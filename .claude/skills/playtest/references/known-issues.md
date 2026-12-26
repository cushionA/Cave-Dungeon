# 3D 遠征の診断

最初に [対象のシーンとフィクスチャ](test-scene-architecture.md) を確認する。ここに挙げる項目は調査の入口で、障害の原因を断定するものではない。

- 移動と接地は PlayerCharacterInput3D、CharacterMotor3D、CharacterController の順に、入力マップ、固定更新、床、所属シーンを記録する。
- 追従と戦闘では CompanionController3D、EncounterCombat3D と GameManager の ActorRef を照合し、登録解除や再生成をまたいだ参照を確認する。
- 会話と入力の競合は開始・終了・割り込み・区画変更でフォーカスと操作の復帰を確認する。
- 区画をまたぐ問題では読み込み順、Addressables の解放、出現位置と接地先を記録する。

追記には対象コミット、ケース名、条件、期待値と実測、修正後の再検証結果を含める。

## 2026-12-26　移動と同じ入力更新で出す攻撃と戦術

基準は `5460b5b5`。遠征モックのPlayModeで、ガード中の弱攻撃、通常の弱攻撃、戦術切り替えを、ボタンの押下と解放に合わせて確認する。

- `GuardLight_*` では移動中にパッドの左ショルダーと西ボタン、またはマウスの左右を同時に押す。修正前はガード攻撃が各0/8方向で、ガード解放と同時の通常攻撃も消えた。`AuthoredTactics_GuardAndDpad*` では同時に押した十字キー右で戦術が変わらなかった。アクションの通知順によって直前のガード状態を使っていた。入力元のボタンの状態と操作主を照合してから技と操作先を選ぶようにした。修正後は各8/8方向でガード攻撃が出て、解放時には通常攻撃とベルト操作に戻った。
- `SwordSteer_KeyboardSideStepWithAttack_HitsOnceInTheInitialDirection` では静止からDとEnterを同時に押す。移動より先に攻撃で向きが固定され、入力方向の標的に命中したのは8方向中正面の1方向だけだった。前進する地上近接に限り、ロックしていない技の開始時に移動キーの方向を反映して8/8方向で命中。次の固定更新でAを押しても踏み込みと命中は右方向に残った。
- 前進しない剣は `AuthoredScene_LeftMouseButton_StartsOneSwordAttackAndDamagesTheTarget` で確認する。一律に向きを変えると固定カメラの移動方向へ攻撃がそれ、正面の標的のHPは50のまま。前進する技だけに絞ると再び命中した。
- `CameraLock_CloseEnemyStaysAboveTheKnightAndUnlockRestoresTheView` では、密着で敵が騎士の背中に隠れる。近距離のロック中に見下ろすようにし、東橋中央で敵の上端が騎士より画面高の4%以上上に出たのは0/59から59/59。解除後の角度も復帰した。
- `Title_SlotLabelShowsSavedPlayTimeAndAuthoredLocationOnlyOnTheSavedSlot` と `PauseMenu_BeltAndSettingsReturnToThePause_AndResumeRestoresTimeAndInput` では、空きスロットと再開のボタンのコントラスト比が1.65と1.77。共通のパネルとボタンのクラスを付け、タイトル・ポーズ・ベルトで4.5以上を確認した。[試遊記録](../../../../docs/reports/experiments/2026-12-26_3d-playtest.md)

### PR #479 の追加検証（基準 `a9c9b0c3`）

- `CameraLock_CloseTarget*` で密着中に左Altを保持するか、UIに切り替える。初版では0.2秒で約20.5度動いた。視点停止中は補正角を保持し、どちらも変化は0.1度未満になった。
- `GuardLight_PartlyReleasedTriggerKeepsShieldAttack` と `AuthoredTactics_GuardAndDpad*` でガードを左トリガーへ変更し、全押しから45%まで緩める。初版では盾の効果が出ず戦術も変わらなかった。保持中は解放閾値で判定するとガード攻撃と戦術切り替えが成功し、解放時のベルト操作も復帰した。
- `b1a62232` で同じ2件に解放後の操作を追加した。30%でガードが残り、次の物理更新までに45%へ押し直すと十字キーが戦術に戻った。トリガーがゼロに戻る前は `canceled` が届かないため、`IsPressed()` も確認する。修正後は30%で解除、45%へ押し直すとベルト操作、全押しでガード再開を確認した。
