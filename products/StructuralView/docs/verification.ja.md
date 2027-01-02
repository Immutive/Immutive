# 検証手順

[English](verification.md) ・ [ガイド一覧](README.ja.md)

パッケージを使って動作を試すだけなら、[新しいアプリを作る手順](package-usage.ja.md)から始められます。以下はソースから検証する場合の手順です。リポジトリを Git で取得し、[通常の検証](#通常の検証)を実行してください。

| 目的 | 手順と確認点 |
|---|---|
| パッケージを試す | ローカルフィードから[注文の実行例](package-usage.ja.md)を動かし、明細 7 の単価の変更を確認する |
| CI の結果を再現する | コミット、OS、ランタイムを合わせ、両方の対象で[通常の検証](#通常の検証)を実行する |
| 配布候補を評価する | [配布物](distribution.ja.md)と[追加の検証結果](assurance.ja.md)を調べ、利用環境でも発行したアプリを試す |

## 利用場面の照合

`python3 eng/verify.py` は[利用場面](use-cases.ja.md)と、テストで実際に通過した番号・ソースファイルをプロジェクトと対象フレームワークごとに照合します。番号の抜け・重複、存在しない例、テストの呼び出し忘れがあると失敗します。別アセンブリの例はパッケージの作成後に検査します。

新しい利用場面は末尾に番号を追加し、入力・操作・期待値を検証した場所で `UseCase.Verified(番号)` を呼びます。対応表のリンクはそのファイルに向けます。[verify_cases.py](../eng/verify_cases.py) の `MIN_CASES` を新しい件数まで引き上げます。[公開型と利用場面](public-types.ja.md)にも番号を追加します。今回のパッケージから取得したすべての公開型について、型の登録が一度ずつあり、各番号に実行例があることを確認します。分岐の網羅性や期待値の妥当性、新たな要望の未登録は自動で判定できないため、[変更時の確認事項](../AGENTS.md)に沿ってレビューします。

公開 API を変更したら、同じ PR で利用者が書くコードと期待結果を[公式サイト](../website/README.ja.md)の該当箇所に反映します。`python eng/dev.py check website` で、日英の API、配布用サンプル、版切替を検査します。例えば[値リストと親子の編集](../website/sample/Lists.cs)では、ダウンロードしたプロジェクトの `--lists` の結果を 6 行すべて照合します。編集 UI は[環境別の検査](../eng/README.ja.md)で確認します。

旧 Playground は回帰検査用です。CI は実行時ライブラリの公開宣言と掲載する C# を突き合わせ、呼び出し箇所と実行行を照合します。全 99 入力の結果を承認済みの期待結果と比較し、ブラウザーで日英の全例を 2 入力ずつ操作します。[更新手順](../site/README.ja.md)に従って差分を確認し、[番号付きの例](../site/Scenarios/Samples.cs)と[実務例](workflows.ja.md)を[公開 API ガイド](public-types.ja.md)に対応させます。間接的な利用は[ビルド後の参照元](../eng/ApiUsage/README.ja.md)も調べます。実際の目的に沿った例か、使いやすいかはレビューで確認します。

## 実行する環境と件数

検証ログには実行後に件数と対象を出します。通常の検証は Windows と Linux で .NET 10・11 の安定版 SDK を使って実行します。パッケージの対象は `net10.0`、例は C# 14 です。Native AOT では Linux x64 で生成と手書き定義を検査します。Reflection、ほかの OS や CPU に対する Native AOT の動作はこの検証の対象外です。

| 検査 | .NET 10 | .NET 11 |
|---|---|---|
| 通常のテスト用コンソール | 14 本 | 14 本 |
| ガイドのプログラム全文を別アプリで検査 | 18 本 | 18 本 |
| パッケージの公開型を照合するアプリ | 1 本 | 1 本 |
| 別アセンブリの翻訳を使うアプリ | 1 本 | 1 本 |
| パッケージを使う注文・ツリー・合成例 | 3 本 | 3 本 |
| 空の作業場所への導入 | SDK 10 で 2 手順 | SDK 11 で 2 手順 |

通常のビルドには SDK 11 を使います。同じ `net10.0` のライブラリを二つのランタイムから使えることを検証します。[対象一覧](../eng/verify_matrix.py)をテストのプロジェクト宣言と照合し、実行する DLL の `runtimeconfig.json` も検査します。指定した版のパッチ更新だけを許可し、別のメジャー版への切り替えを防ぎます。パッケージ利用側の追加検査では SDK 10 で生成器を実行できることを調べます。

ガイドは英語版（`.md`）を標準とし、日本語版（`.ja.md`）を同じ場所に置きます。冒頭に言語を切り替えるリンクを付けます。リポジトリの中では読んでいるブランチやタグから離れずに済むように、相対リンクを使います。図も同様に `.svg` と `.ja.svg` に分けます。[パッケージの README](distribution.ja.md#パッケージからガイドを開く) には絶対 URL を使います。

[文書の検査](../eng/verify_docs.py)では、Markdown の相対リンクと見出しへのリンクを確認し、日本語版と英語版の README から、言語を切り替えずに `docs` の各ページにたどり着けるか調べます。リンクの検査は外部 URL とコードブロック内の記述を除きます。対訳の有無、相互リンク、参照するガイドとサンプル、実行するコマンドとコードの一致も確認します。訳文が同じ意味を伝えているかは別途レビューしてください。

GitHub Pages とオフラインの両方で、[概要とインストール](overview.ja.md)を注文例の原稿として使います。インストールコマンドはリポジトリの README、コードと出力は [OrderReview](../examples/OrderReview/Program.cs)、数値書式は [OrderExample](../tests/OrderExample/Program.cs) と照合します。

さらに、[型別の規則と独自状態](type-rules.ja.md)、[一括計算](bulk-pricing.ja.md)、[固定 ID](stable-ids.ja.md)、[選択の保存部品](selection-parts.ja.md)、[生成コード](generated-shapes.ja.md)、[商品コードの条件](filters.ja.md)、[表示と翻訳](display-defaults.ja.md)、[表の出力](rendering.ja.md)、[配列から金額を選ぶ例](sequences.ja.md) の `Program.cs` をガイドから取り出し、作成したパッケージだけを参照する別々のプロジェクトで実行して出力を照合します。日本語版と英語版のコードと期待する出力の一致を確認し、共通のプログラムを各ランタイムで 1 回ずつ検証します。
[編集用のデータをコピーする例](overview.ja.md#編集中のデータを比較用にコピーする)と[実行時に列を選ぶ例](selection.ja.md#項目を画面で選ぶ)もそれぞれ単独で実行します。

[配送モデル](../eng/package-resources/ShippingModels/Shipping.cs)と翻訳を含む DLL を、[注文アプリ](../eng/package-resources/ResourceClient/Program.cs)から参照します。モデル側のアセンブリにだけ翻訳の既定値があります。日本語ファイルには個口数と通常配送の訳があります。配送方法の見出しと速達の訳は不足として検出し、表示するときは既定言語を使います。生成と Reflection の両方で、日本語から英語に切り替え、日本語に戻した結果を調べます。

[順序と表示の形式検証、カバレッジ、変異テスト](quality.ja.md)と[追加の品質検査](assurance.ja.md)はそれぞれ検査する範囲と手順を記載しています。

## 通常の検証

設計を変更するときは、[概念設計](design.ja.md) から対応する例とテストをたどります。採用した設計と理由を実装・テストと同じ PR で更新し、リンク先の例が説明どおりに動くことを確認してください。

[global.json](../global.json) で指定した .NET 11 SDK と安定版の .NET 10 SDK、Python 3.9 以降を使います。リポジトリのルートで実行します。Windows で Python のコマンドが `python` の場合は、以下の `python3` を `python` に置き換えます。

```sh
python3 eng/verify.py
dotnet run --project benchmarks/StructuralView.Benchmarks -c Release -- --verify
```

最初のコマンドは警告をエラーとしてビルドし、各テスト用コンソールを起動します。生成コード、Reflection、実行時定義の値・経路・比較・書式を照合します。パッケージを一時ディレクトリで作り、ソースを参照できない利用側から [注文の例](../examples/OrderReview/Program.cs) を実行します。Markdown と HTML の出力をファイル単位で照合します。[Reflection の例](tree.ja.md) もパッケージから実行し、自作のツリー表示を生成版と照合します。

`artifacts/guides/` の HTML ファイルを開くと、各プログラムと検証済みの実行結果を並べて読めます。ランタイムごとに 1 ファイルあります。GitHub Actions では、成功した [Verify の実行結果](https://github.com/Immutive/StructuralView/actions/workflows/verify.yml)から `usage` をダウンロードできます。

[選択・比較・表示の組み合わせ](combination-tests.ja.md) では、小さな注文を全列挙し、独立して計算した期待値を実際の結果と照合します。

[取得済みのツリーのテスト](../tests/ChangeReuse/ReuseBoundaries.cs) では一つの注文を別の二つの注文と並行して比較します。取得済みの値と条件判定の失敗を共有し、比較を終えた相手のキーを保持しないことを確認します。[注文の例](../examples/OrderReview/Program.cs) では単価が 100 から 50 に下がる明細を、[在庫の例](../examples/OrderReview/Stock.cs) では辞書と集合のキーの大文字と小文字を変え、再比較と検索の結果を検査します。

現行版の[公開 API と説明](../website/reference/README.ja.md)、[生成コードと診断](../tests/StructuralView.GeneratorTests/Program.cs)、[保存した選択と照合規則](../tests/SelectionContracts/Program.cs)を検査します。v0 では旧パッケージとの互換性は検査しません。[アプリを更新するときの確認事項](compatibility.ja.md)

[新規アプリの手順](package-usage.ja.md) と [モデルとアプリを分ける手順](../skills/structuralview/SKILL.ja.md) は、SDK 10 と 11 でそれぞれ新しいディレクトリと空のキャッシュから実行します。復元したファイル、表示例、同梱 README の参照先は [導入の検査](../eng/verify_usage.py) で照合します。

さらに、インストール済みの安定版 .NET 10 SDK のうち最も新しいものを選び、言語バージョンを指定せずにモデルと利用側を別のアセンブリでビルドします。利用側で `Order.StructureSchema` と `Order.StructureFields` を使って明細 7 の単価を確認します。DLL のファイルバージョンはパッケージの数値部分に、アセンブリのバージョンはメジャー番号に連動することも検査します。[動的な項目の追加と属性なしの例](views.ja.md) は .NET 10 と 11 の両方で検証します。

二つ目のコマンドでは [性能とメモリ](../benchmarks/README.ja.md) を調べます。時間計測は並行ビルドが終わってから実行してください。

[行の検証テスト](../tests/EditingContracts/DeclaredValidation.cs)は `dotnet run -c Release -f net10.0 --project tests/EditingContracts` で実行します。`UnconstrainedRows` は貼り付け、プレビュー、保存時にどの行の数量を読んだかを記録します。インスタンスの検証が必要な未変更行があれば、違反時に保存を止め、訂正先を示し、修正後に保存できることも確認します。`OriginalRows` はファクトリが行 7 を置き換えたときの訂正先と、保存先を呼ぶ前の拒否を検査します。処理時間に合否基準は設けていません。

[表の抽出の計測](../tests/EditingContracts/RowViewContracts.cs)は `dotnet run -c Release -f net10.0 --project tests/EditingContracts -- --measure-grid` で実行します。50 件と 1 万件で単価を絞り込み、単価と数量で並べ、数量別にまとめます。型付きの固定条件とヘッダー操作で行キー・順序・件数を含む見出しの一致を確認してから、1 回あたりの時間と割り当てを比較します。行の抽出後、全件の単価と数量をセルにバインドして表示用の文字列にする処理も別に計測します。UI の描画とクリップボードは計測に含みません。

Windows で [1 セル変更の影響](../examples/DesktopPlayground/MeasureGridChange.cs)を調べるには、製品のルートで `python eng/verify_desktop.py --measure-grid` を実行します。通常の `--check` では 50 件で選択と診断を検査します。追加の計測は .NET 10・11 それぞれで別プロセスを起動し、同じ下書きの 1 万件を WinForms と WPF で表示します。

単価が 5000 を超える荷物を単価の降順に並べ、ID 10000 を選択します。数量を 2 にすると先頭のまま合計が 20000 に変わります。単価を 9998.5 にすると先頭は 9999、10000、9998 の順になり、選択と数量の診断は ID 10000 に残ります。単価を 5000 にすると 4999 件になり、元の選択はコピーできず、`TryReveal` も別の行に移動しません。保存順は変わりません。

通常の `--check` では、荷物 7 の数量を変えると荷物 8 の単価に診断が付き、編集とコピーができなくなる例も検査します。WinForms は全行の条件を再評価した上で、表示に変化のない荷物 9 の単価には値を書き戻しません。取り消すと荷物 8 の権限が戻り、診断が消えます。アプリが直接上書きしたセルは次の `Refresh` で下書きに合わせます。

同じ検査で荷物 10 と 11 を追加し、単価で抽出して降順に並べます。荷物 10 に高い単価を貼り付けると 11 より前に移り、変更時も取り消し時も選択は 10 を追います。表の取得は更新ごとに 1 回で、そのときに抽出した行を使います。他の行の権限と診断も毎回確認します。子表では、親を移動した後も選択した項目だけを元に戻せることと、権限を失うと戻せないことを確認します。

- `visits` は `Set` の呼び出し中、列の条件を適用する前に各表のホスト条件が呼ばれた回数です。この条件は全行を許可します。セルの読み取り回数や描画回数は含めません。`Set` は同期更新の総時間と UI スレッドの割り当てバイト数です。`Changed` が 1 回だけ発生することを確認し、括弧内には WinForms、WPF の順に各表の通知処理を挟む購読者間の時間を示します。最初の表には共通の検証時間が含まれ得ます。
- 更新後に WinForms の `Refresh` とその間のデータセルの `CellPainting` 回数、WPF の `UpdateLayout`、その後ディスパッチャーが `ApplicationIdle` の処理に到達するまでの時間を順に記録します。合成や実画面への表示時間は測れません。
- `Project` は順位変更後の同じ下書きで、条件なし、並べ替えのみ、絞り込みのみ、両方を表から独立して各 1 回予備実行し、次の 1 回を計測します。全件のキーと順序を照合します。各条件は処理全体の時間で、`Set` の内訳には使えません。

`--check` の[下書きの共有検査](../examples/DesktopPlayground/CheckGridSequence.cs)では、同じ行を異なる順序で表示します。一括操作の失敗、外部条件による制限、抽出外の行を含む保存でも、操作ごとに両方の全件結果と照合します。数量を一つ変えると、別の行の表示対象、権限、診断が変わることがあります。各表でホストの条件を全行について再評価します。

同じ `--measure-grid` で続けて 50 件と 1 万件の[反復計測](../examples/DesktopPlayground/GridTimings.cs)を行い、`GRID_TIMING` に続けて JSON を出力します。数量変更、順位移動、抽出外への移動、別の行の権限制限、数量 10 件の一括変更をそれぞれ同じ初期値から始めます。購読順と操作順は 1 周ごとに反転します。予備 2 周を除く 9 周の p95 は順位を切り上げると最大値になります。ランタイム・件数・操作ごとに中央値と範囲を併記します。

ディスパッチャーがアイドルになるまでの時間は、各 `update` の `syncMs`、`refreshMs`、`layoutMs`、`idleMs` を足してから集計します。手動の検証コールバックは通知時間に含みます。`project` は独立した再実行です。割当量の対象は UI スレッドです。`init` の強制 GC 後のマネージドヒープ使用量の差にはフレームワークのキャッシュが入り得ます。ネイティブメモリは含みません。

ブラウザーの応答は製品ルートで `python site/build.py --components` を実行し、[手動計測](../site/measure_grid.py)を `python site/measure_grid.py --rounds 9` で開始します。比較元には別途生成したディレクトリを `--pages artifacts/pages-before` で指定します。Chromium で荷物 1 万件を 50 件ずつ表示し、ページ移動、並べ替え、抽出、リセット後の表示中の 50 件の単価、方向、ページ数を照合します。予備 2 周を除き、クリックまたは変更イベントから DOM の更新と 2 回目の描画コールバックまでをミリ秒で記録します。実機の画面表示や読み上げの遅延は測れません。

[表の操作の検証](https://github.com/Immutive/Immutive/issues/11)で、変更前 A（`76a8e8d`）と値選択対応後 B を A、B、B、A の順に計測しました。Linux x64、Xeon Platinum 8573C の仮想 CPU 2 個、SDK 11.0.101、.NET 10 Release WASM、ヘッドレス Chromium 156.0.8078.79、英語、1366 × 900。各回は新しいブラウザーで 9 周し、操作ごとに計 18 回の DOM 更新と描画コールバックまでの中央値を「DOM / 描画（描画の最小–最大）」で示します。

| 操作 | 変更前 (ms) | 変更後 (ms) |
| --- | ---: | ---: |
| 次ページ | 42.0 / 55.6 (46.5–91.1) | 23.5 / 37.4 (34.1–58.7) |
| 前ページ | 37.0 / 51.1 (47.3–78.1) | 22.7 / 37.6 (32.6–61.4) |
| 単価昇順 | 105.2 / 110.0 (104.2–137.6) | 100.9 / 106.3 (97.4–127.2) |
| 単価降順 | 125.8 / 141.6 (131.7–177.0) | 120.6 / 135.9 (125.7–155.4) |
| 降順で次ページ | 125.0 / 144.6 (136.2–172.2) | 120.0 / 140.9 (128.5–164.6) |
| 単価 >=9901 | 78.5 / 87.7 (75.4–97.9) | 78.9 / 86.2 (77.0–98.8) |
| リセット | 41.8 / 58.8 (50.5–79.9) | 26.1 / 41.3 (35.4–61.7) |

この比較時点では、単純な表を格納順で表示する場合に限り、全件の表示順を作り直さずに済みます。キーの検査は全件に必要です。並べ替えや抽出には引き続き全件の評価が必要で、共有マシンでのばらつきもあるため、これらの操作全般の高速化は主張しません。計測後に候補表示中の文言を変更しました。測定に候補メニューを開く操作と Windows の描画は含みません。

**[並べ替え後のページ移動](https://github.com/Immutive/Immutive/issues/80)** では、見えている範囲の順位だけを求めると、描画までの中央値が 141.2 ms から 85.6 ms に短縮されました。上記と同じ手順・環境で CPU 枠は 4、A は `e7cc163`、B は今回の変更です。2 回の予備操作後に各 9 周、A・B・B・A の計 18 回ずつで、50 件すべての単価を照合しました。表の値は DOM ／ 描画の中央値（描画の最小–最大）です。

| 操作 | 変更前 (ms) | 変更後 (ms) |
| --- | ---: | ---: |
| 未ソートで次ページ | 25.8 / 41.5 (35.3–84.4) | 24.9 / 39.2 (34.1–50.5) |
| 単価昇順 | 102.0 / 108.2 (96.1–132.6) | 68.5 / 72.5 (66.9–117.5) |
| 単価降順 | 119.7 / 135.2 (127.9–153.4) | 72.4 / 88.1 (81.4–118.6) |
| 降順で次ページ | 120.9 / 141.2 (126.8–178.2) | 72.1 / 85.6 (80.2–99.3) |
| 単価 >=9901 | 71.7 / 78.8 (71.4–123.3) | 75.7 / 84.7 (72.8–128.4) |

別ビルドで各 9 回、`ViewRows` のキー検査と `ColumnReader` の値取得を数え、`Stopwatch` と `GC.GetAllocatedBytesForCurrentThread()` で描画ツリー構築を計測しました。いずれも全キーの検査とツリー構築は各 1 回。未ソートの次ページはソート値の取得 0 件、並べ替えと降順の次ページはそれぞれ 1 万件です。降順の次ページで、行の取得から列値を揃えるまで 49.5 → 49.9 ms、これを含む `Project()` は 106.6 → 61.3 ms、さらにツリー構築を含めると 111.0 → 66.7 ms、7,321,264 → 6,627,368 B でした。これらは中央値で、ブラウザー側の割当や保持量を含みません。

編集や権限変更を見落とさないよう、[順序の計算](../src/StructuralView.Editing/EditRowQuery.cs)は表示のたびにやり直します。全件の順位表を省くのは未編集の単純な表の列ソートに限定します。絞り込み、グループ、閲覧・コピー制限、変更確認、エラーの表示位置を探す場合などは従来の全体処理を使います。抽出は今回わずかに遅く、改善を確認できませんでした。異なる入力分布や端末の結果は別途検証してください。

Windows で `dotnet run --project examples/DesktopPlayground -c Release -- --check` を実行すると、[支援技術向けの情報](../examples/DesktopPlayground/AutomationClient.cs)、[文字拡大とフォーカス](../examples/DesktopPlayground/VisualAccess.cs)、[列移動後の貼り付け](../examples/DesktopPlayground/OrderTransfer.cs)を検査します。通常はメモリ内で 2 行分の文字列を渡します。使い捨ての Windows ランナーでだけ `--clipboard` を追加します。このオプションは OS のクリップボードを上書きします。

項目名、値、エラーの解除は Windows UI Automation の利用側から読み取ります。Web では [Chromium のアクセシビリティツリー](../site/smoke.py)で、列名に開いたメニューや未確定の検索文字列が混ざらないことを確認します。

使い捨ての GitHub ホスト型 Windows ランナーでは、[専用の検査](../eng/WindowsInput/check.ps1)が発行先の DLL を読み込みます。Windows Playground と未公開のパッケージを使うアプリの両方が対象です。

- 1 万件から表示した 50 件の Price 見出しを WinForms、WPF の順に操作します。Windows の合成タッチと UI Automation の `Invoke` を別々に試し、両方の表で先頭の ID が 10000 → 9951 → 10000 と変わること、方向・優先順位・通知回数が一致し、下書きが変わらないことを確認します。
- Windows のコントラストテーマを有効にして別プロセスを起動し、誤入力と訂正、配色、診断、フォーカス、文字を 150% にしたときの表示とタップを検査します。終了時に設定を戻します。この処理は配布アプリの `--check` には含めません。

Windows 実機で 144 DPI を確認するときは `--check` を付けずに Playground を起動します。タイトルで **144 DPI** と **150%** を確認し、Price に `1e-` を入力します。Tab で離れ、Shift+Tab で戻り、項目名、エラー、フォーカス、ナレーターの発話を確認します。同じ画面で **10,000 parcels** を開き、Price を降順にしてから Shift を押しながら Quantity をクリックします。両方の表で第1キーが Price、第2キーが Quantity になっていることを確認します。**Text 150%**、コントラストテーマ、狭い列でも試します。各セルで Alt＋↓ を押してメニューと見出しを照合し、表示倍率と文字の欠け、発話内容を分けて記録します。

OS の実測 DPI と文字拡大率は別に記録します。96 DPI での文字拡大では 144 DPI の表示を確認できません。人が聞く発話、物理タッチの操作感、Excel 自体の動作も自動検査の範囲外です。

### 未公開の候補で 3 UI のグリッドを確認する

[グリッドの受入範囲](design.ja.md#抽出した表を編集する)を確認するには、現在のコミットから作成した StructuralView 6 個と [Invariants の依存下限](../eng/products.json) 1 個の nupkg だけを `artifacts/grid-v1/feed` に置きます。Windows で製品のルートから実行します。最初のコマンドで例の出力を用意し、[次のコマンド](../site/check_grid_candidate.py)で候補のコミット、版、SHA-256 を記録します。各アプリは空のキャッシュに復元します。公開済みの下限パッケージとの組み合わせは別の検査です。

```sh
python site/build.py --components
python site/check_grid_candidate.py artifacts/grid-v1/feed 1.3.0
```

- [Windows の検査](../eng/verify_desktop.py)では .NET 10・11 で実行する前に、WinForms・WPF と依存先の計 6 DLL を各パッケージの内容と照合します。Invariants には専用の引数 `invariants_version` で下限版を指定します。
- Blazor では [Playground](../site/Playground/Playground.csproj)、Playground.Core、Scenarios、EditingDomain の検査用コピーで製品への参照を候補版のパッケージ参照に替えます。生成器はパッケージに含まれます。`project.assets.json` で製品 5 件の種別がすべて `package` であること、版、復元したファイルの SHA-256、CSS・JavaScript を照合します。その出力で [Chromium の検査](../site/smoke.py)の `--components` と同じ操作を実行します。

3 UI とも、同じ数量の注文を市区で並べ替え、市区の昇順で注文 8 を Osaka から Zurich に変更すると、表示順は 8、9、7 から 9、7、8 に変わり、保存順は 7、8、9 のままです。候補版の結果と未確認事項を [#11](https://github.com/Immutive/Immutive/issues/11) から [編集の統合受入](https://github.com/Immutive/Immutive/issues/9) に戻します。

## 項目の追加と評価を計測する

[追加先ごとの計測](../tests/ExtensionScopes/Measurements.cs) を個別に実行できます。生成した型と手書き定義を使う通常のテストは、引数を付けずに実行します。

```sh
dotnet run --project tests/ExtensionScopes -c Release -f net10.0 -- --measure
dotnet run --project tests/ExtensionScopes -c Release -f net11.0 -- --measure
```

住所の全配置、共有した定義、配送先だけへの追加と、部品ツリーの孫 256 件のうち 1 件または全件を読む場合を区別します。`extend` は定義の追加、`cold` は追加から選択・初回取得まで、`read` は選択済みの定義の再利用、`changes` は変更の件数、`delta` は変更前後の金額の差の合計です。各操作について先に計算結果、値とキーの取得回数を検査し、ウォームアップ後 13 回の中央値を表示します。時間と割り当て量は同じ実行環境で比較してください。

## 他のライブラリとの比較

明細 ID による照合と計算結果の比較は、[専用の手動測定](../benchmarks/Competitors/README.ja.md)で確認します。通常 CI とは独立しています。[測定記録](../benchmarks/README.ja.md#他の実装との比較)から測定したソースと結果の両方を確認できます。

## Native AOT

Linux x64 では C/C++ リンカーと zlib 開発用パッケージを用意し、次を実行します。

```sh
python3 eng/verify.py --aot
```

[編集と検証の例](../tests/StructuralView.AotSmoke/EditLimits.cs)はプロジェクト参照で実行します。重複値の編集、未変更行の範囲違反、2 項目を使う非公開規則の警告、Undo・Redo、警告を確認してからの保存を検査します。表示名プロバイダーも名前で呼び出します。この検査で単独の `Validate`、任意の検証属性、デスクトップ UI の Native AOT 対応は判定できません。

生成コードと実行時に明示した定義を使うアプリ、ローカルパッケージだけを参照する注文例と別の DLL の翻訳を使うアプリを .NET 10 と 11 の両方でそれぞれネイティブ実行します。[在庫の例](../examples/OrderReview/Stock.cs)では、生成と手書きの間で選択を保存・復元し、販売価格と出荷対象の表記の 2 件だけが変更になることを検証します。Reflection を利用する経路は動的コード生成とメンバー情報を必要とするため、通常の .NET の [OrderTree](../examples/OrderTree/Program.cs) で同じ結果を確認します。

### 別のプロジェクトが持つ翻訳を組み込む

.NET SDK 11.0.101 で `ProjectReference` の参照先に翻訳を置いたところ、公開先に `ja/ShippingModels.resources.dll` があっても Native AOT のアプリでは既定言語で表示されました。ネイティブコンパイラの入力に日本語のリソースが含まれていませんでした。

[利用側のプロジェクト](../eng/package-resources/ResourceClient/ResourceClient.csproj)の `IncludeShippingTranslations` は、.NET 11 の Native AOT 発行時だけ、その DLL の `AssetType` を `resources` に指定します。別のアプリで同じ現象が起きたときは、参照先のアセンブリ名に合わせてください。ライブラリからアプリのビルド設定を変更することはありません。[実行検査](../eng/package-resources/ResourceClient/Program.cs)では、日本語で不足するキー、親言語の利用、既定言語での補完、英語との切り替えを確認します。

## GitHub Release に添付するパッケージ

[製品別の公開手順](https://github.com/Immutive/Immutive/blob/main/docs/release-route.md)に従います。StructuralView は同じ版の6パッケージが対象です。Invariants は別のタグと Release で配布します。公開の承認後に Product tag release を実行すると、CI が配布物を検査し、添付と照合、公開後の再取得を行います。

入手したパッケージは、[取得元に応じてハッシュ値や署名を確認](distribution.ja.md#入手したファイルを確かめる)します。
