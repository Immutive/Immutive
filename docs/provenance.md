# 移行履歴と共通方針の検査

[移行コミット](https://github.com/Immutive/Immutive/commit/189c04d2cd2c1894f7b1d41a808adc15fc3f82aa088549b9cbd8682380c77d03)の親は、試験リポジトリ、[StructuralView](https://github.com/Immutive/StructuralView/commit/5a9c80ac747e6074eaf8fb73b40663b8b6047cd623a248820c3e9eb9a1fb6384)、[ValueCollections](https://github.com/Immutive/ValueCollections/commit/e7c9f16eea8d0a54ef2c1923a71186b09078300b55e825a4c9827672d2ee0abf)の順。3 親を維持するため、移行時はマージコミットを残す。履歴監査には完全な履歴が必要で、Actions の checkout は `fetch-depth: 0` とする。

| 原典 | 到達可能なコミット | 移行時のファイル | モード・種別・ID 一致 | パス補正 | 旧タグの参照先 |
|---|---:|---:|---:|---:|---:|
| StructuralView | 376 | 1,031 | 1,030 | 1 | 4 |
| ValueCollections | 167 | 225 | 223 | 2 | 5 |

[固定した参照一覧](../eng/provenance.json)で旧タグ名、参照先、注釈付きタグのオブジェクト ID を確認できる。旧リリースとタグ名は元のリポジトリで保持する。モノレポ単体で確認できるのは、記録した 9 件の参照先が対応する製品履歴に残っていること。旧タグの実体を再照合するには、元の 2 リポジトリをタグ込みで取得した上で `--sources` を使う。後から追加したタグはこの検査の対象外。

## 実行方法

```sh
python3 eng/provenance.py
python3 eng/provenance.py --history --sources ..
python3 eng/provenance.py --policy
python3 eng/test_provenance.py
```

- 引数なしでは履歴と現在の共通方針をオフラインで検査する。履歴は移行時点のツリーだけを原典と比較し、移行後の通常の製品変更は妨げない。
- `--history` は履歴と移行差分だけを検査する。任意の `--sources ..` は `../StructuralView` と `../ValueCollections` の Git オブジェクトと旧タグを照合する。
- 許容差分は StructuralView の `src/StructuralView/StructuralView.csproj` と、ValueCollections の `Directory.Build.targets`、`eng/package_readme.py`。パッケージ内 README と Source Link の補正で、補正前は試験開始時のファイルと、補正後は試験完了時のファイルと完全一致させる。
- `--policy` はルートと移行元2製品の AGENTS と PR テンプレートの参照6箇所、共通手順、製品の入口、重複の再混入、[共通品質 v1](../assurance/v1/README.md) の4ファイルを検査する。改行は CRLF を LF に正規化する。

`eng/provenance.json` の policy は移管元の記録。現在の規範は同じコミットの[開発方針](../policy/development.md)に一元化した。変更時は[改訂手順](../policy/README.md)を参照する。
