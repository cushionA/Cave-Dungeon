# 洞窟の人型エネミー

武器を持たせて動きを確認する場合は、亡霊騎士のリグを流用した[4体の動作確認版](../../../model-plan.md#寄生騎士と寄生射手の動作確認)を使う。[Unityパッケージ](../../ExpeditionCombat/SisterGame-ExpeditionCombat.unitypackage)・[サーベルの剣撃動画](../../ExpeditionCombat/Previews/SaberSlash.mp4)。下表は武器なしの素体。

| モデル | Unity向けFBX | Blender検品 | 三角形 | 骨 |
|---|---|---|---:|---:|
| 寄生騎士ボス | [boss-humanoid.fbx](boss-humanoid.fbx) | [Tポーズ](previews/boss-front.png)・[ポーズ変更](previews/boss-posed.png) | 100,000 | 32 |
| サーベル兵 | [parasite-saber-humanoid.fbx](parasite-saber-humanoid.fbx) | [Tポーズ](previews/parasite-saber-front.png)・[ポーズ変更](previews/parasite-saber-posed.png) | 75,999 | 26 |
| 槍盾兵 | [parasite-pike-humanoid.fbx](parasite-pike-humanoid.fbx) | [Tポーズ](previews/parasite-pike-front.png)・[ポーズ変更](previews/parasite-pike-posed.png) | 75,999 | 26 |
| 寄生射手 | [parasite-archer-humanoid.fbx](parasite-archer-humanoid.fbx) | [Tポーズ](previews/parasite-archer-front.png)・[ポーズ変更](previews/parasite-archer-posed.png) | 76,000 | 26 |
| なれ果て | [delver-revenant-humanoid.fbx](delver-revenant-humanoid.fbx) | [Tポーズ](previews/delver-revenant-front.png)・[背面](previews/delver-revenant-rear.png)・[ポーズ変更](previews/delver-revenant-posed.png) | 76,000 | 25 |

同名のGLBはPBRマップ入り、Blendは編集用。Hi3Dから取得した原本は `*-hi3d-raw.glb` に保存。FBXには2Kのベースカラーを埋め込み、Unity用の [Metallic/Smoothnessマップ](unity-textures/) は別添。なれ果ての背側のスカーフ補正には無地素材を使う。

既存騎士に合わせた主要骨名、足元原点とTポーズで、5体ともBlenderでGLB・FBXを再読み込みした。各頂点のウェイトは最大4本で、未割り当ては0。ボスは6本の翼骨を持つ。ボス、サーベル兵、槍盾兵、寄生射手はHips配下の `TailSocket` から背の尾を接続できる。腕を下ろしたときに射手とサーベル兵の肘装甲が伸びる問題を修正した。なれ果ては正面軸を他の4体と揃え、後背に重複した面頬をスカーフに整えた。左右の手に武器は付けていない。

生成は公式Hi3D MCPに4方向PNGを渡し、v3.0 Qualityで行った。生成は5件、見積もり合計は227クレジット。タスクIDと個別の見積もりは [ボスと槍盾兵](submissions.json)、[残り3体](submissions-wave2.json)に記録している。
