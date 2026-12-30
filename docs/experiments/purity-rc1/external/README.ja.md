# [#526](https://github.com/Immutive/Immutive/issues/526)　別のプロジェクトと実装 DLL を調べた結果

## 3種類の検査を区別する

- Roslyn が同一の C# コンパイルを参照先として渡した場合、スカラーに具体化した公開静的ジェネリックメソッドを対象に加えた。呼び出す側で型引数、値渡しの引数と結果の種類を確認し、生成側では型引数が未確定の本体を検査する。生成側の選択を守り、参照先が別に信頼した仮定は持ち込まない。推論が通っても、あらゆる型引数に対する結果の不変性は保証しない。
- 実装 DLL を手元で調べる CheckBody は同じ静的クラスの補助メソッドをトークンで特定する。同じ名前の別のオーバーロードを信用しない。制限は呼び出しの深さ8、繰り返しも含めて全32回。検証対象のバイト列と配布物の一致は別途確認する。明示して生成した宣言は PURE005 を伴う仮定であり、参照専用 DLL、MVID が違う別実装への差し替えでは無効になる。MVID を保持した変更や実行時の差し替えを検出するものではない。
- SDK のキーワード検索は tests/Field から実行する独立のオフライン試験。CheckBody CLI は列挙型を返すメソッドを受け付けない。通常のコンパイラが与える DLL 参照では本体を再検査しない。選定17件にこの試験の成功や利用者の仮定を加算しない。

## 実際に変わった判定

`public static T Select<T>(bool flag, T yes, T no) => flag ? yes : no;` を別のプロジェクトで宣言した。元の beta.9 の実装では `Rule.Select(true, 7, 9)` が PURE003 になった。修正後は同じ参照先で診断なし。時計を使う実装に変更すれば PURE001 になる。別の依存のソースを同じアセンブリ名の実装に差し替えると PURE003。利用側と参照先が両方とも時計を読む依存を参照すると PURE001。DLL だけを渡せば引き続き PURE003。

以前の CheckBody は `public static int S(int n) => Other(n);` と `static int Other(int n) => n;` を同じクラスに書いても `operation` で止まった。変更後は検査を通過し、呼び出した補助メソッドが時計を読めば `operation` になる。補助メソッドを通じた結果を明示的に利用する試験では、変更前の宣言を時計入りの別実装に対して使うと PURE004 と PURE003、元の実装に戻すと PURE005 になる。

## 静的初期化をどこまで確認できたか

SDK 11.0.101 に同梱された Roslyn の `SyntaxFacts.GetKeywordKind` を対象とした。[実測結果](sdk.txt)にある `.cctor` の11バイトは `newobj`、`stsfld`、`ret` の順だった。比較器のインスタンス生成時に実行されるコンストラクターの7バイトは `ldarg.0`、`call Object..ctor`、`ret`。名前に依存しない共通検査で、入れ子の型と保存先の一致、private static readonly、インターフェイスの型仕様、初期化処理やフィールドとファイナライザーがないこと、既知の .NET 10・11 の System.Object の宣言先と署名を確認した。比較器自体のメソッドは検査対象外。割り当てが必ず成功することや、初期化がいつ行われるかは判断できない。

Field の差し替え試験は従来の17件に、不変の保存先、書き換え可能な保存先、コンストラクターと静的コンストラクターの時計参照を加え、21件。Body の検査は信頼できるコンパイラ出力に限定し、未知の SDK への適用や実行時の同一性を主張しない。

## 追試

候補版の製品を checkout し、その products/Purity ディレクトリを絶対パスで `product` に設定する。次をこの記録のディレクトリから実行する。SDK 11.0.101 と .NET 10 のランタイム、参照パックが必要。

```sh
probe=$(mktemp -d)
cp Program.cs Initializer.csproj "$product/global.json" "$product/tools/CheckBody/LeafBody.cs" "$product/tests/Field/ExternalBody.cs" "$probe"
(cd "$probe" && dotnet build -c Release -m:1 --disable-build-servers --source . && dotnet bin/Release/net11.0/Initializer.dll)
cd "$product"
dotnet run --project tests/Contracts -f net10.0 -c Release
```

契約テストの対象は ExternalExpansion、BinaryBodies、ReviewedCalls および References。最初のコマンドは付属の SDK だけを調べる試験で、CheckBody の CLI でキーワード検索に仮定を発行するものではない。
