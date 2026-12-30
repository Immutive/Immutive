# [#528](https://github.com/Immutive/Immutive/issues/528) で実際の依存を調べた結果

## 対象を固定する

rc.1 の実装 `7b4085b6d8bf61ef12ad0310bbf4e0bbe24f1b97c19f289e05de2c09a6ad3bff` の4製品から、通常メソッド1,972件を使った。次の2群を先に区別した。集計の単位は宣言で、1件に複数の引数があっても引数の種類は一つと数えた。

| rc.1 での条件 | 件数 | ねらい |
|---|---:|---|
| 未確認の制約が引数、インスタンス、戻り値の3種類 | 303 | 個々の制約を減らすと、最後まで検査できる計算が増えるか |
| メソッド自体が型引数を取る | 482 | この集団の特徴は3種類の制約だけで説明できるか |

両群に重なる宣言は0件だった。例えば `CatalogPlan<TSource>.WithEvaluator` はジェネリック型の通常メソッドで、メソッド自体に型引数はない。303件のうち36件が CatalogPlan.cs に集中していたが、`WithEvaluator` は関数を保存し、同じ型の `InspectStructure` は保存された関数を実行する。現在検査している呼び出しの引数だけでは、どの関数が実行されるかを判断できない。直ちに実行されるラムダの条件を広げるだけでは扱えない。

## 対象の一部を最後まで調べる

- StructuralView の `MountedElements.BindComparison` と `StructureNode.Group.OriginalMembers.BindComparison` は、比較手段がないときに常に null を返す。どちらも引数のパスやコールバック、インスタンスの状態を読まない。読み取った値が外へ出ないことをメソッド本体で確認する。元の引数や戻り値の型一般に不変性を仮定する必要はない。
- 同じ製品の `StructureChange.KindOf` は、与えられた変更の種類だけを調べて列挙値を返す。データを読み取る必要がない。未知の種類を受け取ると例外を投げるため、例外の可能性を残す。

[単独変更の実測](isolated.txt) では、303件のうち上記2件が診断なしになった。残る301件は未確認。種類を調べる1件は303件の外で、PURE003 から PURE002 へ変わった。482件の群に変化はない。それ以外の機能拡張を含むパッケージの検証数と足し合わせない。

## 安全性の条件

- 通常メソッドの戻り値が明示的に null 許容のクラスまたはインターフェイスで、唯一の処理が null リテラルをその型へ暗黙変換して返すことを要求する。特殊な変換、別の値を返し得る分岐、参照渡し、32個を超える引数はこの証明に含めない。文字列の判定は従来の規則を使う。呼び出し側の引数の評価、仮想呼び出し、型初期化と同期の検査は維持した。戻り値の逆参照で例外の可能性があれば警告する。
- switch 式での型判定は、引数を直接調べる場合だけを追加した。同じコンパイルの sealed クラスの型パターンと破棄パターンを扱う。ガードと各分岐の式は通常どおり検査する。プロパティ、分解、インターフェイス判定、パターン変数を使う場合には、この許可を与えない。
- `UseObligations` の31件で確認した。変更前は先頭の不使用引数の例で PURE003。変更後は引数式の時計、プロパティの時計、ガード内の時計などが PURE001。直接の逆参照と例外を投げる switch などは PURE002。型の検査で先に止まる場合は、書き込みが存在しても PURE003 だけとなり得る。PURE003 から副作用の有無を判断できない。

## 再現

[比較スクリプト](compare.py) はソースハッシュ、処理系とメソッド集合の一致を検査する。最初の JSON で二つの集団を固定し、両版の主診断を数える。単独変更では rc.1 から `Blockers.cs`、`Flow.cs`、`InputUses.cs`、`Inspection.cs` 内の null 処理2か所、`NullFallback.cs` だけを置き換えた。SDK 11.0.101 の Field でローカルの解析器 DLL を読み込んだ。比較用の圧縮ファイルは実験専用で、配布パッケージとして使わない。

```sh
dotnet run --project tests/Contracts -c Release -f net10.0
dotnet build tests/Field -c Release
runner=tests/Field/bin/Release/net11.0/Field.dll
dotnet "$runner" --census "$before" --package "$rc1"
dotnet "$runner" --census "$after" --package "$candidate"
python3 -B "$experiment/uses/compare.py" "$before" "$after"
```

同じチェックアウトの products/Purity で実行する。before と after は新しい JSON ファイルのパス、rc1 と candidate は信頼できるローカルのパッケージ、experiment は今回の実験記録のルート。統合版で追試するとほかの変更による差も含まれる。

## 統合した結果

[固定入力での比較](combined.txt) と [別の main での比較](current-main.txt) のいずれでも、未確認を抜けたのは同じ3件。2つの BindComparison は入力を使わず null を返す処理だけである。実データを比較する処理まで検査できたと解釈しない。残る KindOf は例外を送出し得るので PURE002 のままリスクとして読む。
