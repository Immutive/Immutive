# [#485](https://github.com/Immutive/Immutive/issues/485)　Purity を使っていない参照先の検査

[Program.cs](Program.cs) は、呼び出し側だけに `[assembly: PureByDefault]` と属性ジェネレーターを加える。参照先のライブラリは変更しない設定でコンパイルし、同じライブラリを Roslyn の `CompilationReference` とメモリ上の実装 DLL の2通りで渡す。どちらにも `AssumePure` や追加の実装ファイルを渡さない。

- Vendor は `products/Purity/examples/ExternalRules/Vendor/Rules.cs` をそのまま使い、公開する計算3件とプロパティ1件を新しい呼び出し側から使う。元のサンプルアプリにある仮定と引数のガードは含めない。
- Playground は `products/StructuralView/site/Playground/App.razor.cs` の静的メソッド2件を抽出する。製品の `tests/Field` にある DisplaySource と同じく、本体を保持して公開範囲と外側の型を変更する。参照先に Purity を導入しない場合の再検査なので、元の件数には加えない。

## 再現する

.NET 11 SDK で次の手順を実行する。`repo` は2回とも同じ入力のチェックアウト、`baseline` と `candidate` は信頼できるローカル nupkg のパス。出力先には新しいファイルを使う。入力側のソースツリーは変更しない。

```sh
cd docs/experiments/analyzers-beta8/sources
dotnet build Sources.csproj -c Release -m:1
dotnet bin/Release/net11.0/Sources.dll "$repo" "$baseline" > beta7.txt
dotnet bin/Release/net11.0/Sources.dll "$repo" "$candidate" > beta8.txt
diff -u beta7.txt beta8.txt
```

## 確認条件

各実行の終了コードが0で、SDK 付属の Roslyn と .NET の版、両入力ファイルの SHA256 が2回とも一致することを確認する。実行したアナライザー DLL の SHA256 も出力する。参照先を発行できない場合、クライアントのコンパイルに失敗した場合、診断位置がクライアント外の場合、想定外の診断 ID や重複診断があった場合は実行が失敗する。

全12行の呼び出し結果を以下の期待値と照合する。`Source` はこの表のとおり。`Binary` は両版とも全6件で PURE003 を期待する。差分があるときの `diff` の終了コードは1になる。

| 呼び出し | beta.7 | beta.8 の期待値 | 理由 |
|---|---|---|---|
| Tax | PURE003 | PURE002 | 税率が負なら例外を送出する |
| DefaultTax | PURE003 | PURE001 | 既定税率を暗黙に読む |
| ReadRate | PURE001 | PURE001 | 書き換え可能なプロパティを直接読む |
| Match | PURE003 | PURE003 | 比較モードとして現在のカルチャを選べる |
| Format | PURE003 | clean | カルチャを固定して数値を表示する |
| State | PURE003 | clean | 真偽値で文字列リテラルを選ぶ |

検証済みは clean と PURE002 の計3件。PURE002 は例外リスクが残る。PURE001 は効果検出であり、検証成功に含めない。Match の PURE003 は診断理由が比較モードの未確認に変わる。通常の MSBuild の `ProjectReference` がコンパイラに渡すのは参照用 DLL の場合があり、ここで使うライブの C# コンパイルと同じ結果は保証されない。異なる入力を混ぜて検証率を出したり、この6件から製品全体の改善量を推定したりしない。

## 実パッケージの記録

[beta.7](beta7.txt) と [beta.8](beta8.txt) の各6呼び出しと、同じものを DLL にした各6呼び出しを照合した。開発版を導入した段階で PURE003 だけを非表示にしていると、ソースで確認できた副作用が新たな PURE001 として現れる場合がある。
