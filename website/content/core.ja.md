# Core

[Immutive.StructuralView](../guide/#packages) 単体で、不変の .NET モデルの読み取り、比較、帳票出力ができます。同じ要素を見分ける規則を一度決めれば、行が移動してもバッチ処理と画面で同じ差分を確認できます。

## 2 つの点を比較する {#start}

`Immutive.StructuralView` と `System.Linq` をインポートします。タプルに 2 つの取得関数を指定すれば、属性なしで比較できます。

{{code:coreStart}}

**変更は 1 件**。種類は `Modified` で、`x` が **10 → 15** に変わりました。Y はどちらも 1 です。

ここでは `Single()` で 1 件と確認します。アプリでは `diff.Changes` を列挙し、各変更の `change.Kind`、`change.Path`、`change.Before`、`change.After` を調べます。

[実行例をダウンロード]({{base}}sample.zip)し、展開先で次のコマンドを実行します。

```sh
dotnet run --project website/sample -- --core
```

先頭行は `x: 10 -> 15` です。`website/sample/CoreTour.cs` の各メソッドで結果を検査しています。

固定の 1 項目なら `before.X != after.X` で十分なこともあります。[自前のループと比べる](../adoption/#manual) · [生成コードで一覧を比較する](../?file=compare#demo)

## 目的から機能を探す {#features}

| 目的 | 使う機能 |
|---|---|
| 既存のモデルを使う | [ソース生成・Reflection・手書き](../concepts/#sources) |
| 計算項目を追加する | [スキーマの拡張](../concepts/#compute) |
| 1 項目や枝全体を読む | [型付きの選択](../selection/#read)・[実行時の選択](../selection/#lists)・[欠損の判定](../selection/#states) |
| 並べ替えた要素を追う | [キーと位置](../selection/#keys) |
| 変更の有無、件数、明細を調べる | [比較 API の使い分け](../comparison/#reuse)・[等価性の指定](../comparison/#equality) |
| Markdown・HTML・JSON・XML に出力する | [表やツリーの配置](../display/#tables)・[言語の切替](../display/#language) |
| 前回の選択を復元する | [選択の保存](../selection/#restore)・[定義の不一致の検出](../selection/#contracts) |
| 大量の入力を処理する | [評価結果の再利用と 1 回での走査](../performance/) |

## スキーマとビューで何が変わるか {#choose}

[点の一覧](../guide/#run)では A と B の X 座標が両方変わります。共通のツリーを定めるのが**スキーマ**、それを用途に合わせて絞ったり拡張したりしたものが**ビュー**です。どちらも定義の段階では入力を読みません。

| 段階 | 操作 | 結果 |
|---|---|---|
| 共通のスキーマ | ツリー全体を比較 | 変更 2 件 |
| A を監視するビュー | 比較前に [`Select`](../api/structureschema-1/#member-select) で A の X を指定 | 変更 1 件、B は対象外 |
| A だけを見る画面 | 両方を比較し、[`ForDisplay` で B の X の変更を隠す](../display/#visibility) | 変更 2 件、うち非表示 1 件 |
| 帳票 | [`RenderMarkdown`](../api/structuredisplaycomparison/#member-rendermarkdown) にレイアウトを指定 | 件数と表記を保って行や列を変更 |

## 入力の条件とパッケージの分担 {#limits}

[入力全体を不変かつ非循環に](../concepts/#snapshots)保ちます。値を後で初めて読んだり、同じ参照なら読み取りを省いたりするためです。認可、永続化、業務規則はアプリが担います。隠した値も結果に残ることがあります。

<!-- validation -->
- [Validation](../validation/) でモデルを規則に照らして検査できます。
<!-- /validation -->
<!-- editing -->
- [Editing](../editing/) で下書きの変更を追跡し、元に戻したり確定したりできます。
<!-- /editing -->
<!-- ui -->
- [UI パッケージ](../ui/) で既製の入力部品を使えます。
<!-- /ui -->

[パッケージの依存関係](../overview/) · [Core の API](../api/structureschema/)
