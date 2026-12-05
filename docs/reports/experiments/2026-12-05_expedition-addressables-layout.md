# 遠征シーンと生成素材のAddressables構成

Playerの組み込みシーンは `ExpeditionBootstrap` の1本。ローカルカタログからタイトルを開き、タイトルからの新規開始・再開、周回、敗北時の再挑戦、石碑イベント、坑道A/Bの入退場をカタログの正規シーンパスで処理する。セーブに書くパス表記は移行前のキーを使う。坑道は取得した `SceneInstance` を区画の退場まで所有し、遠征終了後に届いた遅延ロードも取得元で退場させる。[アセット管理](../../wiki/アセット管理.md)・[区画のロードと解放](../../../Assets/MyAsset/Runtime/Streaming/LevelStreamingController.StageAssets.cs)

共有する弾、消耗品演出、召喚アクターと外見は、遠征の開始に合わせて `combat-presentation` ラベルで取得する。タイトルから開始する場合は、新しい遠征へ取得ハンドルを引き継ぐ。発射・効果発揮・召喚時にロード済みプレハブを同期で生成する。消耗品の演出素材が未取得でも、使用やダメージ確定は続く。召喚は種族の素材の準備完了後に配置する。ヒット演出を指定する定義も同じ取得経路を利用できる。戦闘表示のインスタンスは区画で破棄し、共有ハンドルは遠征終了まで保持する。[戦闘プレハブの所有](../../../Assets/MyAsset/Runtime/Streaming/AddressableCombatPrefabs3D.cs)

設定されたボス増援は、ボス遭遇が有効になった時に取得し、形態移行時に同期生成する。退場時は増援を破棄してからハンドルを解放する。現在のボスシーンには増援の設定がなく、取得と解放はテスト用のカタログで検証する。[ボス増援の先読み](../../../Assets/MyAsset/Runtime/World/BossEncounter3D.PhaseEffects.cs)

## 重複検査

Unity 6000.6.8f1 Linux Editor、Addressablesの `Check Duplicate Bundle Dependencies` と `Check Scene to Addressable Duplicate Dependencies` を同じプロジェクト設定で実行した。件数はツールが報告した警告行を数えた。

| 構成 | バンドル間 | 組み込みシーンとバンドル間 |
|---|---:|---:|
| 移行前のカタログ | 0 | 15 |
| 起動シーンに分離、暗黙依存のまま | 256 | 0 |
| 共通依存を明示登録した最終構成 | 0 | 0 |

移行前の15件は、5シーンから `URP/Lit` とそのフォールバックシェーダー2種への重複。シーンを個別のバンドルに移した直後は、マテリアル、入力、UI、遠征定義など38アセットが複製されたため、用途別の `Shared_Rendering`、`Shared_UI`、`Shared_Expedition` に登録した。最終構成のローカルコンテンツビルドは15バンドル、合計1,159,770 B。移行後はシーンと生成素材もバンドルに入るため、従来の4バンドルとは収録範囲が異なる。[Addressablesグループ](../../../Assets/AddressableAssetsData/AssetGroups)

リリース前検査は起動シーンから使用するカタログの同梱グループまで追跡し、従来どおり仮素材の参照を検出する。開発用Playerは同じ起動経路でビルドできる。[プレースホルダー検査](../../../tools/check_build_placeholders.py)

Linux開発Playerを起動し、タイトルから空きスロットを選び、遠征とHUDが描画されることを確認した。Playerのビルド報告に含まれる組み込みシーンは起動シーン1本。

レビュー後は、再挑戦タイトルの受理・拒否・ロード中の敗北UI破棄、素材の二重引き渡し、イベントの失敗後の入力復帰、退役中の区画ロード失敗後の再入場を再検証した。`PlayMode.t4pXkuHZ` の関連81件が成功した。起動シーンを選んだビルドでは、コードのシーンパスとカタログに同梱するアドレス・GUIDの一致を検査する。[ビルド前検査](../../../tools/check_build_placeholders.py)
