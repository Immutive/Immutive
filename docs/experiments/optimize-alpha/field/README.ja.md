# #415　既存 DLL を参照する側で試す

[使い方](../README.ja.md) ・ [実測値](results.txt) ・ [比較元のコード](Program.cs)

.NET 10 SDK 10.0.405、Linux x64、Release、単一スレッド、段階的コンパイル無効。公開済みの QuantConnect.Common 2.5.18356 から net10.0 DLL だけを取り出した。NLedger は #407 の会計エンジン292ファイルを無変更で別 DLL にビルドした。いずれも通常・導入後で参照する DLL の SHA-256 は同一。呼び出し側の2か所を生成器が捕捉し、最適化対象に固有の型名を生成器や実行時ライブラリには登録していない。

|処理|通常|α版|手書き|割当 通常 → α版|
|---|---:|---:|---:|---:|
|NLedger 先頭行、同じ入力|805.4 ns|39.8 ns|51.3 ns|2,192 → 40 B|
|NLedger 先頭行、64種類を循環|735.3 ns|18.8 ns|16.2 ns|2,192 → 40 B|
|QuantConnect 金額、同じ入力|98.7 ns|18.6 ns|21.5 ns|0 → 0 B|
|QuantConnect 金額、64種類を循環|80.9 ns|108.2 ns|131.4 ns|0 → 0 B|

- 手書きはα版のプロセスで同じ入力と判定を使用。通常版とα版は別プロセス。各プロセス内で直接呼び出し、手書き、元の DLL へのデリゲートの開始順を回した。各8,192回を3回ウォームアップ後に9回測定し、時間は中央値、割当は実行スレッドの平均。環境の揺れがあり、手書きに対する僅差の優位は主張しない。
- 別途、元のメソッドを事前に呼んでから初回を各1回測定した。先頭行は 0.267 → 18.138 ms、2,192 → 13,040 B。次の金額変換は 3.547 → 3.972 ms、0 → 7,248 B。初回には呼び出し側の JIT 等も含む。金額だけを有効にした場合の費用は異なり得る。同じ金額で約5,310回、先頭行の循環で約24,943回が費用回収の目安。繰り返しの少ない処理には推奨しない。
- 数値の保持は型別・物理スレッド別に1枠。文字列参照、識別用参照、値を保持し、文字列は128 UTF-16単位まで。4型全てを使うと最大512単位に加えて参照先のヘッダーやスレッド基盤が必要。メソッドごとの判定とデリゲート等は別。ヒープ全体の保持量は未測定。先頭行の内容は保存しない。
- 生成ソース1,280 B、利用側の DLL が11,264 → 12,288 B（判定を確認するコード込み）。実行時ライブラリを別途参照。利用側の Rebuild は復元後に順序を替えて各3回、中央値5.800 → 5.783秒。差はばらつきの範囲で、規模の大きいアプリのビルド負荷は未評価。
- サンプルの検査で QuantConnect.Parse は公開 static 20件中4件、NLedger.Utility.StringExtensions は12件中1件の本体を認識。速さを比較したのは各1件。DLL 内の別の呼び出し、アプリ全体の時間、実トラフィックには外挿できない。

## 再現

リポジトリの docs/experiments/optimize-alpha から実行する。外部ソースの取得には [#407 の prepare.py](https://github.com/Immutive/Immutive/blob/ed28ff476ae2a42d7bff4e19fb7006551aa941550450e670e063a8a3dc50eff9/docs/experiments/ordinary-csharp/prepare.py) と同じディレクトリの inputs を使う。外部 DLL とソースは同梱しない。

```sh
export DOTNET_PROCESSOR_COUNT=4
dotnet pack Runtime -c Release -o packages
python3 tests/run.py packages
python3 field/estimate.py field/results.txt demo.html
tmp=$(mktemp -d)
git clone --single-branch --branch spike/407-ordinary-csharp https://github.com/Immutive/Immutive.git "$tmp/spike"
git -C "$tmp/spike" checkout --detach ed28ff476ae2a42d7bff4e19fb7006551aa941550450e670e063a8a3dc50eff9
python3 "$tmp/spike/docs/experiments/ordinary-csharp/prepare.py" "$tmp/input"
curl -fsSL https://api.nuget.org/v3-flatcontainer/quantconnect.common/2.5.18356/quantconnect.common.2.5.18356.nupkg -o "$tmp/qc.nupkg"
python3 field/run.py "$tmp/input" --feed packages --qc "$tmp/qc.nupkg" --out "$tmp/run" --rounds 3
```

run.py は取得したファイルのハッシュを照合する。--qc を省くと #407 の LEAN ソース断片から別 DLL を作る比較用経路になる。こちらは対象外の列挙型のエラー処理に代替定義を使用し、上表では使っていない。

tests/run.py は同一クライアントで参照 DLL の入れ替えと復元、無効化、式木、誤記、型初期化中の再入と例外、署名が似た別実装、浮動小数と decimal のビット表現、スレッドなどを検査する。初期試作では再入した呼び出しが成功した後で型初期化が失敗すると、2回目にキャッシュが例外を隠したため、明示的な型初期化を持つ型では初期化の成功を再確認するよう修正した。
