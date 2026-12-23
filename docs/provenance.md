# 移行履歴と共通方針の検査

[移行コミット](https://github.com/Immutive/Immutive/commit/189c04d2cd2c1894f7b1d41a808adc15fc3f82aa088549b9cbd8682380c77d03)の親は、試験リポジトリ、[StructuralView](https://github.com/Immutive/StructuralView/commit/5a9c80ac747e6074eaf8fb73b40663b8b6047cd623a248820c3e9eb9a1fb6384)、[ValueCollections](https://github.com/Immutive/ValueCollections/commit/e7c9f16eea8d0a54ef2c1923a71186b09078300b55e825a4c9827672d2ee0abf)の順。移行時は3親を維持するためにマージコミットを残した。以下は当時の照合結果。

| 原典 | 到達可能なコミット | 移行時のファイル | モード・種別・ID 一致 | パス補正 | 旧タグの参照先 |
|---|---:|---:|---:|---:|---:|
| StructuralView | 376 | 1,031 | 1,030 | 1 | 4 |
| ValueCollections | 167 | 225 | 223 | 2 | 5 |

[固定した参照一覧](../eng/provenance.json)で旧タグ名、参照先、注釈付きタグのオブジェクト ID を確認できる。移行した9件のタグにはモノレポで `structuralview/` または `valuecollections/` を付け、旧 CI 定義のみを除いた保存用コミット（`archive`）を参照する。その唯一の親が元のコミット（`target`）である。対応する GitHub Releases と添付19件の確認方法は[配布物の照合手順](retirement.md)を参照。

移行時に許容した差分は StructuralView の `src/StructuralView/StructuralView.csproj` と、ValueCollections の `Directory.Build.targets`、`eng/package_readme.py`。パッケージ内 README と Source Link の補正で、補正前は試験開始時のファイルと、補正後は試験完了時のファイルと完全一致させた。履歴と元のリポジトリを比較した手順は `git show ef037caa:docs/provenance.md` で参照できる。

## 現在の共通方針をオフラインで検査する

```sh
python3 -B eng/provenance.py
python3 -B -m unittest eng.test_provenance
```

ルートと移行元2製品の AGENTS と PR テンプレートの参照6箇所、共通手順、製品の入口、重複の再混入、[共通品質 v1](../assurance/v1/README.md) の4ファイルを検査する。改行は CRLF を LF に正規化する。現在の検査には旧リポジトリも完全な Git 履歴も不要。

`eng/provenance.json` の policy は移管元の記録。現在の規範は同じコミットの[開発方針](../policy/development.md)に一元化した。変更時は[改訂手順](../policy/README.md)を参照する。
