# 新しい素材の取り込みと検品

操作は [import-assets](../../.claude/skills/import-assets/SKILL.md) を参照。設定の正本は [ImportProfiles](../../Assets/MyAsset/Editor/ImportProfiles.cs)、新規登録の検査は [ImportAddress](../../Assets/MyAsset/Editor/ImportAddress.cs)。実行環境は Unity 6000.7.0f1、Addressables 4.2.0、URP 17.7.0。Unity 7 の動作は未確認。

## 適用方式と境界

Preset は同じ形の素材に向くが、既存の個別設定を含めて上書きしやすい。AssetPostprocessor は自動適用の範囲が既存素材や外部パッケージまで広がりうる。ここでは Editor API を使い、本人が確認した素材の設定差だけを一度に適用する。取り込みと詳細取得には既存の公式 asset コマンドを使う。新たな常駐サービスは使わない。

現状・差分・プロジェクトの絶対パス、取り込み対象と依存のハッシュ、GUID と local ID、アドレスを予定に含める。Git で素材と .meta の追跡状況を照合する。適用時に再取得し、別の作業ツリー、再生中、未保存シーン、Prefab 編集、設定の競合や古い予定を拒否する。設定が同じなら再インポートしない。失敗時に復元する範囲は変更した .meta、登録の場合は対象グループファイル。元の画像・音声・モデルや別グループを書き換えない。同じファイルへの並行編集を避ける。

