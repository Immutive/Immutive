[English](README.md)

# C# の集計が読んだ項目と生成後の依存関係を確認する

[調査 #480](https://github.com/Immutive/Immutive/issues/480) の試作。通常の C# から [受注数量](orders.md) と [棚番号](shelf.md)、[電力料金](billing.md) と [Optimize 無効時](disabled.md) の関係図を生成した。手で図を保守する必要はない。配布用 NuGet には含めない。

## 結果

- 受注の `lines.Sum(x => (long)x.Units)` と検算用の式で参照先を Shelf に変えた。各14種類の関係のうち、Total と検算側のローカル関数 Show の読み取り先が Line.Units から Line.Shelf に変わった。数量集計は200000→200003→200003、棚番号は100000→100000→100001。業務式から、どの編集が結果に影響するかを確認できる。
- [5製品と請求例](https://github.com/Immutive/Immutive/blob/6d98b4a309152fba403521a267b95095e998c54f7ba072f78c1358c64c744fe5/docs/experiments/optimize-billing/README.ja.md) で44種類。Reading の Immutable、Amount の Pure、MeterValue.Units の Range(0,9999) と生成された TryCreate、StructuralView が追加した BeginEdit と入力欄の Set、ValueList の SetItem と Sum を検出した。Total が読むのは Reading.Units。Bill.Price は外側の Run で読む。off では42種類になり、SetItem と Sum の置換だけが消えた。
- 生成前の同じコンパイルで別の生成器による追加メソッドの解析には依存できない。そこで [Analyzer](Probe/Probe.cs) が生成後のシンボル、呼び出し、読み取りと実際のインターセプターを調べる。生成コードの本体は走査せず、業務コードからの参照をたどる。結果はコンパイラーの SARIF に情報診断 IMO480 として渡し、[別の処理](render.py) で Mermaid に変換する。調査専用のため通常の製品ビルドには影響しない。

## 読み方と限界

矢印は利用側から参照先へ向く。read はソースにある項目の参照候補、call はソース内メソッドの呼び出し、use はリストや LINQ の利用、edit は編集 API の利用、attribute は属性の宣言、intercept はコンパイラーが認識した置換先。同じ関係の複数回の出現はまとめた。記号は一部全角で表示する。

静的な関係だけを表す。例えば MeterValue の制約だけでは、Reading が必ず検証を経て作られることは証明できない。属性の偽装、動的呼び出し、別名、完全な制御フロー、すべての書き込み、行の版や実行回数も判定しない。ラムダは外側の宣言に集約し、同名ローカル関数を区別できない場合がある。intercept があっても実行時には通常処理に戻り得る。結果を同じビルド中の最適化の許可には使わない。

## 再現

.NET SDK 10.0.405 と Python 3.10 以上。このブランチのルートで [#478 の版](https://github.com/Immutive/Immutive/tree/6d98b4a309152fba403521a267b95095e998c54f7ba072f78c1358c64c744fe5) を別に用意する。Linux x64 で [#476 の検証版](https://github.com/Immutive/Immutive/commit/fdaf59dde527e1edfa5fb2488c9f544e168bd67d37f11a3216338be8c8791f5b) のローカル NuGet を使用した。同じ版名で作り直した場合は新しい NUGET_PACKAGES を指定する。

```sh
git worktree add --detach ../billing-478 6d98b4a309152fba403521a267b95095e998c54f7ba072f78c1358c64c744fe5
billing="$(realpath ../billing-478/docs/experiments/optimize-billing)"
cd docs/experiments/optimize-evidence-graph
python3 -B run.py /path/to/Immutive.Optimize.0.2.0-beta.1.nupkg "$billing"
```

[実験](run.py) は各アプリを一時ディレクトリにコピーし、参照・ビルド設定を補って図を再生成する。実行する3構成は各アプリの検算も使う。off は置換回数を要求するテストを含むためコンパイルだけ行う。出力は `PASS 14 14 44 42`。試験対象の式と型名は検算にだけ使う。Analyzer と図の生成はこの名前にもソースのハッシュにも依存しない。
