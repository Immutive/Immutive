# Blazor でフォームと編集可能な表を生成する

`Immutive.StructuralView.Blazor` は [1 つの下書き](#start)から入力欄、グループ、表を作ります。一方で直した値は[別の配置の画面](#layout)にも反映されます。既存の入力部品を使い続けるなら [Editing に直接つなげます](../editing/#integrate)。

## 数量の誤りで保存が止まることを確認する {#screen}

対話型の Razor コンポーネントで、[荷物の編集セッションと保存処理](#model)を `StructureEditor` に渡します。言語切替はアプリが用意します。

{{code:blazorEditor}}

**Parcels** で荷物 **7** の数量を **2** から **0** に変え、Tab を押します。変更したセルが強調され、エラーから入力欄に移動できます。**保存**は無効になり、原本の数量は **2** のままです。

![荷物 2 件を表示する Blazor の表。行 7 の数量は 0 で範囲エラーが表示され、保存ボタンは無効。]({{base}}assets/blazor.ja.png)

[この版のソース]({{repozip}})を展開し、`global.json` の SDK と .NET 10 ランタイムを用意します。ローカルの静的ファイルを配信するため、ルートで開発モードを指定して起動します。

```sh
dotnet run --project eng/BlazorModes/Host -c Release -- --environment Development --urls http://127.0.0.1:5180
```

`http://127.0.0.1:5180/server` を開き、**Japanese** をオンにして **Parcels** を選びます。同じアプリで `/wasm` と `/auto` も試せます。

## セッションを共有するか、コンポーネントに任せるか {#start}

| 目的 | [`StructureEditor`](../api/blazor-structureeditor-2/) に渡すもの |
|---|---|
| 2 画面の連動、履歴、独自の操作 | `Session="@edit"`。`BeginEdit` で一度だけ作り、再描画後も両方に同じインスタンスを渡す |
| 独立した 1 画面 | `Schema="@Shipment.StructureSchema.Editor()"` と `Value="@original"`。固定した原本からコンポーネントが下書きを作る |

各エディターが `Changed` を購読し、[`Dispose`](../api/blazor-structureeditor-2/#member-dispose) で解除します。保存を許す画面に `OnCommit` を指定します。`Session` と `Schema`・`Value` の組のどちらも指定しないと `InvalidOperationException` になります。

## モデルと Razor のプロジェクトをつなぐ {#model}

- **モデル**　`Immutive.StructuralView.Editing` と Core の生成器を使い、不変モデルのルートに属性を付けます。[Shipment.cs]({{github}}/examples/EditingDomain/Shipment.cs) には配送時間帯とリソースの型もあります。キーで荷物を識別し、範囲属性で数量を制限します。計算した金額は読み取り専用です。
- **画面**　[同じ版](../guide/#packages)の `Immutive.StructuralView.Blazor` を参照します。対象は `net10.0` です。入力と JavaScript 連携には対話型レンダーモードを使います。

{{code:blazorModel}}

[Editor.razor]({{github}}/eng/BlazorModes/Client/Editor.razor) で `EditingDomain`、`Immutive.StructuralView.Blazor`、`System.Globalization` をインポートします。[最初の画面](#screen)で使う次の宣言を `@code` に置きます。

{{code:blazorSession}}

[ホスト]({{github}}/eng/BlazorModes/Host/App.razor)で `@Assets["_content/Immutive.StructuralView.Blazor/editor.css"]` を読み込みます。この例の `Accept` はメモリ上で保存します。

## 入力を訂正して保存する {#save}

| 最初の表での操作 | 結果 |
|---|---|
| **0** を入力して Tab | 1～999 の範囲外。メッセージを選ぶと入力欄に移動。数値に変換できない文字列も訂正用に残り、保存不可 |
| **4** に直して Tab | 金額は **20**。「変更前」は **2**、「変更確認」は 1 件 |
| アプリの **Undo**、**Redo** を順に押す | エラーが戻り、再び解消。アプリが `edit.EnableHistory(8)` で履歴を有効化 |
| **保存** を押す | 確定した数量は **4**。未確定の変更と履歴が消える |

「すべて元に戻す」で変更を破棄し、矢印ボタンで 1 項目だけ戻せます。警告があると「警告を確認して保存」に変わります。エラー、未解決の外部更新、未完了の非同期検証があると保存できません。

[`CommitEdit<T>`](../api/blazor-commitedit-1/) は候補とキャンセルトークンを受け取ります。サーバーで権限、保存済みの版、規則を再確認します。成功したら受け入れた値を返し、下書きを残すなら `null` を返します。

`ArgumentException`、キャンセル、`ExpectedError` が認識した例外は保存失敗と表示します。例えば HTTP 通信の失敗には `ExpectedError="@(e => e is System.Net.Http.HttpRequestException)"` を指定します。ほかの例外は呼び出し側へ伝わります。

## 配置の違う 2 画面で下書きを共有する {#layout}

**Customize** をオンにすると、アプリが[同じセッション](#start)で次の画面を追加します。保存処理は最初の画面だけに設定しています。

{{code:blazorSecond}}

![編集前の二つ目の画面。読み取り専用の送料、備考の Box、2 列の配送時間帯、荷物 8 から始まるページ付きの表。]({{base}}assets/blazor-form.ja.png)

最初の画面で **基本** を選び、もう一方で備考を **Box** から **Bag** に変えて Tab を押します。両方の備考が **Bag** になります。「すべて元に戻す」も両方に反映されます。

[`EditorLayout<T>`](../api/blazor-editorlayout-1/) で[表の抽出と並べ替え](#grid)と[備考のテンプレート](#input)を組み合わせます。`EditMode` には `Immutive.StructuralView.Editing` をインポートします。

<details><summary>この配置を作る Customize() を見る</summary>
{{code:blazorLayout}}
</details>

| 目的 | 設定 |
|---|---|
| 配置を変える | `Columns` は 1～8 列。`Flatten` でグループ分けを解除。[`FieldStyle`](../api/blazor-fieldstyle/) で `Tab`、`Group`、`Order`（小さい順）、`Label`、`Hint`、`Placeholder` を指定 |
| 変更に印を付ける | `ChangedClass` に CSS クラス、`ChangedMark` に記号を指定。「変更とエラーのみ」で絞り込み |
| 操作を制限する | `Access` で[編集とコピーを制限](../ui/#access)。子は親の制限を継承。変更後に編集権限を失うと、その画面での保存が止まる場合がある |
| 画面独自のチェックを加える | `Error` で画面ごとの文言を指定。共通規則は [Validation](../validation/) に置く |

## ホストの外観に合わせる {#theme}

[2 画面の例](#layout)で [editor.css を読み込み](#model)、ホスト側のスタイルシートに次の指定を追加します。2 画面目の保存ボタンは緑、入力欄は淡い緑になり、最初の画面は標準の外観のままです。セッションを共有したまま、ホストのクラスや変数を切り替えられます。

```css
section[aria-label="Second view"] {
    --sv-accent: #00634f;
    --sv-input-background: #d5f4ec;
    --sv-font: 17px monospace;
}
```

親要素か `.sv-editor` に CSS 変数を指定します。最も近い指定が優先され、未指定なら [標準のスタイル]({{github}}/src/StructuralView.Blazor/wwwroot/editor.css)を使います。文字色と背景色は組み合わせて選んでください。

| 適用先 | 変数 |
|---|---|
| 画面と入力部品 | `--sv-background`、`--sv-color`、`--sv-font`（CSS の font 一括指定）、`--sv-border`（色）。入力部品とフォーカス中の表の入力欄は `--sv-input-background`、`--sv-input-color` で個別に指定 |
| 密度 | 最小高は `--sv-input-height`。間隔、余白、角丸は `--sv-gap`（長さ 1 つ）、`--sv-padding`、`--sv-radius` |
| 保存ボタンと選択中のタブ | `--sv-accent`、`--sv-accent-color` |
| 表と変更確認の見出し | `--sv-header-background`、`--sv-header-color` |
| 変更と選択 | `--sv-change-background`、`--sv-change-color`、`--sv-change-marker`、`--sv-selection-background`、`--sv-selection-color` |
| エラー、警告、フォーカス | `--sv-error-color`、`--sv-warning-color`、`--sv-focus` |

変更した項目と要約ボタンには `[data-sv-changed]` が付きます。`ChangedClass` を差し替えると標準の `.sv-changed` による塗りが外れます。選択中のセル（`td[data-sv-selected]`）では選択の背景を優先し、線で変更を示します。フォーカス中の入力欄には入力用の背景とフォーカス枠が付きます。エラーのある欄は行頭側の二重線で識別できます。空欄や強制カラーでも残ります。強制カラーでも文言、`[aria-invalid=true]`、`.sv-warning`、`readonly`、`disabled` の違いを残し、独自部品や外部テーマのコントラストとフォーカスは組み込み先で確認してください。

[Playground のフォーム]({{github}}/site/Playground/GeneratedEditorDemo.razor)で送料を **0** にすると警告が出ます。変更確認を開く前に「外観」を「標準」「ダーク」「コンパクト」に切り替えてください。下書き、検証結果、保存権限は外観に左右されません。

## 一つの入力欄を調整する {#input}

真偽値はチェックボックス、通常の列挙型は選択リスト、対応するフラグは複数のチェックボックス、`DateOnly` は日付欄です。変換処理がない型は読み取り専用です。

- **列全体の変換を変える**　[表示単位と逆変換](../editing/#units)を `EditorLayout.Conversions` に設定します。上記ホストの **Edit seconds** で 2.25 を入力すると、変更確認と保存値は 2250 ms です。
- **標準の入力欄に説明を添える**　固定文言は `Hint`、保存単位での現在の型付き下書き値に応じた文言は [`Supplement`](../api/blazor-fieldstyle/#member-supplement) を使います。標準入力では支援技術が補足とエラーを読み取れます。`Supplement` が呼ばれるのは、入力が変換済みで、項目を編集・コピーできるときです。未知の値には `null` を返すと表示を省けます。
- **テキスト入力のキーボードを指定する**　[`InputMode`](../api/blazor-fieldstyle/#member-inputmode) をブラウザーへの指定に使います。設定エディターでは `new FieldStyle(Hint: "/ 64") { InputMode = "numeric" }` と書きます。変換は引き続きエディターが担い、失敗した入力も訂正できるよう残ります。注文の例では同じキーボード指定に `Supplement = value => value is int id ? catalog.Get(id)?.Name : null` を組み合わせます。`catalog` はアプリの商品検索です。
- **要素を変える**　`FieldStyle.Template` を使います。備考が編集可能ならテンプレートが [`EditorInput`](../api/blazor-editorinput/) を受け取ります。

{{code:blazorNote}}

エラーから移動できるよう、ID、ラベル、エラーとの関連付け、要素への参照を保ちます。`Text` は変換前の文字列も返します。`Input` は権限を確認し、変換の成否を返します。変換できても検証に失敗することがあります。テンプレートから下書きに直接代入はできません。

## 行の絞り込み、移動、コピー {#grid}

もう一方の画面の [`RowView`](../api/editing-editsession-2/#member-rowview) は単価 5 以上を高い順に並べ、数量でまとめます。先頭は単価 9 の荷物 8 です。最初の画面で荷物 7 の単価を 4 に変えると、もう一方の画面の表からは消えますが、「変更確認」に変更が残ります。

同じ [RowView](../editing/#grid) を再描画後も保持します。列名で昇順、降順、解除を選び、Shift を押しながら別の列を選ぶと優先順位を追加できます。列メニューで条件やグループを設定します。親の見出しは `Flatten` で省略し、`FieldStyle.Group` で個別に指定できます。`AllowColumnLayout = false` で入力列の移動、幅変更、非表示を禁止できます。列を隠してもアクセス権限は変わりません。

| 目的 | 動作 |
|---|---|
| 市区と拠点をまとめて検索する | [注文の例]({{github}}/site/Playground/GeneratedEditorDemo.razor)の検索欄に `tok` と入力すると注文 7、`WEST` なら注文 8 が残る。[Search](../editing/#search-columns) は入力中の値を調べる。拠点のコピーを禁止すると検索欄を隠して検索を解除する |
| ページを分ける | `PageSize = 1` は 1 ページ 1 行、0 は全行。格納順は変わらない。ヘッダーの条件は全ページに適用 |
| 表示を制限する | `ShowRow` を使用。通常の抽出は「絞り込み対象外も表示」で解除可能。見出しには閲覧可能な値だけを使う。キーなしの識別子は下書き内だけで有効 |
| グループを要約する | セッションの [`GroupColumn`](../api/editing-editsession-2/#member-groupcolumn) を `GroupColumns` に渡す。要約から開く詳細には別のグループ列や表を置けない |
| 子表を開く | 既定はタブ。`Tabs = false` ならセルのボタンで Enter、子表内の移動は Tab、閉じるときは Esc。ページと選択は子表ごとに独立 |

キーが定義から除外されている場合や、非表示・コピー禁止の場合、エディターは行見出し、子表の名前、エラー、変更確認と出力に **#1** のような格納順の番号を使います。削除済みなら削除前の元の位置です。キーなしの一覧には 0 始まりの添字を使います。行の照合には元のキーを使います。ブラウザーに送るデータはあらかじめ認可し、アプリで用意した集計やボタン、抽出条件の見出しにも権限を適用します。[注文の例]({{github}}/site/Playground/GeneratedEditorDemo.razor)で「注文番号を隠す」を試せます。

**変更確認** では、行の追加・削除・移動も「変更前」「変更後」の列で比較できます。たとえば注文番号 7 を先頭から削除すると、注文の行に「削除」と表示され、位置は「1 行目」から「なし」に変わります。表示順を並べ替えても、この位置はモデルの格納順です。変更件数には、値を編集した項目と行操作の両方が含まれます。確定前の HTML レポートにも同じ内容を出力します。

入力列は同じグループ内でドラッグするか、列メニューのボタンで移動できます。幅は 96～1,024 ピクセルで調整でき、非表示や最上位の入力列 1 列の固定もできます。列の配置はエディター内で保持し、「表の表示設定をリセット」で初期配置とアプリ指定の抽出条件に戻ります。隠した列にも条件が残ります。変更するときは表の上のボタンで列を再表示します。

列メニューの「値を選択」で、候補から 1 つ選ぶとその列の条件を置き換えます。件数はアプリの抽出条件と他の列の条件に合う全ページの行を、グループを折り畳む前に数えます。例えば単価を `>=9901` にした後、数量で「値を選択」を開くと `1 (100)` と表示されます。対象行にその列のコピーを禁止したセルがあれば候補も件数も表示しません。アプリ側の抽出が 0 件なら条件を保持し、権限を再確認できるまで条件の表示を伏せます。

[注文表]({{github}}/site/Playground/GeneratedEditorDemo.razor)の「権限・絞り込み・行の操作」で「配送先を階層列で表示」をオンにし、「注文 9 を追加」を押します。East と West の両方に絞るには、拠点列の「値を選択」で「複数の値を選択」をオンにし、`st` を検索して「表示中の候補をすべて選択」を押します。検索語を変えてもチェックは残ります。「チェックをすべて外す」は検索で隠れた分も外します。「選択を適用」を押すと表が変わります。選べる値は合計 100 種類までです。適用済みの条件を外すには「絞り込みを解除」を押します。

注文表の[表示設定を保存・復元]({{github}}/docs/grid-layout.ja.md)するには、描画後に `SaveGridLayout` で取得した JSON をアプリ側で保管し、`RestoreGridLayout` に渡します。条件に個人情報が含まれる可能性があります。利用者と表ごとに保管先を分け、復元できなかった項目を戻り値で確認します。

比較規則は入力欄と同じです。候補の `null`、`""`、`"null"` はそれぞれ値なし、空文字列、文字列の null を表します。「候補を検索」では、大文字と小文字を区別せず、件数を除く表示名の一部で探せます。単価が 1 万種類あっても、`0000` と入力すると `10000 (1)` が見つかります。選択するまで表の行や合計は変わりません。件数は選択後に該当する行数です。単価が `10` と `10.00` の 2 行なら、`.00` を検索すると同じ金額の両方を数えて `10.00 (2)` と表示します。候補を閉じると検索語が消えます。101 種類以上残る場合は検索語を追加してください。

選択できる値を調べる前に、100 種類の上限を適用します。例えば距離の列に空欄が 1 件、10 が 2 件、NaN と無限大が各 1 件あると、`null (1)` と `10 (2)`が残り、一部の値を除いたことが表示されます。NaN と無限大は等価条件に使えません。検索結果に選べる値がない場合は、検索語を消すか変更してください。

[荷物 1 万件]({{github}}/site/Playground/GeneratedEditorDemo.razor)で列見出しの操作を有効にし、単価で並べ替えて `>=9901` で絞ると、2 ページに 100 件が表示されます。固定行高の[商品一覧]({{github}}/site/Playground/VirtualCatalog.razor)では、並べ替えた ID を Blazor の `Virtualize` に渡します。数量を編集し、**ID** で逆順にして「入力欄に戻る」を選びます。フォーカスと選択はアプリ側で ID を使って保持します。[並べ替えの実装]({{github}}/examples/EditingDomain/CatalogEditor.cs)`StructureEditor` 自体はページを切り替えて表示します。

### 2 セルの貼り付けを試す {#paste}

初期状態で先頭の単価を選び、Shift＋右矢印、Ctrl+C の順に押します。表計算アプリに貼り付けると **5** と **2** が隣り合うセルに入ります。そこで変更した 2 セルをコピーし、先頭の単価で Ctrl+V を押します。

| 単価と数量 | 荷物 7 の結果 |
|---|---|
| **7** と **0** | 数量エラーで両方とも拒否。単価は **5**、数量は **2** のまま |
| **7** と **3** | 両方が下書きに入り「変更確認」に 2 件表示。`draft-changes.html` をダウンロード可能 |

HTTPS または localhost でクリップボードの利用を許可します。現在のページでドラッグか Shift＋矢印で矩形を選び、タブ区切りでコピーして左上から貼り付けます。「範囲のコピーと貼り付け」で位置も指定できます。ページや表示を変えたら再選択します。古い範囲、権限不足、入力エラーで貼り付け全体が拒否される場合があります。

HTML は確定前の変更を示します。不正な入力、編集制限、コピー禁止で出力できない場合があります。保存の成否は別に確認します。

## 再描画、言語切替、破棄 {#lifecycle}

- **更新**　書き込みは直列に行います。独自の集計欄はアプリで `Changed` を購読し、`InvokeAsync(StateHasChanged)` で更新し、終了時に購読を解除します。エディター自身の購読と表の連携用参照は部品が解除します。
- **画面遷移**　部品がセッションを作った場合、編集中に別の `Value` が届くと、取消後の再読込を促します。`WarnOnLeave` は既定で有効です。もう一方の画面では重複確認を省きます。切断後の下書きの復元はアプリで実装します。
- **翻訳**　文言は `Language`、値の変換は `Culture`、`EditorLabels.Save` などのキーの解決は `Labels`、見出しは `EditorLayout.Translate` で調整します。`ProblemText` に `p => p.Warning ? "⚠ " + p.GetMessage(Language) : p.GetMessage(Language)` を指定すると警告に印が付きます。

WebAssembly では起動時にサテライトアセンブリを読み込みます。この例は日本語を指定し、英語は既定のリソースを使います。荷物の項目は翻訳し、表の名前 **Parcels** はモデルの表記を使います。[ブラウザー検査]({{github}}/eng/verify_blazor.py)では .NET 10 と 11 で Server、WebAssembly、Auto を確認し、Auto は WebAssembly 取得後の再訪時にも操作します。
