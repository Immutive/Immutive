# ValueCollections の配布物と移行版を照合する

[CI](../.github/workflows/vc-parity.yml) は PR と手動起動が対象。旧配布物は[保管した GitHub Release の原本](retirement.md)から照合し、一覧非表示の NuGet.org 版は版を指定して取得する。再ビルド品は作業中のランナーの中だけに置く。

| 対象 | 検査 |
|---|---|
| GitHub Release 1.0.0 | 固定 SHA-256、全資産、タグとコミットを照合。ApiCompat の基準に使用 |
| GitHub Release と NuGet.org の 1.0.2 | 固定 SHA-256 と公開資産、所有者、署名を除く内容の一致、NuGet リポジトリ署名、3 DLL の埋込 PDB、隔離した利用例 |
| Linux 開発候補 | 現行のテスト、実測カバレッジ、同梱資料、埋込 PDB と誤った SHA の拒否、固定基準との API 比較、利用例・診断、トリミングと Native AOT、配列コピー計測 |

[移行用スクリプト](../eng/vc_parity.py) は元の検査器を一時フォルダで実行する。ソースと RepositoryUrl の参照はモノレポへ、比較用の PackageProjectUrl は従来の製品ページに固定。新しい配布候補の生成時には [eng/packages.py](../eng/packages.py) でモノレポの製品ページを指定し、パッケージ内の値を再照合する。対応する処理の書式が変われば検査を停止する。性能資料は旧入力のツリーと現在の製品ディレクトリを比較し、版番号と検査済みの Source Link 設定だけ差を許す。カバレッジは旧 CI と同じく測定と報告を行う。過去版への増減の自動合否判定は含まない。

## 両 OS で検査する候補を一つに固定する

[別ビルドでの比較](https://github.com/Immutive/Immutive/actions/runs/51069381053/job/157688321107)では、同じソースと版でも nupkg、3 DLL、3埋込 PDB、生の nuspec が不一致。改行を LF に揃えた nuspec だけが一致した。PDB を含む DLL の差だけから、実行コードの相違を断定できない。

通常の検査では Linux で全検査を通過した1個の候補とハッシュを同一 CI 実行の一時成果物 `verified-linux-input`（保持1日）として Windows へ渡す。Windows は復元前に版、コミット、SHA-256 と個別の内容を照合し、再 pack せずに .NET Framework 4.8、4.7.2 向けコンパイル、Roslyn 4.8、.NET 10 の利用例、トリミングと Native AOT を確認。検査後は両 OS の [9項目](../eng/vc_hashes.py) がすべて一致しなければ失敗する。手動起動した Windows 単独ビルドは再現性の調査専用。

[公開済み版の評価](../products/ValueCollections/docs/quality/1.0.2.md) は候補と別に扱う。CI の一時ファイルを配布物として扱わない。実際のリリースでは品質アーカイブ・権限・承認・配布後の再取得を確認する。
