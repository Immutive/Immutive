# メタデータ・帳票値・構造保存の受入テスト

追加パッケージを使わないコンソールテストです。ライブラリとは別のアセンブリから公開APIだけを呼びます。

```sh
dotnet run --project tests/StructuralView.MetadataAcceptance -c Release -f net10.0
dotnet run --project tests/StructuralView.MetadataAcceptance -c Release -f net11.0
```

`dotnet test` の対象ではありません。成功時は終了コード0、失敗時は終了コード1を返します。

入力なしの項目探索、再帰の深さ制約、基本型と数値性、帳票値の状態、フィールド固有の比較・表示、子スキーマ再利用時の規則継承、構造JSONの検証と差分を確認します。Getterを実行せずにメタデータを取得できること、書式や翻訳で値の差分を変えないこと、値比較の規則で行キーの照合を変えないことも検証します。

意味の同一性を自動で証明するテストではありません。単位・計算規則・比較規則・業務上の意味は利用側が安定したIDを付け、定義の変更を監査します。
