# [Immutive/Immutive#447](https://github.com/Immutive/Immutive/issues/447)　別ファイルに分かれた partial プロパティの文書診断

## 再現

このディレクトリで Python 3、.NET SDK 10.0.405 と 11.0.101 を使います。ホストが DLL を実行するため、信頼できる入力を使います。最初の2引数は比較元のパッケージ、3番目は比較する候補のパッケージまたは Analyzer DLL です。ローカルの NuGet ソースを使う場合は末尾に `--source <ディレクトリ>` を指定します。

```sh
python3 replay.py \
  "$packages/Immutive.Purity.1.0.0-beta.5.nupkg" \
  "$packages/Immutive.Purity.1.0.0-beta.6.nupkg" \
  "$candidate" results.json
```

`replay.py` は一時ディレクトリで検査用ホストをビルドし、バージョンごとに別プロセスで DLL を読み込みます。SDK 10 では NuGet 版 Roslyn 4.14.0 と同梱版、SDK 11 では同梱版を試します。各 DLL の SHA-256 は `analyzerSha256` に記録します。候補は製品コミット `c708e0e6` の Purity に #447 の修正を適用した段階の Release ビルドです。

## 検査範囲

[beta.6 で見つかった例](https://github.com/Immutive/Immutive/blob/5d07e2a00aabd0f42581086e867736ba2473fa49e13af387c4fc7aff9ac81742/docs/experiments/purity-beta6/selection/README.ja.md) を基に、次の組み合わせを確認します。

- 宣言と実装をそれぞれ通常の `.cs` または生成扱いの `.g.cs` に配置します。先にコンパイルに追加するファイルも入れ替えます。
- `[assembly: PureByDefault]` の下で A は getter に、B はプロパティに宣言側で `[Pure]` を付け、C は既定値に任せます。D は実装に `[GeneratedCode]` を付けて、常に時計を読みます。
- A、B、C は定数、`System.Environment.TickCount`、定数の順です。キャンセル済みの文書要求で中断することを確かめ、同じ解析対象で再試行します。
- `live` は実装文書全体、`declaration` は続けて要求した宣言文書です。別の解析対象を作り、`build` はコンパイル全体、`span` は B の式だけを問い合わせます。文字列は PURE001 が出たプロパティの名前です。ID、重大度 Error、ファイル、時計式と一致する範囲も検査します。
- `callbacks` と `complete` は独立した観測用 Analyzer に届いた実装側の構文ノード通知回数です。各配列の先頭はクラス、次はプロパティです。前者は実装文書、後者はコンパイル全体を要求したときの回数です。

## 結果

[結果の全件](results.json) は3ホスト × 3バージョン × 24ケースの計216件です。Roslyn 4.14.0、5.9.0、5.12.0 で結果が一致しました。時計を入れたケースの結果を示します。宣言ファイルの種類と構文木の順番には依存しませんでした。

| 実装 | 版 | 実装文書 | B の式だけ | 宣言文書 | コンパイル全体 |
| --- | --- | --- | --- | --- | --- |
| 生成 | beta.5 と beta.6 | なし | なし | なし | A、B |
| 生成 | 修正後 | A、B | B | なし | A、B |
| 通常 | beta.5 と beta.6 | なし | なし | なし | A、B、C |
| 通常 | 修正後 | A、B、C | B | なし | A、B、C |

初期と復元後は全版とも診断0件でした。キャンセル済みの要求は全件中断できました。修正後は72ケースすべてで実装文書と全体の診断が一致し、時計を入れた24ケースでは B の式だけを要求すると B の1件だけが出ました。

## 原因と修正

実装側のクラスとプロパティへの通知は全216件で、文書要求時がそれぞれ1回と0回、コンパイル全体では1回と4回でした。従来の検査はプロパティへの通知から getter をたどるため、実装文書だけの要求では検査が始まりません。通常ファイルだけの組み合わせでも再現します。

修正後は partial プロパティとインデクサーの検査を、それを直接含む型宣言の通知に集約しました。現在の型宣言で指定範囲と交差するものだけを選び、シンボルに実装側の対応先がある宣言部を除きます。通常のプロパティとインデクサーは従来どおり自身への通知で検査します。型やファイルに対する Roslyn の生成判定に加え、プロパティ単独に付いた `GeneratedCodeAttribute` も確認するので、既定の検査が D に広がりません。

この比較は Roslyn API の文書・範囲・全体の各要求を観測したものです。実際のエディター画面、実行中に割り込むキャンセル、すべての将来の Roslyn での通知順は検証していません。

## 範囲を絞ったときの検査回数

`Scope.cs` は SDK 10 同梱 Roslyn で、宣言だけの文書と生成側の実装を分けた例を検査します。各型に `[Pure]` のプロパティ128個、`[Pure]` のインデクサー1個、`[Impure]` のプロパティ1個を置きました。診断数と、計測専用のコピーに追加したカウンターで数えた `Inspection.Check` の呼び出し回数が一致することを確認します。インターフェイスのインスタンスインデクサーは仮想メンバーなので PURE003、ほかは PURE001 を想定します。

`class`、`interface`、`struct`、`record`、`record struct` のいずれでも、宣言文書0回、プロパティの式だけ1回、インデクサーの式だけ1回、実装文書129回、コンパイル全体129回でした。メンバーを列挙する処理自体は残ります。IDE での応答時間や大規模ビルドの性能はこの結果から推定できません。

再現には Linux 上で `product` を候補の `products/Purity` に設定します。コピーだけを計測用に変更します。

```sh
work=$(mktemp -d)
mkdir "$work/product" "$work/host"
cp -r "$product/src" "$product/global.json" "$product/Directory.Build.props" "$work/product/"
cp Probe.csproj Program.cs Scope.cs "$work/host/"
printf '%s\n' '{"sdk":{"version":"10.0.405","rollForward":"disable"}}' > "$work/host/global.json"
sed -i \
  -e '/    public Diagnostic? Check(IMethodSymbol method/i\    internal static int RootCalls;' \
  -e '/        root = entry;/a\        Interlocked.Increment(ref RootCalls);' \
  "$work/product/src/Immutive.Purity/Inspection.cs"
(cd "$work/product" && dotnet build src/Immutive.Purity -c Release -m:1 --disable-build-servers)
(cd "$work/host" && dotnet build -c Release -m:1 --disable-build-servers -p:ScopeOnly=true)
dotnet "$work/host/bin/Release/net10.0/Probe.dll" \
  "$work/product/src/Immutive.Purity/bin/Release/netstandard2.0/Immutive.Purity.Analyzers.dll"
```

## 製品パッケージでの再確認

[最終候補での再試験](packaged.json) では、Purity 1.0.0-beta.7 の nupkg から Analyzer DLL を読み込んだ。製品変更を含めた状態で、最初の切り分けと各ホストの全結果が一致した。beta.5 と beta.6 は各 72 条件のうち時計あり 24 条件で文書と全体の結果が異なり、差は各版で合計 60 診断。beta.7 は全 72 条件で一致し、差は 0 診断。SDK・Roslyn の版、読み込んだモジュールの SHA-256 と各条件の位置は JSON で確認できる。
