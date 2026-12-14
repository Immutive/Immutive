# 検証手順

.NET 10 と 11 の SDK、Python 3 を使います。リポジトリのルートで実行します。

```sh
python3 eng/verify.py
dotnet run --project benchmarks/StructuralView.Benchmarks -c Release -- --verify
```

最初のコマンドは警告をエラーとしてビルドし、各テスト用コンソールを起動します。生成コード、Reflection、実行時定義の値・経路・比較・書式を照合します。パッケージを一時ディレクトリで作り、ソースを参照できない利用側から [注文の例](../examples/OrderReview/Program.cs) を実行します。Markdown と HTML の出力をファイル単位で照合します。[Reflection の例](tree.md) もパッケージから実行し、自作のツリー表示を生成版と照合します。

さらに、インストール済みの安定版 .NET 10 SDK のうち最も新しいものを選び、言語バージョンを指定せずにモデルと利用側を別のアセンブリでビルドします。利用側で `Order.StructureView` と `Order.StructureFields` を使って明細 7 の単価を確認します。DLL のファイルバージョンはパッケージの数値部分に、アセンブリのバージョンはメジャー番号に連動することも検査します。[動的な項目の追加と属性なしの例](views.md) は .NET 10 と 11 の両方で検証します。

二つ目のコマンドでは [性能とメモリ](../benchmarks/README.md) を調べます。時間計測は並行ビルドが終わってから実行してください。

## Native AOT

Linux x64 では C/C++ リンカーと zlib 開発用パッケージを用意し、次を実行します。

```sh
python3 eng/verify.py --aot
```

生成コードと実行時に明示した定義を使うアプリ、ローカルパッケージだけを参照する注文例をネイティブ実行します。Reflection を利用する経路は動的コード生成とメンバー情報を必要とします。
