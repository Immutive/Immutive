# 公開済み 1.0.0 で比較と回帰を試す

比較したいアプリの Invariants を更新しなくても、開発版の比較ツールだけを別の場所から使えるか試した。[実行結果](run.txt) は Linux、.NET SDK 11.0.101、net10.0 の小規模なアプリで得たもの。

## 例と結果

開発版の英語 README にある C# の `Window` を取り出し、時間帯の条件を `start <= end` から `start < end` に変えた。両方とも [GitHub Release 1.0.0](https://github.com/Immutive/Immutive/releases/tag/invariants/v1.0.0) を参照し、元の例の出力はどちらも `20` と `Order` だった。

別途用意した開発版のパッケージから比較ツールだけを取り出して両アプリを比較。64入力で8件の差があり、(0, 0) が有効から無効になった。両方で拒否する (−1, −1) でも違反が2件から3件になった。テストは旧版で成功し、変更後に (0, 0) で失敗した。条件を元に戻して開発版を参照するとテストは成功し、同じ条件の公開版との比較でも64入力に差はなかった。

公開パッケージは [リポジトリに記録された SHA-256](https://github.com/Immutive/Immutive/blob/6bfeeb27d2528e8b82a3813e7e29f846f11c4328a02ec5a5dd1c70b26dd356a4/eng/floor.py) と照合した。全6ビルドで別々のローカルフィードとキャッシュを使い、出力先の実行時 DLL が指定したパッケージのものと一致することを確かめた。開発版は同じ 1.0.0 の名前で手元で作成した別ファイル。現行リリース自体には比較ツールは含まれない。すべての契約、環境、今後の配布物の同値性は未確認。

## ビルドの失敗と修正

最初にパッケージに C# ファイルをそのまま置いた候補では、アプリのディレクトリ内に NuGet キャッシュを作ると SDK の既定の `**/*.cs` がツールまでコンパイルし、CS9298 で失敗した。通常の外部キャッシュだけの測定では発覚しなかった。パッケージ内では `tools/CompareInvariants.cs.txt` に変更し、明示的な `dotnet run --file` で起動する。製品側でも [任意のパッケージ試験](https://github.com/Immutive/Immutive/blob/05ad30ab1c33aa0e33f6e75467163aac445d797b5a555be516d70e2678decd95/products/StructuralView/tests/InvariantsContracts/compare.py) にこの構成を残し、SDK 10 と 11 で再現しないことを確認した。

## 再実行

このディレクトリで [再生スクリプト](replay.py) を実行する。第1引数に上記の公開パッケージ、第2引数に [実験の対象版](../README.md) で作成したパッケージを指定する。両方とも信頼できるファイルを使う。

```sh
python3 -B replay.py /path/to/published/Immutive.Invariants.1.0.0.nupkg /path/to/local/Immutive.Invariants.1.0.0.nupkg
```
