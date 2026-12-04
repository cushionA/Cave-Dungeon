# System: ShopSystem
Section: 1 — MVP

## 責務
ショップUIの表示、アイテム購入・売却。商品ラインナップの管理。

## 依存
- 入力: CurrencySystem（残高）、InventorySystem（所持品）、IInteractable（ショップNPC）
- 出力: アイテム追加/通貨消費

## 3D遠征の店

店員に `NpcInteraction3D` を付け、種別を `Shop` に設定する。同じオブジェクトの `ExpeditionShop3D` に商品カタログと、`UIDocument` を持つ `ExpeditionShopPanel3D` を割り当てる。`ExpeditionShopCatalog3D` の各行にはアイテムID、カテゴリ、表示名、正の買値と最大スタック数を設定する。店員を騎士の操作対象に加えると、操作から売買を開ける。[店員の設定](../../Assets/MyAsset/Runtime/World/ExpeditionShop3D.cs)・[商品カタログ](../../Assets/MyAsset/Runtime/World/ExpeditionShopCatalog3D.cs)

1回の操作で1個を売買する。ゲーム全体の所持品と残高に対して取引し、所持金や空き枠が足りなければどちらも維持する。所持品と残高は通常のセーブで同じスロットに保存される。開店中に同行者が得た撃破報酬も所持金表示に反映する。売買画面は操作した騎士の登録世代、店員との距離、画面を開いたときの入力マップとスロットを照合する。騎士が離れる、入力を切り替える、セーブを読み込むなどで取引できなくなれば閉じる。[売買画面](../../Assets/MyAsset/Runtime/UI/ExpeditionShopPanel3D.cs)

商品行の `Purchase Conditions` に全体フラグと区画フラグを設定し、All または Any で購入条件を指定できる。区画フラグは店員のシーンで照合する。既定の空欄では購入できる。条件が変わると購入表示を更新し、決定の瞬間にもその条件を確認する。売却可能な所持品は購入条件にかかわらず売却できる。スロットを読み込んだ後で店を開くと復元済みのフラグを使う。

遠征モックの試験用の弩は、坑道の測量依頼を報告して工兵を解放し、同じシーンで坑道の番人を倒すと購入できる。番人の遭遇の完了イベントが区画フラグを記録する。回復薬は最初から販売する。[試験用の商品カタログ](../../Assets/MyAsset/Data/PLACEHOLDER_ExpeditionMockShopCatalog3D.asset)

## コンポーネント構成
| コンポーネント | 責務 | MonoBehaviour? |
|--------------|------|---------------|
| `NpcInteraction3D` / `ExpeditionShop3D` | 店員への操作と売買画面への接続 | Yes |
| `ExpeditionShopCatalog3D` | アイテムと値段の商品設定 | No (ScriptableObject) |
| `ExpeditionShopPanel3D` | 表示と操作、取引時の権限確認 | Yes |
| `ShopLogic` | 通貨と所持品の取引 | No |

## 有限在庫

商品行は既定で無限在庫（コア上の値は `-1`）。有限にするには、店員の `Store Id` と商品行の `Listing Id` を設定し、行の `Has Limited Stock` を有効にして `Stock Limit` を指定する。上限が0なら最初から売り切れ。IDは大文字と小文字を区別し、前後の空白とコロンは使えない。有限行のIDは一つのカタログ内で重複させない。IDが空欄または重複する有限行は購入できない。

`Store Id` はカタログを共有する別店舗間でも一意にする。同じ店の複数の配置に同じ `Store Id` と `Listing Id` を設定すると、同一商品の在庫を共有する。商品行を移動するときもIDは維持する。

購入に成功した数量を店・商品行ごとに通常のセーブに記録する。売却、画面の再表示、同じスロットの再読込で在庫は補充されない。在庫記録を持たない旧セーブでは設定した上限を使う。 有限在庫の購入数は同じスロットの次周回へ引き継ぎ、別のスロットの在庫はそれぞれ保持する。

## 購入フロー
```
ショップNPCインタラクト → ShopUI表示
    → アイテム選択
    → CurrencyManager.TrySpend(price) → 成功
    → InventoryManager.Add(itemId, 1)
    → stock更新（有限の場合）
```

## 機能分解
| 機能名 | 説明 | テスト種別 | 優先度 |
|--------|------|-----------|--------|
| 購入処理 | 通貨消費+アイテム追加 | EditMode | High |
| 売却処理 | アイテム消費+通貨獲得（買値の一定割合） | EditMode | Medium |
| 商品ラインナップ | ScriptableObjectで定義 | EditMode | Medium |
| 在庫管理 | 有限在庫のカウント | EditMode | Low |

## 売却処理

売却できるのは消耗品と素材。アイテムIDとカテゴリがどちらも一致するスタックから1個を取り除き、買値の40%を切り捨てた額を受け取る。指定した品がなければ取引を拒否し、所持品と残高を維持する。[取引処理](../../Assets/MyAsset/Core/Shop/ShopLogic.cs)

## 設計メモ
- 商品ラインナップはストーリー進行で変化する可能性（Section3以降）

遠征モックの回復薬は既存の消耗品定義からID・名称・最大スタックを読み、消耗品として扱う。購入価格と有限在庫の設定は店舗の商品行に置く。定義を使う設定で参照が切れている商品は表示・購入・売却の対象から外す。数値指定の既存商品行も扱う。
