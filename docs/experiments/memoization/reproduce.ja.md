# #566 の追試

研究ブランチ `spike/566-memoization`。Issue 本文の固定コミットをチェックアウトする。基準は main `fd4045a54d6a99be279ea07d41bd7a8639fcb3246e22077f3ef5618eb2582abd`。ここで使う製品とアプリはこの版のソース。Derive `194dcb1bc8ce593cceb973fcac67cc0356627a43540c74b5a90a955614141b81` の Shared.cs を同梱した（ファイル SHA-256 `804d6cf30c3b19816c24a873a68ffaba7ee58278f3bc5199149317f5c884bb27`）。別ブランチの取得は不要。

Debian 13 x64、Xeon Platinum 8370C、CPU quota 4、メモリ上限16 GiBの共有環境。SDK 10.0.405 と 11.0.101 を同居させ、研究ディレクトリから SDK 11.0.101 で Release ビルド。ランタイムは 10.0.16、11.0.1。Python 3、Git、既存プロジェクトの NuGet 復元が必要。通常プロジェクトをパックせずにソース参照している。並行した負荷試験を避ける。

## ローカルの検査と計測

リポジトリ直下で始める。結果を別ディレクトリに出す。計測は数分程度、環境次第で変動する。

```sh
set -eu
git apply --check docs/experiments/memoization/Cases/preview.patch
cd docs/experiments/memoization
sha256sum Cases/Shared.cs
out=$(mktemp -d)
mkdir "$out/default"
echo "$out"
for p in Bench Safety Cases; do
  dotnet build "$p" -c Release
done
DOTNET_CLI_UI_LANGUAGE=en dotnet build Diagnostics -c Release -t:Rebuild > "$out/build.txt"
python3 Diagnostics/check.py < "$out/build.txt" > "$out/diagnostics.txt"
diff data/diagnostics.txt "$out/diagnostics.txt"
for v in 10 11; do
  DOTNET_TieredCompilation=0 dotnet Bench/bin/Release/net$v.0/Bench.dll > "$out/bench-$v.csv"
done
python3 Bench/summarize.py "$out"/bench-*.csv > "$out/summary.csv"
for v in 10 11; do
  s=Safety/bin/Release/net$v.0/Safety.dll
  dotnet "$s" > "$out/safety-$v.txt"
  dotnet "$s" cycle >> "$out/safety-$v.txt"
  dotnet "$s" heap > "$out/heap-$v.csv"
  DOTNET_TieredCompilation=0 dotnet Cases/bin/Release/net$v.0/Cases.dll > "$out/cases-$v.csv" 2> "$out/trace-$v.txt"
  diff data/trace-$v.txt "$out/trace-$v.txt"
done
for v in 10 11; do
  dotnet Cases/bin/Release/net$v.0/Cases.dll > "$out/default/cases-$v.csv" 2> "$out/default/trace-$v.txt"
  diff "$out/trace-$v.txt" "$out/default/trace-$v.txt"
done
python3 Cases/summarize.py "$out"
python3 Cases/summarize.py "$out/default" --cases-only
```

負例は意図的に誤った利用と直接計算の不一致を検出すると成功する。cycle は専用プロセス内の相互待機を検査して終了する。GC の回収回数、時間やハッシュの実測値は固定しない。Diagnostics では意図した警告を出す。診断の検査対象は IMM と PURE の位置・ID で、未代入欄の C# 警告 CS0649 は含めない。元の計測では復元時に NuGetAudit を無効化し、ビルドサーバーなし、単一 MSBuild ノード、共有コンパイラなしの環境も使用した。

## Blazor WebAssembly

既存アプリの対象である net10.0。Python Playwright と Chromium が必要。記録時は Chromium 156.0.8078.79。別の実行ファイルは環境変数 CHROMIUM で指定できる。HTTP サーバーは使わず、Playwright がビルド出力を返す。上の Cases ビルド後に同じ場所で続ける。

```sh
dotnet build Wasm -c Release --no-dependencies
python3 Wasm/run.py > "$out/wasm-10.txt"
python3 Wasm/summary.py "$out/wasm-10.txt"
sh Wasm/compare.sh > "$out/ui.txt"
```

run.py は .NET のアプリ試験を WASM で実行する。summary.py の列は条件、方式、バッチ平均の中央値と p95（ns/操作）、B/操作の中央値、最初の方式より短縮した組数。compare.sh は一時ディレクトリに既存アプリと製品を展開し、片方だけに [改善案](Cases/preview.patch) を適用する。出力先は標準エラーに表示する。ファイル操作は使い捨てのコピーに限定し、現行の製品、配布、タグを変えない。

## 記録だけを再集計する

[生データ](data/) の bench、cases、heap は末尾が10と11の2本ずつ。既定の段階コンパイルは [default](data/default/)。別集計は出力先を作って実行する。

```sh
out=$(mktemp -d)
cp -R data/. "$out/"
python3 Bench/summarize.py data/bench-*.csv > "$out/summary.csv"
python3 Cases/summarize.py "$out"
python3 Cases/summarize.py "$out/default" --cases-only
diff -r data "$out"
python3 Wasm/summary.py data/wasm-10.txt
```

主試験は53条件 × 9方式 × 20組 × 2版、実アプリ等は104通り × 20組 × 2版 × 2設定、生存量は5条件 × 8方式 × 5組 × 2版。生存量の修正理由は [GC の記録](Safety/notes.ja.md)、各列と比較の適用域は [合成負荷](Bench/method.ja.md) と [アプリ](Cases/method.ja.md) を参照。
