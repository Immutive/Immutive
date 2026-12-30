# 公開パーサーだけの費用

初回提出を [補助用プロジェクト](../portable/README.ja.md) にリンクしてビルド後、別のコンソールで同じ Parse.dll を参照した。SDK 10.0.405、Release、Linux x64、DOTNET_PROCESSOR_COUNT=4。各版を別プロセスで実行。既存の英語リソースの読み出しに XML、引数には同じ配列を繰り返し使う。実際の CLI の初回起動や画像処理全体とは異なる。

```bash
for tag in A B R; do
    use=false
    if test "$tag" = B; then use=true; fi
    mkdir "pttrial/bench$tag"
    cp pjudge/perf/{ParseTime.csproj,Program.cs} "pttrial/bench$tag/"
    (cd pttrial && dotnet build "bench$tag/ParseTime.csproj" -p:Variant="$tag" \
        -p:RestoreSources="$NUGET_PACKAGES" -p:UseSharedCompilation=false \
        -p:NuGetAudit=false -p:UseImmutive=$use -m:1 -c Release)
done
cd pttrial
for tag in A B R R B A A B R R B A; do
    dotnet "bench$tag/bin/Release/net10.0/ParseTime.dll" "$tag"
done
```

[生値](samples.jsonl) は他のビルドを終えてから連続実行した 4 組。初回の測定セットは設定モデルのビルドと冒頭が重なったので全体を除外し [別に保存](overlap.jsonl)。R の疎通確認 1 回も含めない。[測定コード](Program.cs) で最初は成功 1 回、次に 1,200 回の準備後、6 入力の繰り返しを 12,000 回、処理時間、同一スレッドでの割当、GC 後の生存ヒープ変化を記録。反復の診断件数は各 6,000。時間・割当は 1 回あたり、ヒープ差はその区間全体の値。中央値を示す。

|版|初回 ms|割当 B|GC 後の差 B|反復 µs|割当 B|GC 後の差 B|
|---|---:|---:|---:|---:|---:|---:|
|A|77.32|156264|34288|93.07|18114.81|24|
|B|94.79|156856|34416|91.99|18076.42|24|
|R|75.05|160680|35560|69.59|17166.81|24|

A は 74.27～105.30 µs、B は 83.48～102.21 µs、R は 49.45～78.84 µs。A/B の順序は逆転する。B は成功時に生成した寸法オブジェクトの値を読んで破棄する。例外・診断の処理とデータ構造が A/B/R で違い、パーサー全体での割当差を製品だけに帰属できない。短いプロセスの GC 差から長期の保持量を推定しない。

## 復元後の再ビルド

同じ pttrial から A B B A A B の順に 1 件ずつ実行。各回に異なる空の絶対出力先 GEN を指定。B だけ use=true。bash の EPOCHREALTIME でコマンド開始から終了までを秒で測り、生成されたファイルとテスト用 DLL のバイト数を数えた。

```bash
dotnet build "$tag/Parse.csproj" -t:Rebuild --no-restore -p:UseImmutive=$use \
    -p:EmitCompilerGeneratedFiles=true -p:CompilerGeneratedFilesOutputPath="$GEN" \
    -p:UseSharedCompilation=false -c Release -m:1
```

[3 組の生値](build.csv) の中央値は A 5.270 秒、B 5.305 秒。B は生成ソース 1 本 2,574 B、テスト込み Parse.dll は 35,840 → 41,984 B、別に実行時ライブラリ 26,624 B。A にも B にも上流と独立の共通テストを含めた。ビルド短縮や Windows の配布サイズの証拠にはしない。
