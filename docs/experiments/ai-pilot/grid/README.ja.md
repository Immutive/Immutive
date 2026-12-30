# Blazor の絞り込みで選んだ行を確かめる

[English](README.md) · [予備試験](../README.ja.md) · [保存境界の追加検査](../boundary.ja.md) · [製品の修正 #451](https://github.com/Immutive/Immutive/issues/451)

#328 で、数字を符号に設定した環境だと数値の先頭桁を失う例が見つかった。同じ原因で候補番号の読取りも変わるかを製品のグリッドで調べた。元の提出物、受入検査、採点は変更していない。この追試は4群の追加試行には数えない。

[11行のアプリ](Page.razor)でキー40〜50に区分20〜30を割り当てる。[Chromium での操作](replay.py)では、最初に11行あることと符号設定を確認し、Zone 列の見出しから候補を開く。「30 (1)」の内部番号が 10 であることを確かめ、表示名を選択する。選択後に行が1件だけ残り、そのキーが50なら期待どおり。

|現在のカルチャの正符号・負符号|修正前の行キー|修正後の行キー|
|---|---:|---:|
|+ と -|50|50|
|1 と -|40|50|
|+ と 1|40|50|

修正前は 10 を正または負のゼロとして読み、先頭の区分20を選んだ。修正後は内部番号だけを符号なしの不変書式で読む。追試は修正前の誤選択2件も再現できなければ失敗する。業務入力の書式は各条件で InvariantCulture に固定した。

## 追試

ローカルに次の版のソースを別々に用意する。引数は products/StructuralView を含む各ルート。スクリプトは引数の版を切り替えない。

- 修正前は [3442c45c](https://github.com/Immutive/Immutive/commit/3442c45ccf1e00c5bd91d6c52c9b7ee181df683b48868d6172a87dbeb559528b)。
- 修正後は [4422f8cc](https://github.com/Immutive/Immutive/commit/4422f8ccb7135c90088763acd249d0f3e39c4c8c7311df45ecf3f1bb6981ed85)。

Linux、.NET SDK 11.0.101、ASP.NET Core 10.0.16、Python 3.12、Playwright 1.62.0、Chromium 156.0.8078.79 で確認した。製品の NuGet 依存を復元できる環境とヘッドレス Chromium が必要。Python 環境に [既存の依存](../../../../products/StructuralView/site/browser-requirements.txt) を用意し、このディレクトリで実行する。

```sh
python3 -m pip install -r ../../../../products/StructuralView/site/browser-requirements.txt
python3 replay.py /path/to/before /path/to/after --chromium /usr/bin/chromium
```

Playwright の Chromium を導入済みなら末尾のオプションを省略できる。ビルド出力は一時ディレクトリに置く。各条件でローカルの Interactive Server を起動し、接続後の初期化で符号を設定する。試行用のプロセス全体に作用するため、利用者が共有するサーバーにはこの設定方法を適用しない。

正符号を 1 にしたまま起動した別の試行では、SignalR の接続交渉でプロトコル版を解釈できず、画面に到達しなかった。今回の修正と6条件の確認は接続後の選択操作に限る。全カルチャ、他のホスト、公開パッケージ、永続化への保証は含まない。
