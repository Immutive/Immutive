# StructuralView の旧 CI と移行先の対応

[旧 Verify](../products/StructuralView/.github/workflows/verify.yml) の受入条件を [製品別 CI](../.github/workflows/products.yml)、[品質検査](../.github/workflows/structuralview-quality.yml)、[公式サイト](../.github/workflows/structuralview-website.yml)、[追加回帰試験](../.github/workflows/sv-parity.yml)に分ける。以下は検査の対象。結果は対象コミットの Actions で判定する。

| 旧検査 | 移行先のジョブ | 主な証拠 |
|---|---|---|
| contracts | 製品別 structuralview | ソリューション、用例、ガイド整合性、両 OS の実行結果 |
| contracts | managed（Windows・Linux） | 実パッケージに対する SDK 10 と 11 の導入例、ガイド、別アプリの注文一覧、表、ツリーの出力 |
| contracts | desktop（Windows） | 独立フィードから WinForms と WPF を復元し、クリップボード操作を検査。デスクトップ画面は7日間保持 |
| contracts | editing（Linux） | ドメインと UI の分離、編集用ガイド、Blazor コンポーネント、バインディング計測 |
| contracts | rebuild（Linux） | 同一 SHA の別々の作業ツリーで Core を pack。DLL・XML・nuspec・README・LICENSE のハッシュ一致、初回利用、比較測定の短縮版 |
| native-aot | 製品別 structuralview、native（Linux） | プロジェクト参照とパッケージ参照を別に検査。net10.0 と net11.0 の注文と多言語リソースの Native AOT 実行 |
| site | site（Linux） | Blazor Server・WebAssembly・Auto、旧 URL・アンカー、Playground と公開 API の例、旧サイトの日英操作 |
| versioned-site | 公式サイト website | v1 サイト、検索、版切替、Playground、生成したソース参照 |
| quality・performance | 品質検査 | カバレッジ、形式検証、ミューテーション、速度・割当量 |

## 実行と制約

- 追加回帰試験のコマンドはリポジトリのルートで `python -B eng/sv_parity.py managed`。末尾の引数を表中のジョブに置き換える。依存と OS はワークフローで固定。サイト試験には移行元の履歴を含む完全なチェックアウトが必要。
- 配布物の検査では、一時作業ツリー内の旧検査器のうち、リポジトリ URL、PDB のルート、README のリンク、pack の RepositoryUrl を[アダプター](../eng/sv_parity.py)で補正する。書換え対象が変わった場合は停止する。製品ソース・テストの期待値・パッケージの内容は編集しない。配布元のオンライン検証と本番サイトの公開は含まない。
- 再現性の対象は ZIP 内の利用者向けファイル。アーカイブの時刻やメタデータの識別子は旧検査と同じく対象外。サイト回帰は旧検査器の絶対パス対応を利用し、旧サイトの公開用成果物は作業終了後に破棄する。
- 旧サイトの変更時限定の追加トレース可視化、手動完全ベンチマーク、実ホストからの配布後の検証は別の確認事項。通常検査の成功から実リリースの可否を判断しない。
