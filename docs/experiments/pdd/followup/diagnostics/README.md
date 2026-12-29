# 整数の比較と範囲が矛盾しているときに気付けるか

.NET SDK 11.0.101 でこのフォルダから実行する。Repo は対象のリポジトリの絶対パス。

```sh
dotnet build -c Release -p:Repo=/path/to/Immutive
dotnet bin/Release/net11.0/Probe.dll
```

Roslyn で通常のクラスと既存の Range、Invariant 属性をコンパイルする。比較演算子6種と区間6種の全対216件で、順序を逆にした宣言を使う。期待値は各区間内の全ての整数対を C# の演算子で直接評価して決定。別の12件には境界、比較の向き、対象外も含む。nullable、long への暗黙変換、メソッド呼出は矛盾していても診断を期待しない。

| 検査対象 | 期待 | 検出 | 見逃し | 余分な報告 |
|---|---:|---:|---:|---:|
| [既存](https://github.com/Immutive/Immutive/commit/187b4cd85dde6b478ed30a0f5ad49158e546c17ade1b947b7cb91d4d7c8961d9) | 74 | 0 | 74 | 0 |
| [INV004](https://github.com/Immutive/Immutive/commit/4777380275ecc2564fc4c518ad3d54192cbbd422eaaaaa9c9038e3094c217ef6) | 74 | 74 | 0 | 0 |

既存版は検出を要求したテストが失敗する。診断は情報レベル。パッケージ検査では .editorconfig でエラーに昇格し、設定と注文など4つの矛盾と隣接する正常例を net10.0 と net11.0 で比較する。実行時のコード生成と検査を変更しない。既存ビルドに対する追加の価値は、テスト入力を作る前に不可能な比較と値域を示せること。合成例の比率は実案件の不具合率や人時削減を表さない。単発の経過時間は性能比較に使わない。

[定数の参照先と括弧への対策後](https://github.com/Immutive/Immutive/commit/b95e2d27ab773c08dfb2d3bf3892e272cc2eea1efda60792513df5736ff7ae37) も同じ228件で検出74件、見逃し・余分な診断とも0件。配布検査用の設定では、成立する比較を拒否例と別ファイルに分け、誤診断で期待するエラーを代用できないようにした。
