# Core

`Immutive.StructuralView` 単体で、.NET モデルの読み取り、不変のスナップショット同士の比較、結果の出力ができます。同じ要素をどう見分け、どんな違いを変更として数えるかを一度定義すれば、バッチ処理でも Web API でも帳票でも同じ判定を使えます。

## 2 つの点を比較する {#start}

[Core を参照](../guide/#packages)し、`Immutive.StructuralView` と `System.Linq` をインポートします。ここでは C# のタプルと 2 つの取得関数だけで定義できます。モデルに属性を付ける必要はありません。

{{code:coreStart}}

変わったのは `x` だけです。`change.Kind` は `Modified`、`change.Before.Value` は **10**、`change.After.Value` は **15**、`change.Path.LastSegment.MemberId` は `"x"` です。ここでは結果が 1 件になることを `Single()` で確認します。アプリでは 0 件や複数件も扱えるように `diff.Changes` を列挙します。

[実行例をダウンロード]({{base}}sample.zip)して展開先で次のコマンドを実行します。先頭行に `x: 10 -> 15` と出ます。続く出力は `website/sample/CoreTour.cs` の実行結果です。各機能の例は個別のメソッドで実行し、結果を検査します。

```sh
dotnet run --project website/sample -- --core
```

モデルから生成する場合は、[点の一覧を使うコード全体を実行](../guide/#run)するか、[ブラウザーで入力を変えてみましょう](../#demo)。

## 目的から機能を探す {#features}

| 目的 | 使う機能 | 得られるもの |
|---|---|---|
| 手元のデータ構造を定義する | [ソース生成・Reflection・手書き](../concepts/#sources) | 単一値、グループ、一覧を扱う再利用可能な[スキーマ](../api/structureschema-1/) |
| 特定の用途に計算を追加する | [定義の拡張](../concepts/#compute) | 計算項目を選択・比較できる新しいスキーマ |
| 1 項目や枝全体を読む | [型付きの選択](../selection/#read)・[実行時の項目選択](../selection/#lists) | 値のツリーと要求ごとの[取得状態](../selection/#states) |
| 並べ替えた要素を追う | [キー・位置・辞書・座標](../selection/#keys) | 同じ対象や同じ位置の値 |
| 変更の有無や内容を調べる | [照合と等価性](../comparison/#equality) | 有無の判定、変更前後の値、構造の変化とその経路 |
| 画面や帳票を作る | [表示範囲](../display/#visibility)・[言語](../display/#language)・[レイアウト](../display/#tables) | ツリーと表、Markdown・HTML・JSON・XML |
| 前回の選択を開く | [選択の保存](../selection/#restore)・[定義の比較](../selection/#contracts) | 新しいデータで同じ項目を選んだ結果や、設定の不一致の情報 |
| 大量の入力を処理する | [評価結果の再利用・1 回での走査](../performance/) | 複数の利用先で共有できる結果や、走査中の集計 |

## 目的に合う操作を選ぶ {#choose}

**スキーマ**で論理的なツリーを定義します。用途ごとの**ビュー**には、この定義の一部を選んだり、項目を追加したりできます。出力時には見せ方も変えられます。例えば X と Y の両方が変わったとき、何件の変更と伝えたいでしょうか。

| 目的 | 操作 | 結果 |
|---|---|---|
| X だけを監視する | `Compare` の前に [`Select`](../api/structureschema-1/#member-select) で X を指定 | 変更 1 件。Y は判定の対象外 |
| 全件を数え、X だけ見せる | 両方を比較し、[`ForDisplay`](../api/structurecomparison/#member-fordisplay) で Y を非表示にする | 変更 2 件、うち非表示 1 件 |
| 同じ結果を別の表で出力する | [`RenderMarkdown`](../api/structuredisplaycomparison/#member-rendermarkdown) にレイアウトを渡す | 件数や書式化した値を保って行や列を変更 |

決まった項目を一度だけ調べるなら `before.X != after.X` で十分なこともあります。要素の削除や並べ替えがあり、複数の利用先で結果を共有したい場合は[自前のループと比較](../adoption/#manual)してください。

## 入力の条件とパッケージの分担 {#limits}

**入力全体を不変かつ非循環**に保ち、時点ごとに値を固定してから比較します。後で初めて読み取ることや、同じ参照なら読み取りを省くことがあります。可変のデータを扱う場合は[スナップショットの条件](../concepts/#snapshots)を確認してください。

Core は判定結果やその表示を提供します。認可、永続化、業務規則はアプリが担います。非表示にしても呼び出し側から元の値を参照できます。

<!-- validation -->
モデルを規則に照らして検査するには [Validation](../validation/) を追加します。
<!-- /validation -->

<!-- editing -->
下書きの変更追跡、元に戻す操作、確定には [Editing](../editing/) を追加します。
<!-- /editing -->

<!-- ui -->
既製の入力部品を使いたい場合に [UI パッケージ](../ui/) を選びます。
<!-- /ui -->

[パッケージと依存関係の比較](../overview/) · [Core の API](../api/structureschema/)
