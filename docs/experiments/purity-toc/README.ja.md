# Purity 1.0.0-rc.2 の判断と制約

[開発 PR #532](https://github.com/Immutive/Immutive/pull/532) で作ったローカルの検証用パッケージを rc.1 と比較した。**正式な RC への昇格は保留する。** 再ビルド増加10%以内は今回の3例で達成。選定例を副作用なしと確認した割合は16/17件（94.1%）のままで、目標95%に届かなかった。公開や main への統合はしていない。

## 利用者の目的から見た制約

役に立つ診断を短時間で出し、開発者が確認すべき箇所を少なくする。制約理論（TOC）に沿って、全体の待ち時間と、最後まで検査できた呼び出し・宣言の数を別々に測った。

| 課題 | 観察した制約 | 対応と判断 |
|---|---|---|
| [#525](https://github.com/Immutive/Immutive/issues/525) ビルド負荷 | 同じ計算の繰り返しを減らしても最初の検査で大きな分岐をコンパイルする | [分岐を分割](cost/README.ja.md)。検査を飛ばさずに、負荷と結果を比較した |
| [#527](https://github.com/Immutive/Immutive/issues/527) ジェネリック関数 | 実行されないラムダでも時計の参照を報告する | [呼び出し条件を推論](generic/README.ja.md)。利用例12件のうち誤検出4件が解消、4製品のジェネリック宣言で改善は0件 |
| [#526](https://github.com/Immutive/Immutive/issues/526) 外部依存 | 参照だけでは実装が確定しない | [ソースでの確認、実装 DLL の個別検査、利用側の仮定を区別](trust/README.ja.md)。通常の検査で確認できなかった1件を残した |
| [#528](https://github.com/Immutive/Immutive/issues/528) 複合条件 | 一つの制約を外しても他の制約が残る | [返す値と実際に使う入力を照合](uses/README.ja.md)。未確認は1,935→1,932件。1,758件に複数の制約が残る |

## ビルドと診断

[実行時間・CPU・RSS](builds.ja.md) / [各組と変動幅](variability.ja.md) / [編集時](editing.ja.md) / [全順序の測定データ](performance.json)

| 入力 | rc.1 の未導入比 | rc.2 の未導入比 | rc.2 の rc.1 比 | rc.2 で増加が10%を超えた組 |
|---|---:|---:|---:|---:|
| 8か所 | +8.42% | +5.46% | −0.45% | 2/6 |
| 128か所 | −0.19% | −12.39% | −2.56% | 1/6 |
| 受注例 | +14.26% | +2.14% | −11.03% | 1/6 |

- 同じ組での比率を求め、全6順序の中央値を計算した。復元後の初回に続き、共有コンパイルを無効にして毎回ビルドし直した。8か所と128か所は rc.1 と比べて短くなったのが各3/6組、受注例は5/6組。特に128か所の未導入比は −22.75%～+25.80% に分散しており、解析器を付けると速くなるとの結論は出せない。前回の rc.1 の未導入比と今回の rc.2 を直接比較しない。
- 最大常駐メモリは全18組で rc.1 より減った。一方、未導入と比べると3例とも増えている。8か所では CPU 時間の未導入比も +10.18%。復元後の初回ビルドは各1回の観測で、8か所が 6.317→7.964秒、受注例が 6.167→6.927秒に延び、128か所は 6.901→6.570秒に短縮した。
- 編集後の文書診断は順に 15.42→14.58、20.47→22.09、13.54→14.40 ms。128か所と受注例は悪化し、両例とも文書と全体のメモリ割り当てが増えた。文書に続く全体診断は 30.15→29.60、391.68→373.91、27.82→22.83 ms。初回の文書診断は128か所で 452.75→491.30 ms に延びた。これらは IDE の画面表示までを測定した値ではない。

## 自動で確認できた範囲

[各群の件数](populations.ja.md) / [メソッド一覧](methods.csv) / [重なる制約](blockers.ja.md) / [変化した行と入力](census-summary.json) / [品質測定](quality.json)

- 対象を事前に決めた17件では、自プロジェクト・コアの16件すべてを確認した。8件は診断なし、8件は副作用を見つけず例外の可能性（PURE002）を報告した。外部への直接呼び出しがある1件は `SyntaxFacts.GetKeywordKind` で PURE003。17件の95%を満たすには17件すべてが必要になる。信頼する実装を指定した結果は加えていない。例外による脱出を許容し、例外が起こらないことや必ず終了することは保証しない。
- 4製品の通常メソッド1,972件では診断なし17→19件、例外の可能性20→21件、未確認1,935→1,932件。固定の3制約を持つ303件で、常に null を返す2件だけが診断なしになった。別の1件は switch 式の検査が進み、明示的な例外送出を検出した。この3件を実際の比較器や、任意の入力型の安全性を確認した件数に読み替えない。
- 型引数を取る宣言は482件中481件が未確認。うち463件に2種類以上の制約がある。最初にジェネリックの形で止まる262件すべてに別の制約がある。[制約が1種類の18件](generic/remaining.txt) でも比較器、辞書の更新、リフレクション、関数の返却を扱う必要がある。引数・インスタンス・戻り値の3種類だけが重なる303件との重複は0件。
- 呼び出し時の条件はコンパイル時の真偽値、書き換えや捕捉のない仮引数、1段までの転送に絞った。確認できない経路は検査する。対象のラムダ本体が実行されないときも、呼び出し前の引数評価・関数本体・初期化を検査する。32引数または探索1,024手順を超えたら条件による除外を見送る。
- 実パッケージで .NET 10 と 11 のそれぞれ1,672件のケースを確認した。属性5種、診断6種と利用コードの互換性、取消後の再試行、並行編集、コード修正、出力と診断位置を確認。選定17件で4種類の副作用を入れた反例68件をすべて検出。これは未知の実装での見逃し率や誤検出率の推計には使えない。分岐カバレッジは61.17%→85.94%だが、[分岐数が大幅に変化](cost/branches.txt) した。

## 次の判断

1. [50プロセスでの切り分け](cost/README.ja.md#結果の読み方) では分割のみで JIT 累積時間が両例とも5組中5組で短くなった。一方で、受注例の変更を戻した後は rc.2 の合計診断時間が5組中4組で延びた。次は受注例で反復する検査の個別回数と、共有コンパイラを使う通常の編集での待ち時間を測定する。現在の再ビルド条件も維持する。
2. 具体的な比較器と列挙処理が分かる検索の呼び出し箇所を先に抽出する。宣言単体で任意の型に対して成立する証明を増やすこと自体を目標にしない。入力を限定して検証に成功した呼び出しと、失敗例で正しく副作用を検出できた数を並べる。
3. 選定17件のうち通常参照で実装が分からない1件は、対象 DLL の差し替えや依存先の変化を検査できる場合に限り個別に扱う。自動検証、明示して信頼した箇所、未確認の3つを利用者が区別できるようにする。既存の95%基準を維持しながら、ソース内の検査と外部実装への依存の内訳を併記する。

## 入力と再現

| 条件 | コミット | nupkg の SHA-256 |
|---|---|---|
| rc.1 | [7b4085b](https://github.com/Immutive/Immutive/commit/7b4085b6d8bf61ef12ad0310bbf4e0bbe24f1b97c19f289e05de2c09a6ad3bff) | `6b17961f153dd11ef1ddffd7b4eaff3ee028dd3b4a4ca7dfc67bc17f89d57821` |
| rc.2 | [26f6875](https://github.com/Immutive/Immutive/commit/26f6875470a52ff474ab5974cfa486cdc37900901156bfbed0a196d65adf8ef2) | `c1cddac003b8635c2a61dd4c03fc1121a6c92b0ce1cd16134d529051fe46e7d0` |

- [前の測定](https://github.com/Immutive/Immutive/blob/7636b635d24837306139e25e5311604380864cd1175784ebb4a252131668b3ca/docs/experiments/purity-rc1/README.ja.md) と同じ4製品のソースハッシュ、通常メソッド1,972件を固定した。負荷は同じ環境で新たに測り直した。受注例の Immutability 1.1.0 は全条件で同じ解析器 DLL を使用した。SHA-256 は `0c007d5bef2d8a497cc202764a881c15a1e34e7a4f56b812980d7219215736c5`。
- PR は [main の 2c6e9dc](https://github.com/Immutive/Immutive/commit/2c6e9dc8a10ea2c8fa9ec0d5280f7ae10c6109d602e3a4fef97666ba32af5b6c) を取り込んだ [279c3b6](https://github.com/Immutive/Immutive/commit/279c3b6f3d8462f82fbdac0202ffc2d2576189675e8f2b9b428eee26c96157f7) で [Windows と Linux](https://github.com/Immutive/Immutive/actions/runs/52814088856)、[開発方針](https://github.com/Immutive/Immutive/actions/runs/52814088958)、[プレビュー](https://github.com/Immutive/Immutive/actions/runs/52814088868) を確認した。取り込み前のプレビューは古い基準コミットに Invariants の公開タグが含まれず失敗した。products/Purity の Git ツリーはパッケージ作成時と CI 実行時で同一（`0e44912dac2f94f324e98fb0a08c9cc24ee051574c6a80f99a7e1d129c098aa1`）。
- 取り込み後の [別入力](alternate.json) は ValueSortedSet.WithPrefix が1件増えた1,973件。未確認は1,936→1,933件。[変化した3件](uses/current-main.txt) は固定した入力と同じ。17件の分類も同じ。追加の [Optimize と StateMachines](extra/README.ja.md) 135件では、診断なし0、副作用7、例外の可能性9、未確認119。主診断の変化はなかった。母集団を足し合わせない。

Linux、.NET SDK 10.0.405 と 11.0.101、Python 3、dotnet-coverage 18.12.0。各版で products/Purity から `dotnet pack src/Immutive.Purity -c Release -o "$feed"` でパッケージを作成する。baseline と candidate は信頼できる rc.1 と rc.2 のローカルパッケージ、fixed は上記の DLL、results は未使用の出力先、experiment はこの実験フォルダーのコピー。すべて絶対パスで指定する。rc.2 パッケージを作成したソースの products/Purity から実行する。

```sh
python3 -B -m unittest discover -s tests/Field
DOTNET_PROCESSOR_COUNT=4 NuGetAudit=false python3 -B eng/quality.py --package "$candidate" --baseline "$baseline" --companion "$fixed" --out "$results"
python3 -B "$experiment/compare_results.py" "$results"
python3 -B "$experiment/populations.py" "$results"
python3 -B "$experiment/blockers.py" "$results"
python3 -B "$experiment/uses/compare.py" "$results/baseline-census.json" "$results/census.json"
python3 -B "$experiment/interactive.py" "$results" "$results/summary.html"
node "$experiment/check_interactive.js" "$results/summary.html" "$results"
```

ほかの main の影響は別ディレクトリで [279c3b6 の products/Purity](https://github.com/Immutive/Immutive/tree/279c3b6f3d8462f82fbdac0202ffc2d2576189675e8f2b9b428eee26c96157f7/products/Purity) へ移り、同じ2ファイルを入力して確認する。other は別の空ディレクトリ。

```sh
dotnet run --project tests/Field -c Release -- --census "$other/census.json" --package "$candidate"
dotnet run --project tests/Field -c Release --no-build -- --census "$other/baseline-census.json" --package "$baseline"
python3 -B "$experiment/alternate.py" "$results" "$other"
```
