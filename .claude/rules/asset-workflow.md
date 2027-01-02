---
description: Asset placeholder, Addressable management, and binding workflow rules
---

# アセットワークフロー規約

素材の新規導入・再インポート・設定変更・Addressables 登録は [import-assets](../skills/import-assets/SKILL.md) から始める。[用途と設定の根拠](../../designs/systems/AssetImport.md) に沿って既存の例外と差分を確認する。

## 3D素材の基準

現行の遠征では [素材一覧](../../designs/asset-manifest.json) の `target` から実際の使用箇所を開く。旧2D試作の [asset-spec.json](../../designs/asset-spec.json) にある PPU、タイル、平行投影の値を3Dの縮尺に換算しない。

| 用途 | 交換前後に照合するもの |
|---|---|
| モデル | [実寸とスケール](architecture.md#非均等スケール禁止) に従い、対象の CharacterController の足元・高さ・半径と見た目を比較する。[表示ルート](../../Assets/MyAsset/Runtime/Character/CharacterActor3D.cs) 配下の Body、射出位置 ShotAnchor、Animator と Controller、個体ごとの Attack Motions は機能を使う個体で確認する。[身体の再生設定](../../designs/systems/WeaponSystem.md#3dのモーション再生) |
| Prefab | [既存の派生元と上書き範囲](template-usage.md) を調べ、外見の子を替えてもルートの戦闘設定・当たり判定を保つ。[地域別の交換例](../../docs/reports/experiments/long-expedition-chapters.md#調整と素材の差し替え) |
| MotionDefinition | [技の定義](../../Assets/MyAsset/Core/ScriptableObjects/MotionDefinition.cs) で予備・有効・復帰の時間と Clip、レイヤー、マスクを確認する。身体側の上書きと技側のどちらを使うかは [再生の契約](../../designs/systems/WeaponSystem.md#3dのモーション再生) で確認する。 |
| Material | 対象 Renderer のスロットと共有範囲を確認する。区画固有の床材と [Shared_Rendering](../../Assets/AddressableAssetsData/AssetGroups/Shared_Rendering.asset) を区別し、別区画への波及を確認する。 |
| UI | 対象 UIDocument の PanelSettings と [既存のUXML・USS](../../Assets/MyAsset/UI) を基準にし、[解像度差と操作の確認](game-ui.md) を行う。 |

共通のモデル寸法や描画予算は未確定。体格・装備・カメラ距離で必要な値が変わるため、[工兵などでの比較 #647](https://github.com/cushionA/Cave-Dungeon/issues/647) と [交換前後のプレビュー #648](https://github.com/cushionA/Cave-Dungeon/issues/648) で判断する。

## 仮素材（Placeholder）ルール
- アセットが未準備の場合、プレースホルダーで実装を進める
- 名前の目印は「仮素材である」ことだけを示す。目印は次の 2 つだけで、種類が増えても増やさない
  - シーンや Prefab の中の GameObject: `[PLACEHOLDER]` で始める（例: `[PLACEHOLDER] Expedition sister`）
  - 仮素材のファイル: 名前を `PLACEHOLDER_` で始める（例: `PLACEHOLDER_ExpeditionBody3D_BoltMotion.asset`）
- 種類（`type`）、使う機能、差し替え先、優先度は、名前ではなく [差し替え待ちの素材一覧](../../designs/asset-manifest.json) に書く。新しい種類の仮素材は [要求の書式](../../instruction-formats/asset-request.md) と照合する
- コンポーネントや Addressables のラベルでは仮素材を区別しない
- プレースホルダーのビジュアル:
  - Sprite: マゼンタ色の四角形
  - 3Dモデル: Cubeプリミティブ（マゼンタ色マテリアル）
  - Audio: 無音クリップ
- Addressables から読む仮素材は、本番素材と同じグループに、本番と同じアドレスで登録する（差し替えでアドレスを変えない）

## アセット要求リスト
- 新機能実装時、必要アセットを `instruction-formats/asset-request.md` フォーマットで記録
- 各アセットにID、タイプ、説明、フォーマット、優先度、Addressableアドレスを記載
- 差し替え待ちの素材は `designs/asset-manifest.json` が正本。`python tools/feature-db.py add-asset` で登録すると、ローカルの DB と一覧ファイルの両方に入る。一覧ファイルはコミットして共有する。仮素材を新しく作ったときも登録する。登録漏れは `python tools/feature-db.py check-asset-manifest` が検出し、PR の CI で失敗する（項目と取り込み方は [/bind-assets](../skills/bind-assets/SKILL.md)）

## アセット配置先の命名規則
```
Assets/
├── Sprites/[カテゴリ]/[アセット名].png
├── Models/[カテゴリ]/[アセット名].fbx
├── Animations/[カテゴリ]/[アセット名].anim
├── Audio/
│   ├── BGM/[アセット名].mp3
│   └── SFX/[アセット名].wav
├── Materials/[カテゴリ]/[アセット名].mat
└── Prefabs/[カテゴリ]/[アセット名].prefab
```

## 本番アセット差替え手順
先に [影響範囲と共有欄](../../docs/wiki/アセット管理.md) を調べる。Unity で追加の欄を交換する場合は元の行を未完了で残し、以下の手動完了は行わない。

1. アセットを上記ディレクトリ規則に従って配置
2. 直接取得する素材だけを Addressables に登録する。依存素材は親との保持期間を照合する。
3. `/bind-assets` を実行（差し替え待ちは `designs/asset-manifest.json` を取り込んで確認する）
4. 一覧の差し替え先（`target`）を差し替え、シーンまたはPrefabに保存した参照を確認
5. `[PLACEHOLDER]` プレフィックスと、ファイル名の `PLACEHOLDER_` を除去
6. 確認できた素材を `python tools/feature-db.py bind <asset_id>` で完了にする。一覧ファイルも差し替え済みになるので、アセットと一緒にコミットする。ファイルのコピー時点では差替え待ちとして追跡する。

---

登録済みの仮ファイルを全配置で交換する場合、[試験交換と復元](../../docs/wiki/素材交換のリハーサル.md) と [GUID を維持する手順](../../docs/wiki/登録素材の交換.md) を使う。一部だけの交換と区別し、復旧番号と対象のテストを確認する。

# Addressable アセット管理規約

## 基本方針
- 取得単位に合わせて Addressables で管理する。Prefab やシーンの依存素材を機械的に個別登録しない。
- ランタイムのアセット参照は `AssetReference` / `AssetReferenceT<T>` を使用する
- Editor専用の処理（ビルドツール等）のみ `AssetDatabase` の使用を許可する
- 直接参照（Inspector drag & drop）はシーン内の常駐オブジェクト間のみ許可

以下のグループ・ラベル表は設計例を含む。現行3Dの登録は [グループ実体](../../Assets/AddressableAssetsData/AssetGroups) と [取得経路](../../docs/wiki/アセット管理.md#3d遠征で使うローカル素材) を参照する。

## グループ設計

### グループ分割基準

| グループ名 | 内容 | パッキング | ロードタイミング |
|------------|------|-----------|----------------|
| `Core` | 起動時に必要なアセット（UI基盤、共通マテリアル） | Pack Together | 起動時プリロード |
| `Player` | プレイヤー関連（スプライト、アニメーション、SE） | Pack Together | タイトル画面で先行ロード |
| `Enemies` | 敵キャラ関連 | Pack Separately | ステージロード時 |
| `Stage_[ID]` | ステージ固有アセット（タイル、背景、BGM） | Pack Together | ステージ選択時 |
| `UI` | UI画面固有のアセット | Pack Separately | 画面遷移時 |
| `Audio_BGM` | BGM（大容量のため分離） | Pack Separately | シーン遷移時 |
| `Audio_SFX` | SE（頻繁にアクセス） | Pack Together | 起動時プリロード |
| `Events` | イベントシーン用アセット | Pack Separately | イベント発火時 |
| `Debug` | デバッグ専用アセット | Pack Together | エディタ/開発ビルドのみ |

### グループ追加基準
- 新ステージ追加時: `Stage_[ID]` グループを作成
- 単一グループが **50MB** を超えたら分割を検討
- ロードタイミングが異なるアセットは別グループ

## ラベル（タグ）体系

### 用途別ラベル

| ラベル | 用途 | ビルド除外 |
|--------|------|-----------|
| `preload` | 起動時にプリロードするアセット | No |
| `on-demand` | 必要時にロードするアセット | No |
| `debug` | デバッグ専用アセット（ギズモ、テスト用） | **Yes（リリース時）** |
| `dev-only` | 開発ビルド専用（プロファイラ用等） | **Yes（リリース時）** |

### コンテンツ種別ラベル

| ラベル | 対象 |
|--------|------|
| `sprite` | スプライト画像 |
| `animation` | AnimationClip / AnimatorController |
| `audio-bgm` | BGM |
| `audio-sfx` | SE |
| `prefab` | プレハブ |
| `tilemap` | タイルマップ用タイル |
| `material` | マテリアル |
| `timeline` | Timelineアセット |

### ゲームコンテキストラベル

| ラベル | 対象 |
|--------|------|
| `stage-[ID]` | 特定ステージで使用（例: `stage-1-1`） |
| `event-[ID]` | 特定イベントで使用 |
| `boss` | ボス関連アセット |
| `common` | 複数箇所で共用するアセット |

### ラベル付与ルール
- 各アセットに **用途ラベル1つ** + **種別ラベル1つ** + **コンテキストラベル0個以上** を付与
- 例: プレイヤーのidle スプライト → `preload` + `sprite` + `common`
- 例: ステージ1-1のBGM → `on-demand` + `audio-bgm` + `stage-1-1`
- 例: デバッグ用ヒートマップ表示 → `debug` + `material`

## アドレス命名規則

### フォーマット
```
[種別]/[カテゴリ]/[アセット名]
```

### 種別プレフィックス

| プレフィックス | 対象 | 例 |
|---------------|------|-----|
| `sprite` | スプライト | `sprite/player/idle` |
| `anim` | アニメーション | `anim/player/run` |
| `sfx` | SE | `sfx/attack/slash` |
| `bgm` | BGM | `bgm/stage/forest` |
| `prefab` | プレハブ | `prefab/enemy/slime` |
| `tile` | タイル | `tile/terrain/grass` |
| `mat` | マテリアル | `mat/effect/glow` |
| `ui` | UI用アセット | `ui/hud/healthbar` |
| `timeline` | Timeline | `timeline/event/opening` |

### 命名ルール
- すべて小文字、区切りは `/`（Addressableのパスセパレータ）
- 単語間の区切りはハイフン `-`（例: `sprite/player/idle-left`）
- ファイルパスではなく論理的な名前を使用する
- NG: `Assets/Sprites/Player/idle.png` → OK: `sprite/player/idle`

## ランタイムロード規約

### AssetReference の使用
```csharp
// SerializeFieldでInspectorから設定
[SerializeField] private AssetReferenceSprite _playerSprite;
[SerializeField] private AssetReferenceGameObject _enemyPrefab;

// ロード（awaitパターン）
Sprite sprite = await _playerSprite.LoadAssetAsync<Sprite>().Task;

// 解放（不要になったら必ず呼ぶ）
_playerSprite.ReleaseAsset();
```

### アドレス文字列での動的ロード
```csharp
// ステージ固有アセットなど、動的に決まる場合のみ使用
AsyncOperationHandle<Sprite> handle = Addressables.LoadAssetAsync<Sprite>("sprite/enemy/slime");
Sprite result = await handle.Task;

// 解放
Addressables.Release(handle);
```

### ラベルによる一括ロード
```csharp
// ステージ切替時にステージアセットを一括プリロード
AsyncOperationHandle<IList<Sprite>> handle =
    Addressables.LoadAssetsAsync<Sprite>("stage-1-1", null);
IList<Sprite> sprites = await handle.Task;

// ステージ終了時に一括解放
Addressables.Release(handle);
```

### ロード・解放の原則
- **ロードしたアセットは必ず解放する**（参照カウント管理）
- `OnDestroy()` または `OnDisable()` で解放処理を入れる
- シーン遷移時は `Addressables.Release()` で明示解放
- `Addressables.InstantiateAsync()` で生成した場合は `Addressables.ReleaseInstance()` で破棄

## ビルド除外ルール

### 仮素材はリリース前に差し替える
仮素材はラベルやグループで除外しない。リリースビルドの前に `bash .claude/hooks/pre-build-validate.sh --release` を実行し、ビルド対象のシーンとそこから参照する素材（Addressables のカタログに含まれるものを含む）に、名前の目印（`[PLACEHOLDER]`、`PLACEHOLDER_`）が残っていれば失敗させる。残っている仮素材は、差し替えるか参照を外してからリリースする（[フックの説明](unity-hooks.md)）。

### リリースビルド時に除外するラベル
- `debug` — デバッグ専用アセットはリリースに含めない
- `dev-only` — 開発ビルド専用アセット

### 除外方法
- Addressable グループ設定の `Include in Build` を条件コンパイルで制御
- またはビルドスクリプトで `Debug` グループを除外
```csharp
#if !UNITY_EDITOR && !DEVELOPMENT_BUILD
// Debug グループをビルドから除外
#endif
```

### デバッグアセットのガード
```csharp
// ランタイムでデバッグアセットを参照するコードには条件コンパイルを付ける
#if UNITY_EDITOR || DEVELOPMENT_BUILD
    AsyncOperationHandle<GameObject> debugHandle =
        Addressables.LoadAssetAsync<GameObject>("prefab/debug/heatmap-overlay");
#endif
```

## Editor専用コード（AssetDatabase使用許可範囲）

`AssetDatabase` を使ってよいのは、ビルドに含まれない次のコードだけ:
- Editor 専用アセンブリ（asmdef の対象プラットフォームが Editor だけのもの）の中。いまは `Assets/MyAsset/Editor/`（`GameCode.Editor`。例: `CavePlayerBuilder.cs`、`GameEditorTools.cs`）と `Assets/Tests/EditMode/`（`Game.Tests.EditMode`）
- ほかのアセンブリでは、`#if UNITY_EDITOR` で囲んだ部分（例: `Assets/MyAsset/Core/ScriptableObjects/ActionDefinition.cs`、PlayMode テスト）

ランタイムコードでの `AssetDatabase` 使用は禁止。

## Addressable 導入チェックリスト（新規プロジェクト設定時）

1. [ ] Package Manager から `com.unity.addressables` をインストール
2. [ ] `AddressableAssetSettings` を作成（Window > Asset Management > Addressables > Groups）
3. [ ] 上記グループ設計に従ってグループを作成
4. [ ] `Debug` グループを作成し、リリース除外設定を適用
5. [ ] プロファイル設定（Local / Remote パス）
6. [ ] ビルドスクリプトにラベル除外ロジックを追加
7. [ ] `.asmdef` に `Unity.Addressables` と `Unity.ResourceManager` を追加

---

# シーン遷移と Asset Lifecycle

> Sources: nice-wolf-studio/unity-claude-skills (MIT) — unity-scene-assets

## シーンアーキテクチャ戦略の選択

| 戦略 | 用途 | 特徴 |
|---|---|---|
| **Single scene** | プロトタイプ・ゲームジャム | 最速。複雑性ゼロ。すぐ限界が来る |
| **Scene-per-level** | 線形進行（プラットフォーマー、パズル）| `LoadScene(name, Single)` で切替。`DontDestroyOnLoad` なしには共有状態を持てない |
| **Additive scene composition** | オープンワールド・常駐 HUD・共有システム | 「Boot」or「Persistent」シーンが常駐、gameplay/UI シーンを additive ロード。最も柔軟、最も複雑 |

SisterGame は **Additive composition** を使う。区画のシーンは `LevelStreamingController` が additive に読み込む。

## SceneCoordinator パターン（Additive 構成）

ゲーム全体の永続状態（GameManager 等）を Persistent シーンに置き、各ステージシーンを additive にロード/アンロードする:

```csharp
public class SceneCoordinator : MonoBehaviour
{
    [SerializeField] private string persistentSceneName = "Persistent";
    private string _currentContentScene;

    public static SceneCoordinator Instance { get; private set; }

    void Awake()
    {
        if (Instance != null) { Destroy(gameObject); return; }
        Instance = this;
        DontDestroyOnLoad(gameObject);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatic() => Instance = null;

    public async Awaitable LoadContentScene(string sceneName)
    {
        if (!string.IsNullOrEmpty(_currentContentScene))
            await SceneManager.UnloadSceneAsync(_currentContentScene);

        await SceneManager.LoadSceneAsync(sceneName, LoadSceneMode.Additive);
        _currentContentScene = sceneName;

        // ★ 重要: SetActiveScene を忘れると新規スポーンが Persistent 側に行ってしまう
        SceneManager.SetActiveScene(SceneManager.GetSceneByName(sceneName));
    }
}
```

**罠**: `SceneManager.SetActiveScene` を忘れると、`Instantiate` した新規オブジェクトが Persistent シーンに置かれ、誤った lightmap / navmesh / unload 挙動になる。Additive ロード後は必ず呼ぶ。

## ローディング画面と AsyncOperation

### `AsyncOperation.progress` は **0.9 で止まる罠**

`allowSceneActivation = false` の状態では `progress` は最大 **0.9** までしか上がらない。100% 表示にしたいなら正規化が必要:

```csharp
var loadOp = SceneManager.LoadSceneAsync(sceneName, LoadSceneMode.Additive);
loadOp.allowSceneActivation = false;

while (loadOp.progress < 0.9f)
{
    // 0-1 に正規化（0.9 を 1.0 として扱う）
    float normalizedProgress = Mathf.Clamp01(loadOp.progress / 0.9f);
    onProgress?.Invoke(normalizedProgress);
    await Awaitable.NextFrameAsync(destroyCancellationToken);
}

// アクティベート（即座にシーン切替）
loadOp.allowSceneActivation = true;
while (!loadOp.isDone)
    await Awaitable.NextFrameAsync(destroyCancellationToken);
```

### 最低表示時間の保証
ローディング画面のフラッシュ防止には `Time.realtimeSinceStartup` を使う（`Time.time` は `timeScale` 影響を受ける）:

```csharp
float startTime = Time.realtimeSinceStartup;
// ... ロード処理 ...
float elapsed = Time.realtimeSinceStartup - startTime;
if (elapsed < minimumLoadScreenTime)
    await Awaitable.WaitForSecondsAsync(minimumLoadScreenTime - elapsed, destroyCancellationToken);
```

## Addressables ハンドル解放の罠

### Instance がまだ生きているうちに Release しない
ハンドル `Release` 時に instantiated オブジェクトがまだ参照していると、ピンク マテリアル（best case）or クラッシュ（worst case）になる。

```csharp
// NG: GameObject 破棄前に Release
Addressables.Release(handle);
Destroy(spawnedEnemy); // 既にマテリアルがピンク

// OK: GameObject 破棄を完了してから
Destroy(spawnedEnemy);
await Awaitable.NextFrameAsync(); // Destroy 完了待ち
Addressables.Release(handle);

// または InstantiateAsync を使えば自動追跡される
var instance = await Addressables.InstantiateAsync(key).Task;
// ... 使用 ...
Addressables.ReleaseInstance(instance); // ハンドルも自動解放
```

## 詳細リファレンス

シーン遷移 / 資産プリロード / Resources → Addressables 移行チェックリストの完全版は:
`@.claude/refs/external/nice-wolf-studio/unity-scene-assets/SKILL.md`
