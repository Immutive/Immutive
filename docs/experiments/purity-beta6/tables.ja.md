# 参照用の測定値

[比較条件](reproduce.ja.md) ・ [検証結果](report.ja.md)

## 復元直後の初回ビルド（秒）

| 対象 | 未導入 | beta.5 | beta.6 |
|---|---:|---:|---:|
| 8 | 6.07 | 5.48 | 5.66 |
| 128 | 6.37 | 6.64 | 6.97 |
| LegacyOrders | 5.64 | 5.23 | 6.02 |

## 全6順列の再ビルド

| 対象 | 未導入 秒 | beta.5 秒 | beta.6 秒 | 未導入比 | 前版比 | CPU 前版比 | 最大RSS 前版比 | 前版より短い組 |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| 8 | 5.25 | 5.28 | 5.19 | +4.0% | −1.1% | +1.4% | +0.4% | 4 |
| 128 | 6.36 | 7.44 | 6.73 | +0.5% | −7.4% | −7.0% | −0.4% | 5 |
| LegacyOrders | 5.46 | 5.77 | 5.59 | +3.4% | −0.2% | +1.4% | −0.1% | 3 |

## ビルドと同じ入力での Roslyn 検査

| 対象 | 段階 | 範囲 | beta.5 ms | beta.6 ms | beta.5 B | beta.6 B |
|---|---:|---:|---:|---:|---:|---:|
| 8 | initial | document | 352.47 | 521.20 | 339432 | 389056 |
| 8 | initial | subsequent_build | 41.29 | 58.68 | 1237648 | 1133632 |
| 8 | edits | document | 14.72 | 18.54 | 193132 | 188780 |
| 8 | edits | subsequent_build | 28.42 | 43.12 | 1142996 | 1152144 |
| 128 | initial | document | 459.76 | 404.90 | 411824 | 456992 |
| 128 | initial | subsequent_build | 400.10 | 326.59 | 13617272 | 14022184 |
| 128 | edits | document | 20.45 | 19.36 | 257992 | 259116 |
| 128 | edits | subsequent_build | 400.78 | 383.52 | 13738360 | 13630920 |
| LegacyOrders | initial | document | 458.19 | 437.70 | 422328 | 375976 |
| LegacyOrders | initial | subsequent_build | 31.81 | 35.66 | 507744 | 542832 |
| LegacyOrders | edits | document | 12.62 | 10.30 | 201596 | 198216 |
| LegacyOrders | edits | subsequent_build | 17.94 | 16.00 | 492516 | 485892 |

## 128か所の編集を6組で再生

| 構成 | 段階 | 範囲 | beta.5 ms | beta.6 ms | 時間差 | 短い組 | CPU 差 | 割り当て差 |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| 同一 | initial | document | 425.41 | 435.47 | +10.2% | 2 | +7.4% | +5.6% |
| 同一 | initial | subsequent_build | 405.62 | 454.59 | +14.4% | 2 | +10.6% | −0.6% |
| 同一 | edits | document | 21.57 | 19.60 | −5.4% | 4 | +6.6% | −0.2% |
| 同一 | edits | subsequent_build | 423.14 | 453.90 | +5.6% | 1 | +2.9% | −0.0% |
| 参照先 | initial | document | 494.41 | 421.91 | −11.8% | 5 | −10.7% | −0.9% |
| 参照先 | initial | subsequent_build | 398.58 | 461.94 | +9.2% | 1 | +7.4% | +0.8% |
| 参照先 | edits | document | 19.52 | 19.38 | −6.6% | 4 | +4.3% | −0.4% |
| 参照先 | edits | subsequent_build | 393.42 | 435.00 | +5.7% | 1 | +4.3% | +0.3% |

## 8か所と受注例を再測定した6組

| 対象 | 段階 | 範囲 | beta.5 ms | beta.6 ms | 時間差 | 短い組 | 割り当て差 |
|---|---:|---:|---:|---:|---:|---:|---:|
| 8 | initial | document | 598.08 | 442.29 | −7.8% | 4 | −6.6% |
| 8 | initial | subsequent_build | 66.98 | 65.17 | +12.6% | 2 | +1.3% |
| 8 | edits | document | 17.56 | 16.67 | +0.8% | 3 | −0.3% |
| 8 | edits | subsequent_build | 50.08 | 39.84 | −15.2% | 5 | +0.2% |
| LegacyOrders | initial | document | 478.90 | 561.25 | +18.9% | 1 | +12.3% |
| LegacyOrders | initial | subsequent_build | 36.38 | 44.59 | +11.9% | 3 | −1.5% |
| LegacyOrders | edits | document | 12.21 | 14.15 | +25.2% | 2 | −1.1% |
| LegacyOrders | edits | subsequent_build | 17.30 | 24.10 | +29.7% | 0 | −0.2% |

## 受注例の変更を分けた4組

| 条件 | 範囲 | 時間 ms | 時間差 | 短い組 | 割り当て差 | プロセス CPU 差 |
|---|---:|---:|---:|---:|---:|---:|
| baseline | document | 12.85 | +0.0% | ― | +0.0% | +0.0% |
| baseline | subsequent_build | 19.07 | +0.0% | ― | +0.0% | +0.0% |
| selection | document | 12.07 | −8.7% | 2 | −0.7% | +1.7% |
| selection | subsequent_build | 22.32 | +5.5% | 1 | −1.1% | +1.7% |
| generics | document | 12.00 | −3.9% | 2 | +0.3% | −8.0% |
| generics | subsequent_build | 20.33 | −11.0% | 3 | −2.6% | −8.0% |
| package | document | 11.54 | −10.1% | 3 | −1.6% | −1.6% |
| package | subsequent_build | 17.55 | −10.8% | 3 | −2.4% | −1.6% |
