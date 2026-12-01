# System: LevelStreaming
Section: 1 — MVP

## 責務
エリア境界のトリガーによるAdditive Scene Loadingでシームレスなエリア遷移を実現する。

## 依存
- 入力: MapSystem（AreaBoundary）、プレイヤー位置
- 出力: シーンのロード/アンロード、OnAreaTransitionイベント

## コンポーネント構成
| コンポーネント | 責務 | MonoBehaviour? |
|--------------|------|---------------|
| LevelStreamingManager | シーンロード/アンロードの統括 | No (GameManager保持) |
| AreaTrigger | エリア境界のTrigger検知 | Yes |
| SceneRegistry | エリアID→シーン名のマッピング | No (ScriptableObject) |

## シームレス遷移フロー
```
1. プレイヤーがAreaTrigger (Collider2D, IsTrigger=true) に進入
2. AreaTrigger → LevelStreamingManager.RequestLoad(nextAreaId)
3. SceneManager.LoadSceneAsync(sceneName, LoadSceneMode.Additive)
4. ロード完了 → 新エリアのルートオブジェクトを有効化
5. プレイヤーが前エリアのTriggerから十分離れたら
6. SceneManager.UnloadSceneAsync(previousAreaId)
7. OnAreaTransition発火
```

## エリア配置
```
[エリアA (Scene)] ─── [AreaTrigger] ─── [エリアB (Scene)]
                       ↕ overlap zone
                  両方のシーンが同時にロードされている領域
```

- オーバーラップゾーン: 境界前後のチャンクが両方表示される
- アンロード条件: プレイヤーがオーバーラップゾーンを完全に抜けたら

## SceneRegistry
```csharp
[CreateAssetMenu]
public class SceneRegistry : ScriptableObject
{
    [Serializable]
    public struct AreaEntry
    {
        public string areaId;
        public string sceneName;        // Addressable or Build Settings name
        public string[] adjacentAreaIds; // 隣接エリア（先行ロード候補）
    }

    public AreaEntry[] areas;
}
```

## 機能分解
| 機能名 | 説明 | テスト種別 | 優先度 |
|--------|------|-----------|--------|
| Additiveシーンロード | 非同期シーンロード | PlayMode | High |
| シーンアンロード | 離脱エリアの非同期アンロード | PlayMode | High |
| AreaTrigger検知 | Collider2Dトリガーによるエリア検出 | PlayMode | High |
| オーバーラップ管理 | 両エリア同時存在の制御 | PlayMode | Medium |
| 先行ロード | 隣接エリアのバックグラウンドプリロード | PlayMode | Low |

## 設計メモ
- 各エリアは独立したUnityシーン（.unity）
- GameScene（永続シーン）+ エリアシーン（Additive）の構成
- プレイヤー・仲間・UIは永続シーンに属する（DontDestroyOnLoad不要）
- ロード中のフリーズ回避: 非同期ロード + allowSceneActivation制御

## 3D遠征の会話・依頼・遭遇

騎士とその依頼ジャーナルは永続シーンに置く。隣接区画のNPC、依頼目標、遭遇は同じ物理世界で、かつ `LevelStreamingController` が利用中の区画として管理している間に利用できる。先読みのみの区画は通常移動または転移で利用を開始してから対象になり、アンロード要求が受理された区画は解放完了を待たず対象から外れる。

区画に配置した会話・店のNPCは近くにいれば操作の候補に加わる。操作を押し始めたときの相手と騎士の登録世代を確認し、完了時にも範囲と利用状態を調べる。セーブが復元されたら、以前の押下と処理待ちの操作は失効する。区画の依頼人はシーン間参照なしで永続シーンの騎士と依頼ジャーナルを使う。目標の到達と報告はそのジャーナルの節を一度ずつ進める。

加算区画の遭遇は騎士がその区画の床に着いてから自動開始する。同じシーンの騎士を直接指定した場合は、騎士と目標を利用できる時点で自動開始する。セーブ復元中や目標の有効化前などに開始できなかった場合は、条件がそろうまで待つ。進行中は開始時の登録世代とセーブの復元状態を照合し続ける。世代の変更、セーブの復元、区画の解放で試行を中止する。終了通知は試行ごとに一度だけ送り、区画にいる間に自動開始を繰り返さない。

集団戦は同じ区画の遭遇試行が確認した騎士を使う。騎士は所属シーンを保ったまま区画の目撃・攻撃の対象になり、区画の敵への標的指定も発令できる。遭遇試行が終了したら、騎士の集団戦号令の受付も終了する。

通常移動でも、解放を始めた区画に引き返した場合は解放完了後に一度だけ読み直す。方向付きの境界は、騎士が中に留まって逆方向へ向きを変えた場合も検出する。

ビルドに登録した区画の重複判定とUnityの読み込みには完全なシーンパスを使う。永続区画の公開名は設定値を保ち、加算区画の通知にはそのロードを最初に要求した名前を使う。フラグの保存キーは従来どおり活動区画に設定されたマップIDを使う。短いシーン名は登録先が一意なら同じ区画を指し、同名の区画を区別するには完全パスを指定する。ロード失敗時のフォールバックにも同じロードと所有管理を使い、到着後は通常の区画と同じ条件で解放する。フォールバック自体をロードできなかった場合はそこで停止する。
