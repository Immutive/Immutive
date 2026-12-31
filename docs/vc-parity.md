# ValueCollections の配布物と開発候補を検証する

[CI](../.github/workflows/vc-parity.yml) は週次、ValueCollections のリリース前、手動起動が対象。互換性の基準はハッシュを固定した配布物を使う。週次には一覧非表示の NuGet.org 版も版を指定して取得する。再ビルド品は作業中のランナーの中だけに置く。

| 対象 | 検査 |
|---|---|
| GitHub Release 1.0.0 | 固定 SHA-256、全資産、タグとコミットを照合。ApiCompat の基準に使用 |
| GitHub Release と NuGet.org の 1.0.2（週次） | 固定 SHA-256 と公開資産、所有者、署名を除く内容の一致、NuGet リポジトリ署名、3 DLL の埋込 PDB、隔離した利用例 |
| Linux 開発候補 | 現行のテスト、実測カバレッジ、同梱資料、埋込 PDB と誤った SHA の拒否、固定基準との API 比較、利用例・診断、トリミングと Native AOT、配列コピー計測 |

[検査スクリプト](../eng/vc_parity.py)は製品の `eng/validate.py`、`eng/check_aot.py`、`eng/quality/probe.py` を直接実行する。ローカルの pack、比較用パッケージ、[公開候補](../eng/packages.py) の RepositoryUrl と Source Link はいずれも Immutive/Immutive を指す。PackageProjectUrl は[製品ディレクトリ](https://github.com/Immutive/Immutive/tree/main/products/ValueCollections)を、パッケージの日英 README はビルドしたコミットの資料を参照する。

[性能資料の検査](../products/ValueCollections/eng/check_publication_evidence.py)は、対象コミットの入力ファイル名、モード、内容の SHA-256 を、確認済みのモノレポの入力と照合する。`Directory.Build.props` の版番号だけを正規化する。記録済みの実行番号・原本コミット・測定値と日英の表を維持し、旧リポジトリの取得や旧履歴の走査を行わない。測定条件を変更した場合は再測定の根拠と入力の指紋を合わせてレビューする。カバレッジは測定と報告を行い、過去版からの増減を自動で合否判定しない。

### 1.1.3 候補の測定

[測定コミット](https://github.com/Immutive/Immutive/commit/9ba7f3d952708b9d5ef29b59d0f19b2e0c55fee7cae5571c2bb0e2b8eab97987)で[競合比較125件と辞書の保持量14条件](../products/ValueCollections/docs/ja/benchmarks.md)を再測定した。共有環境で3組を別々の CPU に固定し、125件のうち91件で99.9%信頼区間の半幅が平均を超えた。ソート済みの辞書と集合の性能はこの表から判断できない。初期化子の VC002 診断を含む Analyzer とランタイムの両方を同じコミットで照合する。

### 1.1.2 候補の測定

[測定コミット](https://github.com/Immutive/Immutive/commit/e38b863c2ff78280edb66b90a5a55ac00eea81168f1015e89644a7e21ae07fcf) と同じソースで[競合比較と辞書の保持量](https://github.com/Immutive/Immutive/blob/fdb1cc93d6dd6d0ca5f1150a438b75668c540591567b6dadcf9867e13d347ec2/products/ValueCollections/docs/ja/benchmarks.md)を再測定。生成プロジェクトのビルドが120秒で時間切れになったため、上限を600秒に延ばした。共有環境で競合比較を別々の CPU に固定して並列実行した。旧版との時間差から優劣は判断しない。

[集合の追試](https://github.com/Immutive/Immutive/blob/c8ebf00e755b6bb4c2a2dfce50f95de5b0dbd4d4b99d16c6b70cb2ff1385466f/docs/experiments/sorted-set/README.md)では同じ順で日付を照合するときの割当が減った。逆順と大量重複で一時表へ切り替わると割当が増えた。欠番削除に時間がかかった初回候補と、削除を従来の実装に戻した修正版の結果を分けて残した。

### 1.1.1 候補の測定

[27fd8eb](https://github.com/Immutive/Immutive/commit/27fd8eb4a6cef21af92fc280d1e9c7e83dfdd5a3543d2f43b82fa0edf40e5fca) で[比較125件と辞書の保持量](https://github.com/Immutive/Immutive/blob/5c37431a122fba0f3ef36a1fd84262979115e223119a5b356651c14d46ea8f20/products/ValueCollections/docs/ja/benchmarks.md)を再測定した。測定入力のうち候補との差は版番号だけで、照合範囲は変えていない。共有環境で三つの比較を順に実行し、125件中99件で99.9%信頼区間の半幅が平均を超えた。実行時間の順位は判断しない。旧版の CSV と保持量の記録も残した。

今回の変更は `ValueLookupBuilder` の初回構築に限られる。上記の辞書検索とは別に、[受注データでの比較](https://github.com/Immutive/Immutive/blob/c1f56f66eff3ea0b92ea96b8fa78eadda20a4b67aa48e443778a4a902952bf4a/examples/BusinessDataManagement/equivalent/README.md)で初回の割当減と、最初の追記に移る容量確保を確認した。

### 1.1.0 候補の測定

[bf5b819](https://github.com/Immutive/Immutive/commit/bf5b819b26eab92ff19ff07c4c7292fe88e8c0a49b09df7ff73151f944d26e41) で [競合125件と辞書の保持量](https://github.com/Immutive/Immutive/blob/7285603fb73a44cf971283d562b3793dfb21398b6f9be99209dc9c659cd5e8cc/products/ValueCollections/docs/ja/benchmarks.md)を再測定した。測定した入力との差分は版番号のみ。測定済みソースの SHA-256 を更新し、版番号を除く入力が違う場合は従来どおり拒否する。旧版の実測と混ぜない。ベンチマークを並列実行するときは生成先の競合を避けるため、別の作業ディレクトリを使う。

### 過去の配布元 URL の変更と測定条件

`3325ed76` で確認した入力からの差分は、`Directory.Build.props` の RepositoryUrl、`Directory.Build.targets` の製品直下の SourceLinkUrl、`src/Immutive.ValueCollections/Immutive.ValueCollections.csproj` の PackageProjectUrl の3か所。各 Git blob は該当 URL だけを置換した結果とバイト単位で一致した。計測対象の C# ソース、ベンチマーク、SDK とビルド条件、既存の125件の測定結果に変更はない。入力の照合値はこの3ファイルを含む区分だけを更新し、以後も URL を含めて検査する。公開済みパッケージは当時のソースと署名を照合する。

## 製品ディレクトリでの軽量検査

`products/ValueCollections` で `python3 -B eng/validate.py --check` を実行する。通常のチェックアウトでは共通の `assurance/v1` を含む全件が対象。製品だけをコピーした環境では、履歴の追記、アーカイブの再現、比較方針の差し替え防止、検証結果の改変検出の4件を未実施と明記し、`check-product` として記録する。モノレポの構成ファイルが残っている状態で共通実装が欠落した場合は失敗する。

## 両 OS で検査する候補を一つに固定する

[リリース時](../.github/workflows/release-route.yml)は `pack` ジョブが渡す成果物 ID とマニフェストの SHA-256 が必須。Linux でこの配布物を検査して Windows に渡す。週次と `vc-parity.yml` の単独手動実行では Linux で候補を作成する。

リリース用の一式を手元で照合する場合は、リポジトリ直下で次のコマンドを実行する。引数には検証済みの 1.0.0、同じコミットで作成した配布用ディレクトリ、作成ジョブが記録した `release.json` の SHA-256 を渡す。製品の `artifacts` に既存の nupkg がある場合は別のクリーンな作業場所を使う。

```sh
python3 -B eng/vc_parity.py "$BASELINE" --release "$BUNDLE" "$MANIFEST_SHA256"
```

製品・版・コミット・ハッシュを照合し、ソースのビルド、テスト、カバレッジ測定を維持したまま、配布物をそのまま API 比較と利用側の検査に使う。入力が不正な場合や検査後の nupkg が配布物と異なる場合は失敗する。このコマンドはタグ作成や公開を行わない。

[別ビルドでの比較](https://github.com/Immutive/Immutive/actions/runs/51069381053/job/157688321107)では、同じソースと版でも nupkg、3 DLL、3埋込 PDB、生の nuspec が不一致。改行を LF に揃えた nuspec だけが一致した。PDB を含む DLL の差だけから、実行コードの相違を断定できない。

通常の検査では Linux で全検査を通過した1個の候補とハッシュを同一 CI 実行の一時成果物 `verified-linux-input`（保持1日）として Windows へ渡す。Windows は復元前に版、コミット、SHA-256 と個別の内容を照合し、再 pack せずに .NET Framework 4.8、4.7.2 向けコンパイル、Roslyn 4.8、.NET 10 の利用例、トリミングと Native AOT を確認。検査後は両 OS の [9項目](../eng/vc_hashes.py) がすべて一致しなければ失敗する。手動起動した Windows 単独ビルドは再現性の調査専用。

[公開済み版の評価](../products/ValueCollections/docs/quality/1.0.2.md) は候補と別に扱う。CI の一時ファイルを配布物として扱わない。実際のリリースでは品質アーカイブ・権限・承認・配布後の再取得を確認する。
