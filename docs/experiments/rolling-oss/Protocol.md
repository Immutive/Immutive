# #546 利用側の検証条件

[課題](https://github.com/Immutive/Immutive/issues/546)・[出発点](https://github.com/Immutive/Immutive/issues/534)

既存のアプリで窓の再走査、誤差や実装の負担が実際に減るかを調べる。計測対象とする上流は次の2件に固定する。ともに平均だけを使うため、ほかの統計を求める費用も含めた採否を判断できる。上流への書き込みはしない。固定版のソース、ライセンス、データとパッケージを一時領域だけに置き、改変したコードも転載しない。画面、本番環境、通信の速度や開発者全体での普及を推定しない。

## 1. 配信の診断

[OPC Foundation, UA-EdgeTranslator](https://github.com/OPCFoundation/UA-EdgeTranslator/tree/cc425322e8cfa5f701ad42fcc32141ab09bd7696/UAServer/PubSub)（[MIT](https://github.com/OPCFoundation/UA-EdgeTranslator/blob/cc425322e8cfa5f701ad42fcc32141ab09bd7696/LICENSE)）の PublisherDiagnostics を使う。

- CountSent から、直近100送信の待ち時間（TimeSpan をミリ秒にした double）と直近100件の既知の通知数（int）の平均を取得する。空なら0。保存済みの送信などで通知数が0のときも待ち時間は窓に入れる。通知数の窓は正の値だけで進める。ロックやほかのカウンターを保つ。
- 人工の再生列で、空、最初の1件、満杯前後、入替、通知数が100件以上連続して不明になった後の復帰、表示の丸め境界を検査する。全更新の両平均、送信数・バイト数、画面と同じ小数1桁表示（N1）を比べる。非決定的な時刻や並行時の順序は対象外。
- 現行、整数だけ、倍精度だけ、両方を変更したもの、平均専用に合計を増減する手書き対照。4万送信の間に両平均を毎回読む場合と100件ごとに読む場合を分け、1系列の構築から最終読出しまでを測る。読出し頻度は感度分析用で実サービスの頻度は不明。

## 2. 消費電力の予測

[Explain My Energy](https://github.com/zola-25/Explain-My-Energy/tree/2a1a6b60371c8fdfc6cbb1869fb935f102746cef/Energy.App.Standalone/Features/Analysis/Services/Analysis)（[Apache-2.0](https://github.com/zola-25/Explain-My-Energy/blob/2a1a6b60371c8fdfc6cbb1869fb935f102746cef/LICENSE)）の ForecastReadingsMovingAverage を使う。

- 日付範囲を選び、直前1,440件の平均を当該時刻に割り当ててから更新する。decimal の kWh を double に変換して集計し、decimal に戻す既存手順を維持。欠番時も時刻で窓長を調整しない。空、対象が1,439、1,440、1,441件の場合、欠番と入替で出力の件数・時刻・値か例外型を比べる。
- 実測は Georges Hebrail, Alice Berard, [Individual Household Electric Power Consumption](https://doi.org/10.24432/C58K54), UCI Machine Learning Repository, [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)。全期間の1分平均 kW を30分ごとに合計して60で割り kWh にする。欠測や端で30件揃わない区間は入れず、除外数を報告する。この加工は比較試験の入力に限定し、両群で同じ記録を使う。時刻のラベルをそのまま対応させ、タイムゾーン換算は行わない。
- 現行の MathNet.Numerics 5.0.0（MIT）、倍精度窓、平均専用の合計を増減する手書き対照で、予測用の平均系列と、上流の日付結合、料金計算、日別集計を含む公開操作の結果を比べる。比較用の料金は25ペンス/kWh、基本料48ペンス/日。日別の kWh と料金の生値、料金の小数2桁表示を区別する。公開操作を1回の単位として測る。
- 利用元の net8.0 と計測先の net10.0 の違いを記録する。依存している数学ライブラリをアプリ全体から除けるとは想定しない。

## 判定

- 各窓の実際の二進入力を独立に有理数で集計し、平均を binary64 に丸めて比較。候補の平均は1 ULP以内、厳密なゼロは一致を必須とする。時刻、通知数不明時の状態、例外などの差は不適合。上流と生値や表示が変わる場合は互換と扱わず、基準への近さ、利用上の影響、採用できない範囲を残す。手書きの高速な方式も同じ検査を受ける。
- 上流と同じ入力で正しさを検査した後、Linux x64、.NET 10 Release、階層コンパイル無効、CPU固定、ウォームアップ後に順序を巡回して各方式を同数回先頭にする。時間とスレッド上の割当の絶対値、中央値とばらつき、同じ巡の比を残す。対象クラスで変更した行数と必要な依存、利用側に残った規則の数え方を示す。
- 手間、精度、性能を分けて判断する。数値や表示の変化を受容できるかは利用側の判断に残す。速度や割当が悪化した場合も対象を入れ替えず、その条件での一律の置換を勧めない。単独の4統計と特殊値、異なるCPUでの再現性は製品側で別に検査する。
