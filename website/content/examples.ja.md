# サービス設定への応用

決済に 1 秒以上かかることがあるため、待ち時間を 2 秒に延ばす申請がありました。承認する前に、[ほかの設定も変わっていないか](#compare)確かめます。

## ルートを ID で識別する {#service}

架空の決済サービス `checkout` には、支払い用の `/pay` と稼働確認用の `/status` という 2 つのルートがあります。ルートごとに、待ち時間の上限（ミリ秒）と最大試行回数を `Policy` にまとめます。

{{code:model}}

この[スキーマ](../playground/?file=model)で[点の例](../concepts/#model)の `Item.Id` にあたるのが `Route.Id` です。支払いルートの ID は `pay`、URL のパスは `/pay` です。ID を使えば、パスや一覧での位置が変わっても同じルートを探せます。

## 本番の設定と申請案を用意する {#review}

現在の本番の設定を **r42**（`before`）、申請案を **A**（`after`）とします。変更のない `/status` は[元の値を共有](../concepts/#snapshots)します。

{{code:inputs}}

## 支払いの設定を比較する {#compare}

`ByKey("pay")` で両方の設定から[支払いルート](#service)を探し、待ち時間と最大試行回数の [2 項目を選んで比較](../comparison/#select)します。

{{code:both}}

[`diff.Changes` の 2 件](../playground/?tab=raw)を確認します。待ち時間は予定どおり 1,000 ms から 2,000 ms に延びました。**最大試行回数も 2 回から 3 回に増えています。** [訂正版 B](#history) で最大試行回数を元に戻します。

### 設定を操作する {#try}

[サービスの設定画面](../playground/)で変更点を確認できます。次のリンクからは、それぞれの条件で試せます。

- [ルートを逆順にする](../playground/?reversed=1&tab=tree)。位置が変わっても[キー](../selection/)で `pay` をたどれるため、変更は 2 件とも支払いルートにあります。
- [待ち時間だけ比較する](../playground/?scope=time)場合と、[両方を比較して試行回数を隠す](../playground/?compact=1)場合を見比べます。後者で待ち時間を 1000 に戻すと、[非表示の変更が 1 件残ります](../display/#visibility)。
- [稼働確認用のルートだけを変更する](../playground/?pair=other)。「2 項目」から「サービス全体」に切り替えると変更が 0 件から 1 件になります。
- [r42 同士を比較する](../playground/?pair=same)。どちらの範囲でも変更は 0 件です。

## 訂正後の変更点を確かめる {#history}

訂正版 **B** では、待ち時間の変更を残して最大試行回数を 2 回に戻します。B はまだ申請案です。本番は r42 のままです。

<!-- editing -->
自分で訂正するには、[申請案 A の編集画面](../playground/?tab=edit)で 0 を入力して検証エラーを確認し、2 に直します。「保存を拒否」を選び、次に「B として保存」を選びます。アプリが下書きを受け取るタイミングは[編集の手順](../editing/#save)で確認できます。
<!-- /editing -->

| 比較する設定 | 変更点 |
|---|---|
| [A と B](../playground/?pair=a-b) | 最大試行回数だけが 3 回から 2 回に減る |
| [r42 と B](../playground/?pair=live-b) | 待ち時間だけが 1,000 ms から 2,000 ms に延びる |

[両方のツリーでルートの順番を確認](../playground/?pair=live-b&tab=tree)し、[比較結果を Markdown に出力](../playground/?pair=live-b&tab=report)します。言語を切り替えても「API の値」の経路と件数は変わりません。各版の記録と閲覧権限の管理はアプリが担います。

## 手元で検査する {#exercises}

[プロジェクトをダウンロード]({{base}}sample.zip)して[サービス設定の例を実行](../guide/#app)します。`website/sample/Exercises.cs` では、これまでの章で紹介した操作も検査しています。

- [キーで値を読み取る](../selection/#read)。戻り値の [`StructureValue`](../api/structurevalue/) が持つ点 A の変更前の X 座標は 10 です。
- [存在しないキーを調べる](../selection/#missing)。一覧にあるのは点 A と点 B だけなので、点 C を指定すると状態は `Missing` になります。
- [計算項目を追加](../concepts/#compute)して、リクエスト枠の残り回数を比較します。
- [選択を保存して開き直す](../migration/#restore)と、同じ経路と値を取得できます。
<!-- editing -->- [取り込んだ設定を検証](../editing/#validate)してから下書きを開きます。<!-- /editing -->

### ほかのデータ構造で試す {#other}

リポジトリには[矩形配列と再帰する型の検査]({{github}}/tests/StructuralView.GeneratorTests/GeneratedShapes.cs)や[辞書のキー照合の検査]({{github}}/tests/StructuralView.ViewKeys/MapAndCoordinate.cs)もあります。ページ下部に示した版のリポジトリと[指定の SDK]({{github}}/global.json)を用意し、リポジトリのルートから実行します。

```sh
dotnet run --project tests/StructuralView.GeneratorTests -c Release -f net10.0
dotnet run --project tests/StructuralView.ViewKeys -c Release -f net10.0
```

[生成された選択式を調べる](../api/generator/) · [API 一覧を開く](../api/)
