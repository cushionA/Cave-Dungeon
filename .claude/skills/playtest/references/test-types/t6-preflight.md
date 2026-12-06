# T6 3Dプレイテスト前の整合性確認

[対象の3Dシーンとフィクスチャ](../test-scene-architecture.md) を選び、各ケースの `SetUp` とシーンロード手順を読む。自動テストと手動確認は、対象の作業ツリーとUnity版を合わせる。

- シーンと必要なPrefab、ScriptableObject、Addressablesアドレスを確認する。加算ロードする場所はメインシーンと区画の両方を照合する。
- キャラクターは `CharacterActor3D`、接地と移動は `CharacterMotor3D`、騎士の入力は `PlayerInput` と `PlayerCharacterInput3D` を確認する。戦術や遭遇に依存するケースでは、そのシーンのシスターや `EncounterCombat3D` の設定も確認する。
- 攻撃と観測は、必要なCollider、攻撃・遮蔽のレイヤーマスク、物理シーン、個体の所属を照合する。レイヤー番号は `ProjectSettings/TagManager.asset` とシーンの設定から見つける。
- 手でPlayする場合は、開始後に `GameManager` と当該シーンの有効な `ActorRef` を確認する。ランタイムで初期化される値はEditModeの値で判定しない。

必要な参照やコンポーネントに不整合があれば、対象ケースと原因を報告して修正する。バッチ環境では手動Playを挟まず、フィクスチャのアサーションと `editor.log` で成否を確認する。
