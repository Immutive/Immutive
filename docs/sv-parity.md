# StructuralView の検証範囲と実行条件

[旧 Verify](../products/StructuralView/.github/workflows/verify.yml) の受入条件を [製品別 CI](../.github/workflows/products.yml)、[品質検査](../.github/workflows/structuralview-quality.yml)、[公式サイト](../.github/workflows/structuralview-website.yml)、[追加回帰試験](../.github/workflows/sv-parity.yml)に分ける。以下は検査の対象。結果は対象コミットの Actions で判定する。

| 旧検査 | 移行先のジョブ | 主な証拠 |
|---|---|---|
| contracts | 製品別 structuralview | ソリューション、用例、ガイド整合性、両 OS の実行結果 |
| contracts | managed（Windows・Linux） | 実パッケージに対する SDK 10 と 11 の導入例、ガイド、別アプリの注文一覧、表、ツリーの出力 |
| contracts | desktop（Windows） | 独立フィードから WinForms と WPF を復元し、クリップボード操作を検査。デスクトップ画面は7日間保持 |
| contracts | editing（Linux） | ドメインと UI の分離、編集用ガイド、Blazor コンポーネント、バインディング計測 |
| contracts | rebuild（Linux） | 同一 SHA の別々の作業ツリーで Core を pack。DLL・XML・nuspec・README・LICENSE のハッシュ一致、初回利用、比較測定の短縮版 |
| native-aot | 製品別 structuralview、native（Linux） | プロジェクト参照とパッケージ参照を別に検査。net10.0 と net11.0 の注文と多言語リソースの Native AOT 実行 |
| site | blazor（Linux） | .NET 10・11 の Blazor Server・WebAssembly・Auto で生成フォームを Chromium から操作 |
| site | components（Linux） | .NET 10・11 の日英の実行例と期待値、公開 API の利用と行の実行、編集・保存・表・キーボード・タッチの動作 |
| versioned-site | 公式サイト website | v1 サイト、検索、版切替、Playground、生成したソース参照 |
| quality・performance | 品質検査 | カバレッジ、形式検証、ミューテーション、速度・割当量 |

## 実行と制約

- 追加回帰試験のコマンドはリポジトリのルートで `python -B eng/sv_parity.py managed`。末尾の引数を表中のジョブに置き換える。依存と OS はワークフローで固定。追加回帰試験は対象コミットだけで実行できる。週次、StructuralView または Invariants のリリース前、手動起動で実行する。
- [配布物の検査](../eng/sv_parity.py)は対象コミットの製品スクリプトをそのまま実行する。モノレポの RepositoryUrl、README のコミット別リンク、PDB 内の `/_/products/StructuralView/`、Git と一致するソースのハッシュを照合する。別製品のパスや別コミットは拒否する。配布元のオンライン検証と本番サイトの公開は含まない。
- 再現性の対象は ZIP 内の利用者向けファイル。アーカイブの時刻やメタデータの識別子は旧検査と同じく対象外。手動の完全ベンチマークと実ホストでの配布後の検証は別に行う。

## URL 廃止後も検査するもの

[移行記録 #7](https://github.com/Immutive/Immutive/issues/7) に従い、旧サイトのブックマーク・静的ガイド・メニュー・検索の再現は通常の CI から外す。現行サイトのガイド、検索、API、C# Playground、版の切替と復旧は引き続き [website の検査](../products/StructuralView/website/operations.ja.md)で扱う。

`site/` には実際のライブラリを使う注文・グリッドの例がある。次の検査を独立した作業ディレクトリで並行実行する。ローカルで同じディレクトリを使うときは順番に実行する。

```sh
python -m pip install -r products/StructuralView/site/browser-requirements.txt
python -m playwright install --with-deps chromium
python -B eng/sv_parity.py blazor
python -m pip install -r products/StructuralView/site/requirements.txt
python -B eng/sv_parity.py components
```

`components` は日英で各例の99入力を照合し、カバレッジと公開宣言を突き合わせてから、ローカルの操作用ページを Chromium で開く。グリッドの複数セル貼り付け、1万件のページ移動、仮想化後のフォーカス、保存と取り消しを含む。この出力は公開しない。旧サイト自体の調査が必要な場合に限り、移行時のコードと[当時の手順](../products/StructuralView/site/EDITORIAL.ja.md)を参照する。