| 用途 | 自動変更の範囲と適用前の確認 |
|---|---|
| キャラクター・アニメーション | 工兵・騎士の FBX はスキン検査が頂点を読む。読み取り設定、実寸、軸、法線、接線、圧縮、マテリアル、Avatar、ボーン、最適化を照合する。クリップ用は元クリップの存在を確かめてから取り込む。Loop・イベント・動作時間は [クリップの移行](../../docs/wiki/クリップの移行.md) を参照。 |
| 静的装備・地形 | スキンとアニメーションを含むモデルを除く。CPU で頂点を読む処理、動的なメッシュ加工や MeshCollider の調理が必要なら適用を保留する。形状と判定は本体で照合する。 |
| 色・法線・データ・UI | シェーダーの割当を見て色空間と種類を決める。UI は Sprite、3D のデータ画像は線形。Filter、解像度、圧縮、Read/Write、プラットフォーム別設定は保持する。Sprite の分割と既存 local ID を保護する。 |
| Material・Prefab | URP、割当、共有材、Variant、表示と本体、LOD、Collider、Root Motion を検品する。変更は [表示・骨格の移行](../../docs/wiki/骨格の移行.md) を経る。 |
| 短い SE・環境音・BGM | 既存の戦闘 SE と遠征の BGM・環境音の設定を基準にし、長さだけで Streaming に切り替えない。圧縮・サンプルレート・プラットフォームの Override は維持する。距離減衰・Spatial Blend・Mixer は [再生側](../../docs/wiki/アセット管理.md#音声を追加するとき) で扱う。固有の単発合図は GUID ごとの例外を予定に表示する。 |

## 直接登録と依存

[登録先](../../Assets/AddressableAssetsData/AssetGroups) と取得・解放の呼び出しを照合する。Shared_Rendering は描画の共有資産、Shared_UI は各画面の共通素材、Shared_Expedition は遠征の敵や技、Shared_ExpeditionWorld は[両遠征に共通のモデルや会話UI](#両遠征の依存を共有した結果)を扱う。Combat_Presentation は戦闘で同期生成する前に所有者が先読みする。Stage_* は区画の読み込みと解放を一組にする。ステージをまたぐ共有材は最後の所有者が離れるまで保持する。親と同じ期間だけ使うものは、親の依存として検品する。登録の owner はレビュー用の記録で、ハンドル管理の実装は呼び出し側で確認する。

同じ GUID の移動・改名やラベル変更、同じキーの再割当を自動化しない。[試験交換](../../docs/wiki/素材交換のリハーサル.md) と [登録素材の交換](../../docs/wiki/登録素材の交換.md) で既存の参照と GUID を維持する。ビルドには [リリース検査](../../tools/check_build_placeholders.py) も必要で、以下の実測は開発版の検証に限る。

## Build Layout の比較方法

[ビルドと Analyze](../../tools/ImportBuildCheck.cs) の実行ごとに Library/com.unity.addressables/buildlayout.json と Library/CaveImportDuplicates.txt をローカルに退避する。AssetBundles 用 JSON の `references.RefIds` から `type.class == "BuildLayout/Bundle"` の行の `data.FileSize` を合計し、大きい順に所属グループを調べる。重複は `DuplicatedAssets` の GUID ごとに確認する。Analyze の警告はグループとバンドルごとに同じ素材を数える。動的ロード、非公開パッケージの収録、メモリ解放の時点は別に調べる。

### #691 の適用記録

`feddb1c5` を基準に Linux Editor、StandaloneLinux64、Default プロファイル、Default Build Script で比較。対象は通常遠征と暁鐘遠征の EngineerChief で使う静的な EngineerPackFit.fbx。8,040頂点、Animator・クリップなし。PackSocket に取り付ける ToolPack のアニメーション取り込みと Read/Write を無効にした。変更後に同じ予定を再取得し、差分0と GUID、3つの local ID、依存の一致を確認した。戦闘 SE、工兵の色画像と革、騎士のデータ画像、UI、短い合図、BGM、環境音は実素材を調べた。実プロジェクト用の法線画像と地形 FBX は未入手。法線の設定試験には色画像の複製を使った。

| 測定項目 | 変更前 | 変更後 |
|---|---:|---:|
| バンドル数 | 165 | 165 |
| 全バンドルの合計バイト数 | 217,955,408 | 217,851,776 |
| 通常遠征シーンのバンドル | 95,999,232 | 95,947,408 |
| 暁鐘遠征シーンのバンドル | 95,962,448 | 95,910,640 |
| 重複 GUID 数 / Analyze 警告行数 | 150 / 1,999 | 150 / 1,999 |
| 工具袋 Mesh の Editor メモリ | 824,120 B | 824,120 B |
| 読み込み済みの工兵長 Prefab を100回取得した合計 | 0.6381 ms | 0.4836 ms |

メモリは `Profiler.GetRuntimeMemorySizeLong`、取得は `AssetDatabase.LoadAssetAtPath<GameObject>` の反復を Stopwatch で各1回計時した。キャッシュ済みの測定であり、Player の初回ロードの改善は未確認。2バンドルに同じ工具袋が含まれる。共有化すると読み込みや解放の単位が変わるためグループを維持した。Dialogue System の依存も前後とも20パスで、成果物や生ログはコミットしない。

640×640 のプレビューで同じカメラと照明の前後3組の描画がバイト単位で一致。外接箱、ツールの取付先、Idle と Walk、Root Motion 無効も維持した。工兵長は表示素材で、戦闘用の `cave profile` にそのまま渡すと変更前から戦闘パラメーター4件、ShotAnchor、姿勢の指摘がある。戦闘用の完成体として登録しない。[召喚用表示の試験](../../Assets/Tests/EditMode/VisualAssemblyTests.cs) で移植時の足元・身長・腕・発射点と制御を別に照合する。既存ビルドを使う PlayMode で実際のカタログ、区画往復、読み込み中の解放と所有者破棄を確認した。

参考にした [Scenario](https://github.com/martjay/Scenario-Agent-Skills/blob/main/skills/game-engines/unity/scenario-unity-pipeline-automation/SKILL.md) と [Unity-Skills](https://github.com/Besty0728/Unity-Skills/tree/main/SkillsForUnity/unity-skills~/skills) はいずれも MIT。前者の検証版は Unity 6.3。後者の importer・addressables・addressables-design から用途判定、個別検証、寿命別の登録と再実行時の確認を参考にした。バージョン差は導入版の [Addressables](https://docs.unity3d.com/Packages/com.unity.addressables@4.2/manual/index.html) と Editor API で照合した。

### 両遠征の依存を共有した結果

#691 の適用後を基準に、同じ Linux Editor・ビルダーで再計測した。大きな工兵・騎士のモデル、材質や共通の会話 UI は [本編用グループ](../../Assets/AddressableAssetsData/AssetGroups/Shared_ExpeditionWorld.asset) のルートから参照する。画像、音声、クリップのすべてを直接登録する必要はない。登録済みのキー・ラベルは変えず、タイトル曲はシーンとは別に個別梱包し、区画をまたぐ描画と技はそれぞれ Shared_Rendering と Shared_Expedition に収める。

| Build Layout と Analyze | 変更前 | 変更後 |
|---|---:|---:|
| バンドル数 | 165 | 167 |
| 合計バイト数 | 217,851,776 | 119,348,864 |
| 重複 GUID 数 / 警告行数 | 150 / 1,999 | 0 / 0 |
| 依存込みの通常遠征（B） | 101,719,936 | 101,992,496 |
| 依存込みの暁鐘遠征（B） | 101,683,168 | 101,958,000 |

各シーンの Dependencies を再帰的にたどり、同じバンドルは一度だけ加算した。総量は 98,502,912 B 減り、各本編の読み込み対象は約 0.27 MB 増えた。これは圧縮後のファイル量で、実行時のメモリ使用量とは異なる。本編専用の 96,087,872 B のバンドルに依存するのは両本編のみ。タイトル、戦闘の先読み単体や個別区画からは引かない。ハンドルは従来のシーン所有者が解放する。素材交換時には再度、重複数と依存先の両方を確認する。

### Linux Player での区画読み込み

[測定手順と結果](../../docs/reports/experiments/2027-01-02_expedition-linux-player.md)。計測コードはビルド用コピーへの追加と起動時の有効化を両方指定したときだけ動く。通常遠征の新規開始後、区画 A・B の素材を確認し、A だけを解放して再入場する。シーンとハンドルの状態を検証する。割り当て済みメモリ、予約済みメモリ、プロセスの最大常駐メモリを区別し、バンドルの総容量から実行時の削減量を推定しない。
