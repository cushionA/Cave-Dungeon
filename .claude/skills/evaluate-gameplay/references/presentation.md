# 混戦で伝わるか

同じカメラ位置と品質で、単体、味方が横切る瞬間、敵の予告が重なる瞬間を比べる。無音や描画なしの環境は未確認にする。

- [描画設定](../../../../ProjectSettings/GraphicsSettings.asset) と [品質別設定](../../../../ProjectSettings/QualitySettings.asset) の有効な URP とカメラを確認する。公式 light-scene / urp-postprocessing で逆光、影、露出や発光を一つずつ変える。明暗両方で床予告の端、敵の溜めと発射点、味方の輪郭が区別できるか。崖や別階へ投影されないか。HUD込みとカメラ単独の画像は区別する。
- 回避の予告は命中前に読めたかを調べる。床の上下に同じ位置関係を作り、味方の横断あり・なしと無音時を比較する。初見者は案ごとに分け、判定前に範囲外へ移動できた人数／危険な床で試した人数と、安全な階で誤って避けた人数／その階で試した人数を併記する。攻撃中断時も印が消えるか確認する。
- VFX の開始・消滅を当たり判定の時刻と照合する。シェーダー、共通マテリアルの参照、透明の重なり、個体別複製、描画回数とフレーム時間を同じ人数・同じ端末で測る。色だけに頼らず形や動きでも予告する。

## 遠征の音量と出力先

- [音源ごとの設定](../../../../Assets/MyAsset/Runtime/Audio/ExpeditionAudioChannelSource.cs) は明示した出力先を優先し、なければ [起動時の設定](../../../../Assets/MyAsset/Runtime/Audio/ExpeditionAudioRouting.cs) から Music → BGM、Ambience → Ambience、SoundEffects → SE を解決する。[割当](../../../../Assets/MyAsset/Data/Audio/ExpeditionAudioRouting.asset)と[ミキサー](../../../../Assets/MyAsset/Data/Audio/Expedition.mixer)を照合する。静的な AudioSource の空欄だけで接続漏れと判定しない。
- 制作時の音量、フェード倍率、端末のカテゴリ音量を別々に追う。[BGMと環境音](../../../../Assets/MyAsset/Runtime/Audio/ExpeditionMusicAmbiencePlayer3D.cs) は交差フェード中の両方と再有効化、効果音は再生中と次の一音を確認する。回帰は [出力先](../../../../Assets/Tests/EditMode/ExpeditionAudioPlayerTests.cs)、[設定保存](../../../../Assets/Tests/PlayMode/ExpeditionAudioDisplaySettings3DPlayTests.cs)、[戦闘音](../../../../Assets/Tests/PlayMode/SpatialCombat3DPlayTests.AudioSettings.cs) を選ぶ。
- 聞こえ方は音量、出力先、リスナー位置を固定し、近い・遠い・背後からの警告を単発と混戦で聴く。距離減衰、同時発音、聞き分けられた数／発生数を記す。音が出ない環境では設定と再生経路の検査結果だけを報告する。
