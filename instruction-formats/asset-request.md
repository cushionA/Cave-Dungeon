# Asset Request 指示フォーマット

このフォーマットを使用して、必要アセットをリストアップする。

工兵の表示を依頼する場合は、[表示検査](../docs/wiki/アセット管理.md#工兵の表示を交換する前に) に合わせ、基準 Prefab・対象 Variant・骨格と Avatar・Controller の入力名と型・技別 Motion と Mask・被弾／死亡姿勢・発射点を Notes に記載する。流用する項目と個別調整する項目、素材到着・接続・実行試験・目視の状況を分ける。

## フォーマット

```
# Asset Request: [機能名/シーン名]

## Required Assets

| ID | Type | Description | Format | Priority |
|----|------|-------------|--------|----------|
| A### | [Sprite/Model/Audio/Animation/Material/Texture] | [説明] | [ファイル形式+仕様] | [High/Medium/Low] |

## Placement Map

- [AssetID]: [配置パス] → [対象GameObject].[対象コンポーネント].[対象プロパティ]

## Notes
- [補足情報]
```

## Type 一覧

| Type | 説明 | 一般的なFormat |
|------|------|---------------|
| Sprite | 2Dスプライト画像 | PNG, 2^n px |
| Model | 3Dモデル | FBX, embedded materials |
| Audio | 音声ファイル | WAV(SFX), MP3(BGM) |
| Animation | アニメーションクリップ | .anim |
| AnimatorController | アニメーターコントローラー | .controller |
| Material | マテリアル | .mat |
| Texture | テクスチャ | PNG/TGA, 2^n px |
| Font | フォント | TTF/OTF |
| ScriptableObject | データアセット | .asset |

## 使用例

```
# Asset Request: 遠征中の騎士

## Required Assets
| ID | Type | Description | Format | Priority |
|----|------|-------------|--------|----------|
| A001 | Model | 騎士の全身、足裏を原点とする | リグ付き FBX | High |
| A002 | Material | 鎧の表面 | URP 対応 .mat | High |
| A003 | Animation | 待機から歩行への遷移 | .anim | High |

## Placement Map
- A001 は対象 Prefab の表示用の子に配置する。移動ルートの CharacterController は維持する。
- A002 は鎧メッシュの対応するマテリアルスロット、A003 は既存の Animator の歩行状態に割り当てる。

## Notes
対象の実寸、足元の接地、旋回、ルート移動の二重適用を確認する。実際の ID と参照は designs/asset-manifest.json に合わせる。
```
