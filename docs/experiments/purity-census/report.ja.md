# Purity 1.0.0-beta.4 で検証できた計算と負担

[担当 #409](https://github.com/Immutive/Immutive/issues/409) ・ [実装 #418](https://github.com/Immutive/Immutive/pull/418) ・ [計測版の製品検査](https://github.com/Immutive/Immutive/actions/runs/52627067440) ・ [統合前の製品検査](https://github.com/Immutive/Immutive/actions/runs/52631368742) ・ [検査対象と再現手順](https://github.com/Immutive/Immutive/blob/aa67eade4874daa3b3b8b9128e197a987f5bb44918c5bc0eb61cdce0ef73850f/products/Purity/tests/Field/README.md)

## どこから導入するか

入力値の範囲や識別子を確かめる、小さな検証関数から始められます。例外を許す場合、PURE002 を情報として残したまま、外部の状態や副作用を PURE001 で見つけられます。

例えば、例外に実値を含める次の検証で、条件とすべての引数式を調べます。

```csharp
using System;
using Immutive.Purity;

public static class Shipping
{
    [Pure]
    public static void CheckQuantity(int quantity)
    {
        if (quantity < 0)
            throw new ArgumentOutOfRangeException(nameof(quantity), quantity, null);
    }
}
```

- この例では負数を渡したときに例外が出る可能性があるため、投げる位置に PURE002 が出ます。第2引数を `Environment.TickCount` に変えると、時計の参照に PURE001 が出ます。パッケージ試験では例外型、引数名、負の実値と、インライン化を無効にした呼び出しフレームを確認しました。
- PURE003 に引数名が出たら、外部のデータを取り出す操作と、値だけを使う判断を分けられるか見直してください。例えば ValueCollections の `Guard.NotGreaterThan` には数値だけを渡せます。呼び出し元のコレクション列挙や独自比較の実装まで検証できたとは言えません。
- StructuralView の `StructureFieldContract` を元のソースから抽出しました。`WithComparison` は呼び出し対象の不変性を確認できず PURE003 になります。この sealed record に `[Immutive.Immutability.Immutable]` を付けると、格納状態、コンストラクターと空白の検査をたどり PURE002 になります。コンストラクターに時計を入れると PURE001、取り除くと PURE002、属性を外すと PURE003 に戻ります。Immutability の生成器による宣言を使い、Purity の判定だけを検査しました。対象の4製品には変更を加えず、この試験を検証数に足していません。

## 同じ入力に対する比較

4製品の通常メソッド1,966件にアセンブリ単位の PureByDefault を適用しました。各プロジェクトで本体のある手書きの通常メソッドを数え、共有ファイルはコンパイルごとに含めます。コンストラクター、getter、生成した宣言などはこの表の対象外です。

| 4製品の判定 | beta.3 | beta.4 |
|---|---:|---:|
| 診断なし | 3 | 4 |
| 例外の可能性だけが残る PURE002 | 7 | 12 |
| 副作用の検出 PURE001 | 0 | 0 |
| 未確認 PURE003 | 1,956 | 1,950 |

検証できた計算は10件から16件へ増えました。検証済みとは、副作用の観点で診断なし、または PURE002 のみという意味です。仮定による成功は含みません。署名で検査が止まることもあり、PURE001 が0件でも他のメソッドに副作用がないとは言えません。

| 未確認の主な理由 | beta.3 | beta.4 |
|---|---:|---:|
| 署名または呼び出し方法 | 1,487 | 1,479 |
| 型初期化の影響 | 467 | 467 |
| 型同士の二項比較 | 1 | 0 |
| 外部実装を参照できない | 1 | 1 |
| 未対応の throw | 0 | 2 |
| ローカル変数宣言 | 0 | 1 |

1件に主診断を1つ割り当てました。副作用、未確認、例外の順で優先し、同じ優先度では先に見つけた理由を残します。型初期化が先に報告された場合、署名の問題は表に重ねません。beta.3 の署名関連1,487件中1,398件には複数の特徴があり、非スカラー入力は1,172件、インスタンスメソッドは1,064件、void は222件です。特徴の件数は足し合わせられません。

beta.4 の署名関連1,479件は、診断文で入力引数907件、呼び出し対象282件、ジェネリックメソッド256件、仮想・抽象メンバー13件、参照渡し引数11件、戻り値10件に分かれます。別の理由が後に続く可能性があります。

- **新たに検証できた6件**　StructuralView の `StructureFieldContract.Validate`、`StructureDefinitionSnapshot.ValidateText` と ValueCollections の `Guard.NotNegative`、`Guard.NotGreaterThan`、`Guard.NotNull` は PURE002 です。StructuralView の `TypedScalarSequence<T>.IsPureDefaultType` は `typeof` 同士の直接比較で、診断なしです。
- **残る制約が分かった3件**　`CatalogStructure.Text` と `ValueJsonExtensions.Require` は、例外を返すヘルパーと JSON 例外の生成がそれぞれ未確認です。`RenderLabelSet.ValidateCount` には複合書式を扱うローカル変数があります。いずれも void の制約を外した後で別の理由が分かりました。
- **未確認を維持した例**　Invariants と StructuralView で共有する `ResourceText.For` はキャッシュに触れます。ValueCollections の `ValueStack<T>` は空のスタックを静的に作り、ハッシュ計算で比較器を使います。静的初期化や任意の比較器を安全とみなす規則は追加していません。
- **別集計**　従来の選定17件では、両版とも診断なし8件、PURE002 が8件、未確認1件で16/17件（94.1%）。目標95%は未達です。Immutability の `Finding.Identifier` が呼ぶ Roslyn の外部メソッドは実行時の実装を保証できず PURE003 のままです。別プロジェクトの表示処理は、2件ともソース参照で検証でき、DLL 参照では2件とも未確認です。
- **反例**　元の17件へ4種類の副作用を混入した68件は、両版で診断の位置と重大度が一致しました。さらに、上記6件を小さなクラスに抽出し、各本体の先頭に時計、GUID 生成、可変静的フィールド、その読み取り関数を1つずつ入れた24件で PURE001 の位置と重大度を照合しました。復元後は元の結果に戻りました。抽出試験は元の型の初期化や一般的な見逃し率を評価するものではありません。

受注アプリで元のクラス定義に不変性の宣言がないときは、5件とも未確認でした。同じソースに `ImmutableByDefault` を指定すると5件を検証できました。不変性を確認できることが前提です。外部の比較や任意の列挙まで認めていません。

並行して更新された [main の入力](https://github.com/Immutive/Immutive/commit/e9f29cebc9c023f01c190f08971c916d713a6c46663318366764c6cd8de7c819) に両版を再適用しました。読み込んだ4製品のソースで変わったのは ValueCollections の `ValueLookup.cs` です。13件のソース位置が変わり、1,966件のメソッド、判定、診断文、理由、署名の特徴はすべて各版の元の結果と一致しました。上記の表と一覧、ソースへのリンクは最初に固定した入力に基づきます。

## 128か所から同じ処理を呼ぶときの負担

同じ解析の中で再帰と検査完了を1つの表で管理し、制御フローの記録を必要になったときに作ります。不変コレクションは同一の型を繰り返し識別する手間を省き、要素の検査と予算を維持します。呼び出し元をまたいで判定結果を使い回さず、編集後は新しいコンパイルで再検査します。

**検査処理だけの比較**　バインド済みの128か所を6巡し、時計を使う場合と元の式を合わせた24組で、検査スレッドの割り当ては全組で減りました。1組の中央値は3,134,784バイトから2,409,792バイトへ23.1%減です。プロセスの CPU 時間の増減率は中央値で−0.2%でした。両版を同一プロセスで交互に実行し、階層型コンパイルを止め、プロセッサ数を1にした限定試験です。文書単位の登録に切り替える案は、一部だけが生成コードの文書で診断数が変わり、範囲指定も保てなかったため見送りました。

**ビルド全体**　Linux、SDK 10.0.405、プロセッサ数4。復元後の初回と、未導入・beta.3・beta.4 の順序を全6通りに入れ替えた再ビルドを分けました。下表は同じ組の増減率の中央値です。別々の中央値を割っても同じ値にならない場合があります。受注例では全条件で Immutability を使います。

| 条件 | beta.4 経過時間の未導入比 | 同じ比の最小～最大 | 経過時間の beta.3 比 | CPU の未導入比 | CPU の beta.3 比 |
|---|---:|---:|---:|---:|---:|
| 8か所 | +9.4% | -12.8% ～ +13.6% | +2.1% | +14.8% | +2.8% |
| 128か所 | +2.3% | -9.1% ～ +11.7% | -4.4% | +8.6% | -4.0% |
| 受注例 | +1.2% | -11.6% ～ +9.9% | +1.3% | +2.1% | +0.1% |

**Roslyn で編集した場合**　各欄は beta.3 → beta.4 の順です。初回は1回の観測です。他は予熱後の6編集の中央値で、1文書の診断と続くコンパイル全体の再診断を分けました。割り当ては全スレッドが対象です。IDE の画面応答時間は含みません。

| 条件 | 初回1文書 ms | 編集後1文書 ms | 同 KiB | 続く全体 ms | 同 KiB |
|---|---:|---:|---:|---:|---:|
| 8か所 | 398.06 → 828.76 | 20.47 → 23.97 | 188.23 → 184.15 | 35.73 → 76.31 | 1146.98 → 1130.09 |
| 128か所 | 385.66 → 398.63 | 16.39 → 19.16 | 255.09 → 252.13 | 395.37 → 383.19 | 13328.39 → 13245.54 |
| 受注例 | 489.90 → 447.72 | 9.60 → 10.58 | 200.10 → 200.27 | 15.70 → 15.66 | 497.89 → 478.58 |

**追試**　8か所の全体再診断が最初の測定で倍以上になったため、[同じ編集試験を版ごとに別プロセスで起動](inspection/edits.py)し、先に起動する版を毎回入れ替えて6組を調べました。1プロセスで時計の挿入と復元を3回繰り返し、6編集の中央値を使います。各欄に6組の中央値を示します。増減率は組ごとに計算しました。[各編集の診断数、時間と割り当て](inspection/edits.json) を参照してください。

| 条件 | 診断対象 | beta.3 ms | beta.4 ms | 経過時間の増減率 | beta.4 が短かった組 | 割り当ての増減率 |
|---|---|---:|---:|---:|---:|---:|
| 8か所 | 1文書 | 11.81 | 12.43 | +5.5% | 2/6 | -0.2% |
| 8か所 | 続く全体 | 36.09 | 32.87 | +2.9% | 3/6 | -1.9% |
| 128か所 | 1文書 | 16.51 | 18.42 | +27.1% | 1/6 | +0.4% |
| 128か所 | 続く全体 | 357.67 | 382.33 | +7.3% | 2/6 | -1.5% |

**判断**　検査単体の割り当てが24組で一貫して減り、128か所のビルドは beta.3 比で経過時間が4.4%、CPU 時間が4.0%短くなりました。未導入比の経過時間の中央値は3条件とも目標の10%以内ですが、個別には10%を超す組があります。8か所と受注例のビルドは beta.3 よりやや長くなりました。

8か所で全体再診断に倍以上かかる現象は追試で再現しませんでした。128か所は1文書の診断で6組中5組、続く全体で4組が遅くなりました。初回の比較と追試で全体の時間の傾向も変わりました。起動や JIT、Roslyn の処理を含むため原因は未確定です。割り当てを減らす変更を採用し、編集応答の改善は [#424](https://github.com/Immutive/Immutive/issues/424) に残しました。引数の絞り込みや不変性の指定で判定を進められる条件は [#421](https://github.com/Immutive/Immutive/issues/421) で扱います。

**テスト**　配布候補の両 DLL を使い .NET 10・11 の各1,196ケースとコード修正7文書を確認しました。.NET 10 の行カバレッジは2,220/2,299行（96.6%）、分岐は5,756/10,199（56.4%）です。Visual Studio Code などでの画面操作時間は今回測定していません。

## 追試

検査対象は `aa67eade4874daa3b3b8b9128e197a987f5bb44918c5bc0eb61cdce0ef73850f`、比較版のソースは `e799c139dc1867e47aa6430a91146f8e2148127100c461c164fc2a17e7977257` です。いずれも配布前の候補です。実コードの元入力は beta.3 の統合時点 `1482646be0735063bb4ad3cc57b802f80978a01f8b0f97e700a4c0092908dbee` です。4製品の解析入力、プロジェクトの定義、業務例と転用例の183ファイルを照合しました。4製品のソースは174ファイルで、リンクをプロジェクトごとに数えると175件になります。

この調査ブランチは製品候補のコミットから分けています。[1,966件の一覧](methods.csv)、[集計と差分](summary.json)、[判定の比較](compare.py)、[ブラウザーで絞り込むための HTML 生成](explorer.py)、[追加の反例](controls/Program.cs)、[その結果](controls/output.txt)、[処理単体の計測](inspection/README.ja.md)、[各組の記録](inspection/results.json)、[ビルドと編集の各測定値](performance.json)、[見送った登録方式](registration/README.ja.md) を参照してください。

Linux で .NET SDK 10.0.405 と 11.0.101、Python 3、dotnet-coverage 18.12.0 を使います。調査ブランチのルートで実行し、比較する2版の信頼できる nupkg の絶対パスを BASE と PKG に設定します。自分で作成する場合は各製品コミットの別の作業ツリーで `products/Purity` に移動し、`dotnet pack src/Immutive.Purity -c Release -o bin/feed` を実行します。品質検査はパッケージと作業ツリーのコミットを照合するため、新版の製品ツリーから実行します。ファイル名、コミット、バージョン、モジュールとソースを照合してください。

```sh
set -eu
repo="$PWD"
experiment="$repo/docs/experiments/purity-census"
run=$(mktemp -d)
git worktree add --detach "$run/original" 1482646be0735063bb4ad3cc57b802f80978a01f8b0f97e700a4c0092908dbee
git worktree add --detach "$run/product" aa67eade4874daa3b3b8b9128e197a987f5bb44918c5bc0eb61cdce0ef73850f
cd "$run/product/products/Purity"
dotnet build tests/Field -c Release
runner="$PWD/tests/Field/bin/Release/net11.0/Field.dll"
(cd "$run/original/products/Purity" && dotnet "$runner" --census "$run/before.json" --package "$BASE")
dotnet "$runner" --census "$run/after.json" --package "$PKG"
python3 -B "$experiment/compare.py" "$run/before.json" "$run/after.json" "$run/diff"
python3 -B "$experiment/explorer.py" "$run/before.json" "$run/after.json" "$run/review.html"
dotnet run --project "$experiment/controls" -c Release -- "$run/original" "$PKG"
python3 -B "$experiment/inspection/run.py" "$BASE" "$PKG" "$run/inspection.json"
python3 -B "$experiment/inspection/edits.py" "$BASE" "$PKG" "$run/edits.json"
DOTNET_PROCESSOR_COUNT=4 python3 -B eng/quality.py --package "$PKG" --baseline "$BASE" --out "$run/quality"
```

`compare.py` は4製品のソース本文、メソッドの位置と署名、Roslyn とランタイムの一致を確認します。本文のハッシュまたはメソッドの位置を変えた反例を拒否することも確認しました。別の入力を検証するときは、新しい母集団と比較条件を明示してください。

一覧は生成した `review.html` を開き、表示範囲を選んでから、製品・主な理由・検索語を指定してください。例えば「beta.4 の未確認」で「入力引数」を選ぶと907件です。オフラインでの絞り込みとページ移動を Chromium で確認しました。ソースのリンクを開くには GitHub への接続が必要です。

並行開発を取り込んだ時点の比較には別の入力を使います。前のコマンドに続けて実行します。最初の比較後に #422 で Invariants の単独ツールが加わり、旧版の集計処理で Compile Remove に Include があると仮定して ArgumentNullException が発生しました。最後のコミットでは集計用の tests/Field の3ファイルだけを変更しました。ライブラリの既定ソースに対して項目を順番に適用し、同じファイルを除外して戻す場合とリンクの維持を検査します。4製品で使う明示的なパスが対象で、条件やワイルドカードを使う例には別途対応が必要です。

```sh
git worktree add --detach "$run/current" e9f29cebc9c023f01c190f08971c916d713a6c46663318366764c6cd8de7c819
(cd "$run/current/products/Purity" && dotnet "$runner" --census "$run/new-before.json" --package "$BASE")
(cd "$run/current/products/Purity" && dotnet "$runner" --census "$run/new-after.json" --package "$PKG")
python3 -B "$experiment/compare.py" "$run/new-before.json" "$run/new-after.json" "$run/new-diff"
cmp "$run/diff/summary.json" "$run/new-diff/summary.json"
diff -u "$run/diff/methods.csv" "$run/new-diff/methods.csv" || test "$?" = 1

git worktree add --detach "$run/final" 83a622b5e32811dd419946a4c1083070833d69e5c6a3bde06e0ab6942a0c840a
git worktree add --detach "$run/libraries" 48cae9486bb3b98a9b49e70c3edf19c62d4489dd16d828bf74b02fbccd90605f
(cd "$run/final/products/Purity" && dotnet build tests/Field -c Release)
fixed="$run/final/products/Purity/tests/Field/bin/Release/net11.0/Field.dll"
(cd "$run/libraries/products/Purity" && dotnet "$fixed" --census "$run/final-before.json" --package "$BASE")
(cd "$run/libraries/products/Purity" && dotnet "$fixed" --census "$run/final-after.json" --package "$PKG")
cmp "$run/new-before.json" "$run/final-before.json"
cmp "$run/new-after.json" "$run/final-after.json"
```
