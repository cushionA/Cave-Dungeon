# 3D 遠征の診断

最初に [対象のシーンとフィクスチャ](test-scene-architecture.md) を確認する。ここに挙げる項目は調査の入口で、障害の原因を断定するものではない。

- 移動と接地は PlayerCharacterInput3D、CharacterMotor3D、CharacterController の順に、入力マップ、固定更新、床、所属シーンを記録する。
- 追従と戦闘では CompanionController3D、EncounterCombat3D と GameManager の ActorRef を照合し、登録解除や再生成をまたいだ参照を確認する。
- 会話と入力の競合は開始・終了・割り込み・区画変更でフォーカスと操作の復帰を確認する。
- 区画をまたぐ問題では読み込み順、Addressables の解放、出現位置と接地先を記録する。

追記には対象コミット、ケース名、条件、期待値と実測、修正後の再検証結果を含める。
