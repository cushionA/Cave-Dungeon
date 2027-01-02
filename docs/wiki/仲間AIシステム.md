# 仲間AIシステム

## 3D遠征でのシスターの戦術

「ステータス」→「戦術」で適用中の内容を読み、「戦術を設定」で[行動と条件を編集](../../designs/ui/CompanionAISettings.md#遠征での編集と反映)する。即時行動は回避だけ。旧戦術の爆発物への射撃とレバー操作は飛ばし、次のルールを調べる。[加護](../../designs/systems/SisterProgression.md)がLv.2に上がると待機が「祈る」に変わる。予備MPを毎秒6ずつ現在MPへ移す。

[召喚魔物の編成と号令](../../designs/systems/SummonSystem.md#暁鐘遠征の通常召喚)と、シスターの条件付き行動は別々に設定する。敵や召喚魔物を含む[3D戦闘の判断と実行](../../designs/systems/AIDataFlow3D.md)も参照。

## モードと判定順

1. [戦術](../../designs/systems/AIRuleBuilder.md#全体構造)は最大4モード。手動指定は既定でゲーム内5秒間優先される。自動切替は、遷移元と条件が一致する最初のルールで判定する。
2. [標的と行動の判定](../../Assets/MyAsset/Core/AI/Core/JudgmentLoop.cs)はモードごとの間隔で行う。標的には距離やHPのほか、時間とともに減るダメージスコアや、騎士のロックオンを使える。
3. 行動ルールは上から順に判定する。1行の条件はすべて満たす必要がある。発動確率と行動の可否も確認し、どの行からも選べなければ有効な基本行動を試す。

[条件と比較方法](../../Assets/MyAsset/Core/Common/Enums.cs)にはHP・MPの割合、MP・スタミナの実数、射線などがある。値の大小や一致、範囲、フラグを使い分ける。[モードと戦術の保存](../../designs/systems/AIRuleBuilder.md#プリセットシステム)ではモードを最大40件、戦術を最大20件まで登録できる。

## 連携アクション（CoopAction）

### 3D遠征での操作

「装備」→「連携」で技を選ぶ。探索中は Z／十字左で切り替え、V／十字右で発動する。連携火球は離した地点に向け、シスターが詠唱後に撃つ。[連携の条件と効果](../../designs/systems/CoopAction.md#3d遠征の連携スロット)

### コンボ対応

防御支援・攻撃支援・反射盾・連携ワープでは最大3段まで主対象と予備対象を設定できる。詠唱終了から0.8秒以内の再入力で次の段へ進む。MP・再使用待ちの判定は初段だけ。

### クールタイム報酬

| 状態 | 効果 |
|------|------|
| CT消化済み | MP無料で発動 |
| CT未消化 | 仲間MPを消費（タイマーは変えない） |

## AIテンプレート（Section 4）

以下は[テンプレートの設計案](../../designs/systems/AdvancedAITemplates.md)。3D遠征でプレイヤーが保存する戦術プリセットと区別する。

### AITemplateData

```csharp
public struct AITemplateData
{
    public string templateId;
    public string templateName;
    public AITemplateCategory category;  // General, BossFight, MobClear, etc.
    public bool isSystemPreset;          // システムプリセットは削除不可
    public CompanionAIConfig config;     // 既存構造体をそのまま内包
}
```

### AITemplateManager

- テンプレートの保存・取得・削除（ISaveable）
- ApplyTemplate: テンプレートを仲間に適用
- RevertTemplate: 直前1回分のみ元に戻す

### AITemplateSuggester

戦況に応じてテンプレートを推薦（最大3件）:

```
優先度: BossFight → MobClear → SupportFocus/Defensive → General/Aggressive
```

## 3D遠征の実装

| 担当 | 参照先 |
|---|---|
| 追従・連携・消滅と復帰 | [CompanionController3D](../../Assets/MyAsset/Runtime/AI/CompanionController3D.cs)・[CompanionMpManager](../../Assets/MyAsset/Core/AI/Companion/CompanionMpManager.cs) |
| 観測・モード変更・行動の実行 | [CompanionTactics3D](../../Assets/MyAsset/Runtime/AI/CompanionTactics3D.cs)・[ModeController](../../Assets/MyAsset/Core/AI/Core/ModeController.cs) |
| ルールの編集・保存 | [戦術設定画面](../../designs/ui/CompanionAISettings.md)・[ExpeditionCompanionAISettings](../../Assets/MyAsset/Core/AI/RuleBuilder/ExpeditionCompanionAISettings.cs) |
