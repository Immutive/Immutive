# [#509](https://github.com/Immutive/Immutive/issues/509)　型の初期化をたどる範囲

## 入力と見方

beta.8 で最初の理由が `type initialization may have effects` だった469件を先に選ぶ。インスタンス376件、ジェネリックの型にあるもの309件、非スカラー入力336件、非スカラー結果279件は互いに重複する。選定した469件には、非ジェネリックの型にある静的メソッドで、メソッド自体も型引数がなく、スカラーを入出力とする例がない。初期化を確認できた場合にも、残りの処理や署名で検査が止まりうる。

[compare.py](compare.py) は同じ4製品のソースのハッシュと全件の対応を確認してから、469件の最終診断と主な理由を再集計する。未確認のまま最初の理由だけが変わったケースを検証成功に足さない。

```sh
python3 -B compare.py "$results/baseline-census.json" "$results/census.json"
```

- StructuralView の `MemberNodes.Evaluating` は参照の有無を表す object を作る。`BclCollectionPolicies.Instance` と `ProjectionTraversal.KeyComparer.Instance` はフィールドを持たないクラスを暗黙のコンストラクターで生成する。初期化時の生成を確認できても、その参照をスカラーとして読んだり、比較器の動作を信用したりできるわけではない。
- ValueCollections の `ValueArray<T>.Empty` は `ImmutableArray<T>.Empty` と `EqualityComparer<T>.Default` に依存する。利用者の型や標準の比較器への呼び出しは、型名や宣言の readonly だけでは検証できない。
- 明示した静的コンストラクター、初期化式からの任意メソッドの呼び出し、別々の部分宣言の間で初期値の順序に依存する式、型をまたいで循環する依存は見送る。保守的な制限のため、実行しても副作用のないプログラムが未確認になる場合がある。

## 反例と追試

`products/Purity/tests/Contracts/TypeInitialization.cs` の同名型を使った税額計算で、`static readonly int Rate = 8;` のある型に `[Pure] public static int Tax(int amount) => amount * Rate;` だけを置く。beta.8 の同じテストではこの最初の条件で PURE003 が出た。比較するには、beta.8 の隔離コピーでこのテストを追加し、Contracts の Program.cs に `await TypeInitialization.Run(references, analyzers);` を置く。

`Rules.Rate` → `Rates.Standard` → `Basis.Percent` をたどる。値7の宣言、時計への書き換え、値7への復元で結果を比較する。別の型の参照、宣言の順序、循環、同じ行にある別の初期化、イベント、ユーザー定義の型変換、スレッド固有の格納場所、暗黙の同期、例外の可能性、深い依存関係も検査する。初期化に失敗すると実行環境が失敗を記憶するため、初期化中の未検証の算術や危険な変換は PURE003 に残す。メソッド本体での除算のリスクは PURE002、時計の読み取りは PURE001。

従来の `EncodingContracts` の通常の文字列と `References` の `public static int Rate { get; } = 3;` は、初期値がリテラルで暗黙の初期化しかない。対応した初期化検査で確認できるため期待を変更した。別の宣言による時計の読み取り、明示的な静的コンストラクター、UTF-8 の特殊な検査の制約は維持する。

```sh
dotnet run --project tests/Contracts -c Release -f net10.0
dotnet run --project tests/Contracts -c Release -f net11.0
```

## 初期化の変更だけを適用した試験

基点は `1473e39136f15a61b30d97f39a2e3929ee5256d7e0e77029d206bf86ed2bcb9a`。SDK 11.0.101、net10.0、Roslyn 4.14.0。ほかの変更を混ぜず、上記の新規ファイルと初期化検査、関連する2件の期待を変更し、3種類のテストだけを実行した。パッケージへの統合後の測定とは独立した結果である。

```text
beta.8
Rules.cs(1,121): warning PURE003: Cannot verify Rules.Tax (type initialization may have effects)

初期化検査の変更後
PASS Purity type initialization contracts (46 cases)
PASS Purity encoding contracts (31 cases)
PASS Purity referenced project and DLL contracts (80 cases)
```

## 最終パッケージでの結果

[beta.8 で型初期化が最初の理由だった469件の再測定](results.txt)では、453件が同じ理由に残った。MemberNodes.cs の8件、BclCollectionPolicies.cs の6件、ProjectionTraversal.cs の2件は初期化の検査を通った後、引数、受信者、ジェネリックの形など他の条件が理由となった。469件のうち PURE003 を解消した例はなかった。

例えば ValueCollections の SpecializedCollections.cs では39件が引き続き型初期化を理由とする。ValueDeque の Empty は既定の等値比較器と不変リストを組み合わせる。型初期化を認める場合にも、利用者の比較コードが呼び出される段階と、単に比較器を保存する段階を分けて検査する必要がある。

また、属性なしの sealed クラスでインスタンスの一部だけを検査する場合は、そのクラス自身や基底クラスに静的初期化があれば対象から外れる。別の型にあるスカラーの初期値が使えるようになっても、この制約は残る。
