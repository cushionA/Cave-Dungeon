# 通常遠征の区画を Linux Player で読み込む

## 何を確認したか

共有バンドル導入後の `57903d91` に仲間 AI・保存の変更を加えた版で、[計測コード](../../../tools/ExpeditionPlayerProbe.cs) をビルド時だけ追加した。再挑戦での旧ボタンの無効化はこのビルド以降の変更で、計測経路では再挑戦を選んでいない。Unity 6000.7.0f1、StandaloneLinux64、非 Development のモック、Mono、Managed Stripping Disabled。ビルドレポートの総サイズは 239,815,805 B。[Build Layout の比較](../../../designs/systems/AssetImport.md) で数えた Addressables のバンドル合計とは対象が違う。

タイトルの空き枠に決定入力を送り、通常遠征を開始する。区画 A と B をこの順で要求し、各シーンと床材の保持を確認する。A を解放した時点で A の床材を参照できず、B の参照が残ることを検査し、A を読み直す。移動は再現せず、区画の要求を直接呼ぶ。オートセーブと描画の完了までは待たない。

## 再現手順

[ビルド準備](../../../.claude/skills/build-game/SKILL.md) を済ませ、作業ツリーの外に新しい出力先を用意する。例は Xvfb を使う Linux での実行。計測用オプションを省くとスクリプトは入らない。別モード、別シーン指定、Linux 以外の対象との組み合わせは拒否する。

```bash
work=$(mktemp -d)
xvfb-run -a -s '-screen 0 1280x720x24' python3 -B tools/build_player.py \
  --mode mock --target StandaloneLinux64 --scenes expedition --expedition-probe \
  --output "$work/Expedition.x86_64" --report "$work/report.json"
for attempt in 1 2 3; do
  LP_NUM_THREADS=3 xvfb-run -a -s '-screen 0 1280x720x24' \
    python3 -B tools/run_expedition_probe.py "$work/Expedition.x86_64" || break
done
```

[起動スクリプト](../../../tools/run_expedition_probe.py) は毎回、XDG の設定・データ・キャッシュ用の一時ディレクトリを作る。子プロセスで `CAVE_PLAYER_PROBE=1` と `CAVE_ENTRY_TIMING=1` を有効化し、終了後に一時領域を削除する。通常の保存先で直接実行しない。計測する Player は自分でビルドしたものを指定する。

## 2027-01-02 の測定

Linux、4 CPU 相当、メモリ上限 16 GiB、Xvfb、Mesa llvmpipe（LLVM 19.1.7）、OpenGL Core、800 × 450、等速、音声出力なし。Editor の並行実行を避け、同一ビルドを 3 回起動した。OS のファイルキャッシュは保持される。

| 区間 | 1回目 ms | 2回目 ms | 3回目 ms | 中央値 ms | 使用 MiB | 予約 MiB | Mono 使用 MiB |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| title | 759.2 | 1,221.9 | 1,286.8 | 1,221.9 | 186.4 | 279.8 | 5.5 |
| world | 6,260.5 | 4,669.6 | 5,216.4 | 5,216.4 | 317.4 | 555.8 | 12.1 |
| passage-a | 2,690.8 | 2,464.1 | 2,285.5 | 2,464.1 | 342.5 | 555.8 | 12.8 |
| passage-b | 1,978.4 | 1,436.8 | 1,419.0 | 1,436.8 | 339.9 | 555.8 | 14.0 |
| release-a | 125.2 | 96.0 | 91.5 | 96.0 | 336.2 | 555.8 | 14.2 |
| revisit-a | 892.4 | 678.9 | 768.4 | 768.4 | 336.0 | 555.8 | 14.4 |
| done | 6,511.6 | 6,455.9 | 6,048.6 | 6,455.9 | 336.2 | 555.8 | 14.7 |

- `title` は計測用コンポーネントの Start から空き枠の有効化まで。OS のプロセス起動時間を含まない。`world` は決定入力から本編とストリーミング管理が利用可能になった次のフレームまで。
- 区画は要求から管理側での読み込み・解放の確認まで。`done` は再入場後に 10 フレーム待ち、続く 60 フレームを観測した時間。各回でフレーム間隔を昇順に並べた 57 番目の値（p95）は 189.21, 180.43, 159.21、中央値 180.43 ms。
- メモリは各時点の 3 回の中央値。Unity Profiler の `GetTotalAllocatedMemoryLong`、`GetTotalReservedMemoryLong`、`GetMonoUsedSizeLong` を使用した。各列の値は足し合わせない。Linux の子プロセスのピーク RSS は 767.84, 767.84, 786.71、中央値 767.84 MiB。

## 読み取れる範囲

3 回とも A と B を読み込み、B の素材を保持したまま A を解放し、A を再取得できた。各回で A の再入場は初回より短かった。中央値は初回 2.46 秒、再入場 0.77 秒。解放直後も Unity の予約量はほぼ変化していない。素材の参照を外しても、予約済みの領域が直ちに OS に戻るとは限らない。

ここで確かめたのは共有化後の動作とその環境での基準値。共有化前の Player との速度差、長時間のメモリ増減、GPU 搭載機のフレームレート、実音、IL2CPP の互換性はこの測定からは分からない。
