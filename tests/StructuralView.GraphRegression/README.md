# 定義グラフと有限選択の回帰

完全な定義は共通グラフに保持し、入力値を読まずに有限な選択計画を作る契約を検証する。依存パッケージのないconsoleテストで、実装の索引方式やサイズではなく、探索・配置・比較・入力評価の観測結果を確認する。

```bash
dotnet run --project tests/StructuralView.GraphRegression -c Release -f net10.0
dotnet run --project tests/StructuralView.GraphRegression -c Release -f net11.0
```

境界の項目数、再帰・共有、識別子の衝突、Reflectionと明示定義の一致、全体と選択のComparer、ルート・各行・グループ直下の配置、入力変換、追加項目、条件付き比較、例外共有、選択の出所、有限な構造保存を対象とする。時間や割当量の閾値はテストの成功条件にしない。
