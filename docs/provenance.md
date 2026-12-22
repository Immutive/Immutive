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
- `--policy` は現在の作業ツリーだけを検査する。ルートと移行元2製品の AGENTS.md と PR テンプレートで[共通開発方針 第7版](https://github.com/Immutive/.github/blob/c79bf3e779ea18300bc02507397658e4edde62a6/policy/development.md)の参照 6 箇所を確認する。[共通品質ファイルの採用元](https://github.com/Immutive/.github/tree/a8161f2d26b0a1a5a3b1d6e2ab8e0e3431b27385/quality)は両製品の origin.json と照合し、製品ごとに 4 ファイルの SHA-256 を再計算する。改行は CRLF を LF に正規化する。

方針の改訂では製品側の参照と provenance.json の policy を同一 PR で更新する。採用する原典の内容は組織側の監査で別途確認する。この検査はネットワークを利用せず、タグや配布物を作成しない。
