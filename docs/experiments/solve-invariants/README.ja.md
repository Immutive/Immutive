# 20行の注文は成立するか（#619）

在庫40個の同一商品を20行に分け、各行1〜100個、先頭行だけは顧客の要望で2個以上とする。候補は `100^20 = 10^40` 通り。既存の受注アプリは先頭行の要望を知らない。実験だけのモデル `Batch` にこの要望と在庫の式を記述し、行を持たない既存の `Allocation` と、設定アプリの `Budget` はそのまま使った。

## 実行

信頼できるこのコミットのルートで .NET SDK 11.0.101、.NET 10 ランタイム、Python 3、Debian libz3-4 4.13.3-1 を使用。
[公開済みの1.5.0](https://github.com/Immutive/Immutive/releases/tag/invariants/v1.5.0) の nupkg を作業ディレクトリの外に置き、`pkg` を合わせる。

```sh
pkg=/path/to/Immutive.Invariants.1.5.0.nupkg
work=$(mktemp -d)
demo=docs/experiments/solve-invariants
unzip -p "$pkg" tools/CompareInvariants.cs.txt > "$work/CompareInvariants.cs"
dotnet build "$work/CompareInvariants.cs" -c Release -o "$work/old"
dotnet build products/StructuralView/src/Immutive.Invariants/tools/CompareInvariants.cs -c Release -o "$work/new"
python3 -B "$demo/run.py" "$work/new/CompareInvariants.dll" "$work/old/CompareInvariants.dll"
python3 -B "$demo/matrix.py" "$pkg" "$work/new/CompareInvariants.dll"
python3 -B "$demo/z3_check.py"
```

## 実測と判定

`run.py` は各アプリを一時出力先にビルド。受注ではエントリポイントを `CheckOrder.cs` に差し替える。既存の9個を編集する際、別注文の予約だけを残し、商品2の行を途中に入れた。全行1個から各行を増やす境界例を41件ずつ実際の `Book.WithOrder` で確認。予約19個のとき在庫だけで21件、先頭行の条件を加えると1件、予約20個なら各1件と0件。拒否時の原本と別注文も検査した。最少合計20個なので残り21個以下で可能な全配分はこの候補に含まれる。

| 固定した背景 | 成立例または件数最小の一組 | 通常 / --minimum の調査区画数 |
| --- | --- | ---: |
| 20行、別注文19個 | 先頭2個、他は各1個 | 9 / 9 |
| 20行、別注文20個 | First と Fits | 19 / 21 |
| 在庫40、予約40、数量0〜100 | Range(Quantity) と Fits | 5 / 7 |
| 在庫40、予約13〜int.MaxValue、数量27〜int.MaxValue | 予約13、数量27 | 1 / 1 |
| 同上、数量28以上 | Range(Reserved)、Range(Quantity)、Fits | 7 / 13 |
| 下限と割当8、容量1〜7 | Fits だけ（Ordered だけでも矛盾） | 4 / 4 |

20行の2条件と引当の広い2条件で旧版 `--analyze` は各4,096件で未完了。新方式は各モードとも全6条件で約0.10〜0.25秒（このLinux環境で1回、dotnetプロセス起動込み、ビルド別）。速度比の測定ではない。広い引当では予約または数量の上限を外すと、符号付き加算があふれて Fits が通る。実際の生成ファクトリもその場合は外した範囲だけで拒否した。これは業務上の推奨値ではない。

- `z3_check.py` は MIT ライセンスの Z3 をシステムから呼び出す独立の検証用モデル。32ビットのビットベクトル、符号付き比較、ブロッキング節で成立4ケースの一意性と、不成立4ケースの全68部分集合（背景だけで満たす20行の範囲は除く）から極小集合5件と各除去例を確認。全8ケースで約0.58秒。手書きモデルなので利用者の C# を読まない。外部バイナリは同梱しない。
- `matrix.py` は20モデル、計1,955点・248部分集合の独立な全列挙から両モード40件を検査した。同じコードの規則・逆順引数・境界を含む。最初は定数 -1 の IL 命令を符号なしの差で誤読して失敗。差を int で計算するよう修正して全件通過。互いに独立した2件と3件の矛盾があるとき、包含極小は3件でも正しく、件数最小は2件に限る。
- 試作は整数の区間演算で保守的に失敗を判定し、両端を試し、未確定なら区間を二分。桁あふれの境界をまたぐと全 int に広げる。背景で常に成立する規則を除き、削除法で包含極小の一組を得る。`--minimum` はさらに元の候補から少数の部分集合を順に検査。各例はメソッド、実際の TryCreate と照合する。上限1の未完了時には結論を返さない。

## 採否

#621 の対象は Invariants 同梱の明示起動ツール。通常の検証、生成器、診断、配布依存を増やさず宣言を再利用できる。行の対応付けは StructuralView、状態遷移は StateMachines、信用できる予約数の集計と保存はアプリ側。一般の注文リストを自動的に20変数に展開する機能はない。対象は信頼済みの未加工ビルドの単純な int 規則。IL が分岐、呼出し、checked 演算等を含めば未対応。関連の強い変数や多くの部分集合では指数的な探索が残る。利用先で打ち切りが多く、各環境での配布・検証コストを上回る価値があれば Z3 の任意連携を再検討する。
