# 公開した 1.0.0-alpha.1 の再検証

[#546](https://github.com/Immutive/Immutive/issues/546) ・ [GitHub Release](https://github.com/Immutive/Immutive/releases/tag/rollingstatistics/v1.0.0-alpha.1) ・ [日英ガイド](https://github.com/Immutive/Immutive/blob/b1f99f7b62787fefa2632f263b2070beb9ee56fdfd35d028c27b6536f8b6a267/products/RollingStatistics/README.ja.md) ・ [検査と公開](https://github.com/Immutive/Immutive/actions/runs/52844993758)

## 版と添付の照合

最初の [公開処理](https://github.com/Immutive/Immutive/actions/runs/52844263878) は他製品の統合で main が進んだため、タグ作成前に停止した。既存のタグと下書きがないこと、#557 と #558 の変更が移動統計のソースと公開手順に及ばないことを照合した。新しい先端で統合、Linux と Windows の実物検査、公開を再実行した。配布物をビルドし直したため、前回のパッケージハッシュを流用しない。

タグ `rollingstatistics/v1.0.0-alpha.1` のコミットは `b1f99f7b62787fefa2632f263b2070beb9ee56fdfd35d028c27b6536f8b6a267`。3点の添付を再取得し、配布処理のダイジェスト、公開側の各ハッシュ、マニフェストとアーカイブの内容を照合した。

| ファイル | SHA-256 |
|---|---|
| [Immutive.RollingStatistics.1.0.0-alpha.1.nupkg](https://github.com/Immutive/Immutive/releases/download/rollingstatistics/v1.0.0-alpha.1/Immutive.RollingStatistics.1.0.0-alpha.1.nupkg) | `3b6740928b021e70f25b1281c5b34d1f343795bb5706c3525de972de4d0fc38c` |
| [Immutive.RollingStatistics.json](https://github.com/Immutive/Immutive/releases/download/rollingstatistics/v1.0.0-alpha.1/Immutive.RollingStatistics.json) | `abbddde6ed7b3b6262ed475620e12e28853ec3d5d7eedfd990d4cfd6c79c07a3` |
| [release.json](https://github.com/Immutive/Immutive/releases/download/rollingstatistics/v1.0.0-alpha.1/release.json) | `35f104e2f4709364a674a955f8ad1dd2ea00ccffc8cefad7e4c03737ff8674a2` |

構成を検査した時点の品質 JSON は配布前の状態を保持する。実行結果を含まない欄があるため、以下は実際のパッケージを指定して実行した記録と分けて読む。

## 同じパッケージを3環境で検査

- [Linux x64 AMD EPYC 7763](https://github.com/Immutive/Immutive/actions/runs/52844993758/job/163588828038)
- [Windows x64 AMD EPYC 9V74](https://github.com/Immutive/Immutive/actions/runs/52844993758/job/163588828075)
- 公開後に再取得したパッケージを使った Linux x64 Intel Xeon Platinum 8573C

3環境とも .NET 10.0.16 で14件が通り、172/173行、121/124分岐を実行した。13,903回の出力の SHA-256 は `125F46911902D7EABEB7AA44F5E7ED525F38B12EE574493CC92AF3DDF3F0B5F7`。契約外のゼロの符号と NaN のペイロードは正規化した。製品ディレクトリで `python3 -B eng/ci.py --release-packages "$feed"` を使う。タグをチェックアウトし、再取得した nupkg を単独で `$feed` に置く。

## 精度・処理時間・メモリ

[追試手順](README.md)の `candidate` を公開版に置き換えた。Intel の全出力は開発候補と TSV のバイト単位で一致。[通常](measured/cases.csv)と[追加](measured/stress.csv)の対象の倍精度248,187件と整数146,445件で最大0 ULP、負の分散や特殊値の誤りは0件。ハードウェア組み込み関数を無効にしても一致した。

[各巡の実測](published/times.csv) ・ [集計](published/summary.csv)。幅512と4,096で全系列が平均10 µs以下、定常割当0 B、初期割当が 12W + 8,192 B 以内。広い指数範囲では4巡の平均の中央値が7.47 µsと5.14 µs、整数版の変動入力は0.136 µsと0.077 µs。初期割当は試験用デリゲートも含めて倍精度7,024 Bと42,864 B、整数2,784 Bと20,704 B。共有ホストで単発44 ms超の遅延も観測した。応答期限の保証はしない。

[桁上がりの境界](stack/reproduce.ja.md)は .NET 10.0.16 と11.0.1で各14,280件合格。推定フレームは開発候補と同じ。任意連携の [ValueCollections 1.1.2 の例](history/Program.cs)も保存80版、継続480件の照合に成功し、結果を捨てる SetItem と ToValueList はそれぞれ VC002 と VC003 で拒否された。初期化子で暗黙の Add が戻す版の破棄は別変更 #548 の対象で、公開済み1.1.2には入っていない。

## 実用OSSの再測定

[実験条件と再現手順](../rolling-oss/README.md) ・ [公開前の候補](../rolling-oss/Candidate.md) ・ [公開版の各巡](../rolling-oss/published/times.csv) ・ [公開版の集計](../rolling-oss/published/summary.csv)

配信診断は4万送信、電力予測は対象16,916件。実際に使われる処理を隔離して測った。中央値の単位は ms。

| 上流の処理 | 現行 | 移動統計 | 平均専用の手書き |
|---|---:|---:|---:|
| UA-EdgeTranslator の配信診断、毎回読む | 84.73 | 25.57 | 5.18 |
| 同じ診断、100件ごとに読む | 4.08 | 23.19 | 3.41 |
| Explain My Energy の電力予測 | 65.19 | 28.07 | 11.09 |

診断で両方の窓を使うと、割当は毎回読取で3,203,560 Bから3,760 B、100件ごとの読取で35,600 Bから3,760 Bに減った。予測では3,813,960 Bから3,819,752 Bに増えた。手書きの平均は処理が軽い一方、最大誤差は診断221 ULP、電力92 ULP。高い精度が必要で読み出し頻度が高い場面に向く。

[変更行数](../rolling-oss/repeat/changes.csv)、[診断](../rolling-oss/repeat/diagnostics-net10.0.csv)、[電力](../rolling-oss/repeat/energy-net10.0.csv)、各々の .NET 11 追試、[型変換](../rolling-oss/repeat/conversion.csv)の CSV は開発中の検証結果とバイト一致した。診断の小数1桁表示は上流から65件変化、日別料金の小数2桁は209日一致。頻度が低い用途や表示の厳密な互換が必要な場合の一括移行は勧めない。実環境での通信・画面・アプリ全体の性能、元の .NET 8 アプリの移行費用は対象外。
