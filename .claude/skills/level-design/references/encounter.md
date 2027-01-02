# 集団戦の選択を設計する

[AIの受入条件](../../../../designs/systems/AIDataFlow3D.md)と [EncounterCombat3D](../../../../Assets/MyAsset/Runtime/AI/EncounterCombat3D.cs) を読み、対象シーンで次を埋める。

- 開戦床、撤退床、終了条件と立てるフラグ。撃破、制圧、撤退を区別する。initialCombatants、開戦時に有効な兵、待機兵、呼び出した兵を分ける。再登録した個体は ActorRef の世代まで照合する。
- 前衛の停止位置、後衛の射程、遮蔽物、味方が通る余白、高所からの射線と射線を切れる退路。approachWaypoints、支持床、移動リンク、所属 PhysicsScene を使う。approachJumpLinks が空なら跳べると仮定しない。NavMesh の導入を前提にしない。
- [進入経路ごとの成長と解放](progression.md)を開戦直前に照合する。未取得、祭壇での確定前、習得済みで未設定の各経路で通用する攻略法と、設定後に増える選択肢を挙げる。道中で試した技が増援時にも役立つか、初めて使えた場所からの間隔を測る。
- [召喚](../../../../designs/systems/SummonSystem.md)の解放条件、役割、体数と総コストを別々に検算する。探索枠と遭遇中の増援枠、シスターのMP、号令の対象・受理結果を混ぜない。`python3 -B tools/cave.py master ai --query <対象>` と戦術設定、実際の攻撃・予告で照合する。戦術編集は [#483](https://github.com/cushionA/Cave-Dungeon/issues/483) の実装状況を確認する。
- 例として遠征モックの東橋では、正面から橋の高所を通り前衛のそばで受ける案と、外周から射撃役の側面を狙う案を比べる。前者では列の詰まりと床予告、後者では孤立時間と射線の通る距離を観測する。隊長を倒したあと騎士が旗に入れることまで確認する。味方の号令を変える試行は経路を固定した別の組にする。

## 通路を守る敵と攻略目的

- `master ai --query Reach34` のように区画名の検索が空でも、保存シーンの [OrdinaryEnemySpawner3D](../../../../Assets/MyAsset/Runtime/AI/OrdinaryEnemySpawner3D.cs) の `spawnPoints` から ID、pose のワールド座標、Prefab、出現範囲、復活条件を追う。`patrol-02` と `patrol-06` がレバー付近を守る暁鐘では、[配置元](../../../../Assets/MyAsset/Editor/LongExpeditionBuilder.Routes.cs)と[部隊の内訳](../../../../Assets/MyAsset/Editor/LongExpeditionBuilder.Combat.cs)も照合する。登録数とその瞬間に戦える人数を分ける。
- 宝箱を守る、進路をふさぐ、撃破で出口を開くなど、対象を無視すると何ができないかを示す。同じ Prefab でも ID と門が読む条件によって役割が変わる。別解は [操作・出現・効果の順](room-identity.md#仕掛けを使う順で検査する) に確かめる。

敵数やHPを固定したまま、予備動作を見て避ける余地、号令が間に合う位置、戦闘後に進路が読めるかを比べる。想定ルート、反例、変更する一項目と棄却条件を [評価](../../evaluate-gameplay/SKILL.md) に渡す。
