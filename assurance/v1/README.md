# 共通品質報告 v1

原典は [Immutive/.github の品質実装 a8161f2](https://github.com/Immutive/.github/tree/a8161f2d26b0a1a5a3b1d6e2ab8e0e3431b27385/quality)。4ファイルは原典と採用済み2組の内容が一致し、origin.json のハッシュに一致することを確認した。現行の `assurance/report.py` は11パッケージの候補インベントリ、v1は2パッケージの実行証拠・比較・訂正履歴を検証する。片方をもう片方の代替と扱わない。

```sh
python3 -B -m unittest discover -s assurance/v1
```

製品ディレクトリからの CLI、Python import、単体テストは本ディレクトリを使う。v1 の履歴は旧リポジトリの実行 URL を検証する。新規のモノレポ実測を旧 URL に置き換えない。モノレポの実行記録への拡張、版別の公開、E0〜E7 の残件は [#39](https://github.com/Immutive/Immutive/issues/39) で扱う。
