# 3D の仲間戦術と開幕集合を編集・検査する

## 旧試作から引き継いだ操作

作者提供の `BrainStatusEditor` は、個別行動の番号を行動名で選び、条件に応じて対象や値の欄を切り替えていた。旧2D試作の `5dc9fc85` では `AIInfoEditor` がモードと行動を対応付け、`GameEditorTools` が `AIInfo` を一括検査していた。

3Dの仲間戦術は [CompanionController3D](../../Assets/MyAsset/Runtime/AI/CompanionController3D.cs) の `tactics` と `attacks` に格納する。敵指揮官の開幕集合は [EncounterCombat3D](../../Assets/MyAsset/Runtime/AI/EncounterCombat3D.Command.cs) の設定を使う。旧版の `AIInfo` を作り直す必要はない。ゲーム内の戦術編集では、引き続き条件ごとの専用入力と、保存枠別の確定戦術を使える。Inspector は配置時の初期値を担当する。すでに確定戦術を持つ仲間には、同じ `persistentAiId` の保存値が優先される。

## 仲間の初期戦術を設定する

探索中は初期戦術を使える。集団戦では、ゲーム内で戦術を確定するまで既存の隊列判断で動く。確定後は号令や連携などを優先し、それらの行動が終わると個別戦術に戻る。

[Inspector](../../Assets/MyAsset/Editor/CompanionDecisionEditor.cs) の通常の配列でモード、行動、条件を用意する。「モードと行動の参照を名前で選ぶ」で遷移元・遷移先、ショートカット、既定行動、各ルールから参照する対象と行動を指定する。即時行動と継続行動は、この仲間が3Dの個別戦術で扱える候補に絞る。遷移元の「全モード」とショートカットの「未割当」は各欄の `-1` に対応する。表示の番号は 1 から始まる。並べ替え後は割り当てを確認する。

攻撃・詠唱の欄で技を選ぶと、技の定義 ID と旧版用の配列番号を一緒に記録する。実行時は [ActionDefinitionReference.Resolve](../../Assets/MyAsset/Core/Actions/ActionCommand.cs) が ID を優先する。ID がない旧設定だけが番号を使う。登録順を変えたときは「定義 ID と番号をそろえる」で現在の番号を明示的に記録できる。曖昧な ID や未割当の技を選んでも現在の参照は変えない。名前での編集は Unity のシリアライズ対象の欄を変更するので Undo と Prefab の上書きを利用できる。

## まとめて検査する

**Game → 検証 → 3Dの仲間戦術と開幕集合** は `Assets/Scenes` のシーンと `Assets/MyAsset` の Prefab を検査する。開いているシーンでは編集中の状態、それ以外ではプレビューシーンを読む。検査では保存しない。[検査処理](../../Assets/MyAsset/Editor/DecisionAuthoring.cs) は既存の `RuleValidator` と [3Dの実行可否](../../Assets/MyAsset/Runtime/AI/CompanionTactics3D.cs) を利用し、未対応の行動や条件、範囲外の参照、先行する無条件の遷移で隠れる行を示す。開幕集合は集団戦の目標、敵指揮官、開始時の発令設定が必要。最少分隊人数は敵指揮官の決定表を使うときだけ有効になる。報告者の指定は任意。

## 再生中に判断を確認する

`Use Decision Table` を有効にした仲間のモード判断、または [指揮官の開幕集合](../../Assets/MyAsset/Editor/EncounterDecisionEditor.cs) の実行中に Inspector で「直前の…判断を記録」を押す。「この観測で再判定」は記録した入力で `TryReplay` を呼び、仲間は最初に一致した行と提案先の実行時 ID、指揮官は報告と人数に対する集合提案を表示する。実行時 ID は Inspector の行番号と異なる。記録はその Inspector を使っている間のメモリに限り、保存枠には入らない。

この操作では再発令や行動の中断は起きない。提案が成立しても、手動指定、別の号令、現在の行動の中断可否や期限で実際の採用結果が変わる。検査では射線、対象までの距離、実行時の資源量や分隊人数を保証しない。これらは [3D AI の受入条件](AIDataFlow3D.md) と実プレイで確認する。[参照と警告の EditMode 試験](../../Assets/Tests/EditMode/DecisionAuthoringTests.cs)・[決定表の試験](../../Assets/Tests/EditMode/DecisionTableTests.cs)
