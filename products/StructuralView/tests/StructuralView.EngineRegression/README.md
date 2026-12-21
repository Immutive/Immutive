# エンジンの意味論回帰テスト

遅延評価・比較・型付き経路の意味を維持していることを確認する独立したコンソールアプリです。外部テストパッケージに依存せず、1件でも失敗すると終了コード1を返します。

```sh
dotnet run --project tests/StructuralView.EngineRegression -c Release -f net10.0
dotnet run --project tests/StructuralView.EngineRegression -c Release -f net11.0
```

`dotnet test` では実行されないため、CIから上記コマンドを明示的に実行してください。公開APIの利用可能性は別アセンブリの `StructuralView.Acceptance` で検証します。

## 検証する契約

- `HasChanges` は最初の差分まで評価し、未到達のGetterを読みません。失敗したGetterも、後続の列挙や描画で再実行しません。
- 並行した列挙と描画は、取得した値・ノード・差分を再利用します。
- 動的定義とReflectionの双方で、型付き行の経路と独自比較器の意味を維持します。キー照合に使うGetterの値も共有します。
- 単一値列の比較は、NaNのビット表現や符号付きゼロを誤って変更と扱いません。
- 共有する型付き列のVisitorでは、正常終了・停止・例外時に構造体の集計状態を呼び出し元へ返します。停止後のGetterを読まず、独自比較器を使います。

Source Generatorも公開Builder経由で同じ型付き列を使います。生成された公開コードのコンパイル・利用は別の受入テストで確認します。実行時間やゼロアロケーションの保証は、このテストの対象外です。
