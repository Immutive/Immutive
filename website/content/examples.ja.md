# 目的から選ぶ利用例

Playground で操作を試したり、[C# のコードをたどったり](#service)できます。[小さな例を手元で実行する](#exercises)こともできます。

## 申請の内容を調べる {#review}

支払いの待ち時間を延ばしたいという申請がありました。タイムアウト以外にも変更があるでしょうか。

| Playground で試すこと | 確認する結果 |
|---|---|
| [意図しない変更を見つける](../playground/) | タイムアウトが倍になり、最大試行回数も増えます。[比較のコード](#compare)を確認します。 |
| [ルートを逆順にする](../playground/?reversed=1&tab=tree) | `pay` が移動しても、変更は 2 件とも同じルートにあります。[キーで追う方法](../selection/)を確認します。 |
| [1 項目だけ比較する](../playground/?scope=time) | 比較範囲内の変更は 1 件です。試行回数は比較対象外です。 |
| [両方を比較して片方だけ隠す](../playground/?compact=1) | 変更 2 件のうち 1 件が非表示です。タイムアウトを 1000 に戻し、[変更が 1 件残る理由](../display/)を確認します。 |
| [別のルートだけを変更する](../playground/?pair=other) | 「2 項目」から「サービス全体」に切り替えると変更が 0 件から 1 件になります。 |
| [同じ入力同士を比較する](../playground/?pair=same) | 選択範囲内もサービス全体も変更は 0 件です。 |

## サービスの設定を C# で表す {#service}

架空の決済サービス `checkout` には、支払い用の `/pay` と稼働確認用の `/status` という 2 つのルートがあります。この[スキーマ](../playground/?file=model)で[入門](../guide/#model)の `Item.Id` にあたるのが `Route.Id` です。支払いルートのキーは `pay`、URL のパスは `/pay` です。

{{code:model}}

支払いの待ち時間だけを 1 秒から 2 秒に延ばす予定です。本番の設定 r42（`before`）と申請案 A（`after`）を比較します。変更のない `/status` は[元の値を共有](../concepts/#snapshots)します。

{{code:inputs}}

## 変更点を確かめる {#compare}

`ByKey("pay")` で[両方の設定](#service)から支払いルートを探し、待ち時間と最大試行回数を選びます。

{{code:both}}

`diff.Changes` には[変更が 2 件](../playground/?tab=raw)あります。待ち時間は予定どおり 1,000 ms から 2,000 ms に延びました。**最大試行回数も 2 回から 3 回に増えています。** [訂正版 B](#history) では待ち時間の変更を残し、最大試行回数を元に戻します。

## 過去の申請を再確認する {#history}

<!-- editing -->
[最大試行回数を訂正します](../playground/?tab=edit)。0、次に 2 を入力して、初回は保存を拒否し、再試行します。どの時点でアプリが新しい値を受け取るか、[編集ガイド](../editing/)に沿って確認します。
<!-- /editing -->

[申請案 A と訂正版 B](../playground/?pair=a-b) を比較すると訂正箇所だけが、[本番 r42 と B](../playground/?pair=live-b) を比較するとタイムアウトの変更だけが分かります。B はまだ申請案です。

[本番と B のツリー](../playground/?pair=live-b&tab=tree)でルートの順番を確認し、[同じ比較結果を Markdown に出力](../playground/?pair=live-b&tab=report)できます。言語を切り替えて「API の値」で経路と件数を照合してください。各版の記録とレビュー担当者の閲覧権限の判断はアプリが担います。

## 小さな例を手元で試す {#exercises}

[プロジェクトをダウンロード]({{base}}sample.zip)して[実行します](../guide/#app)。次の検査は `website/sample/Exercises.cs` にあります。

- [タイムアウトを 1 件取得する](../selection/#read)。[`StructureValue`](../api/structurevalue/) が持つ整数 1000 を確認します。
- [存在しないルートを要求する](../selection/#missing)。末端に届かなかった指定を特定します。
- [外部の型に計算項目を追加する](../concepts/#compute)。モデルを変えずにリクエスト枠の残り回数を比較します。
- [選択を保存して開き直す](../migration/#restore)。同じ経路と値を取得します。
<!-- editing -->- [取り込んだ設定を検証する](../editing/#validate)。下書きを始める前に範囲違反を検出します。<!-- /editing -->

## ほかの構造で試す {#other}

リポジトリには個別の実行例もあります。[矩形配列を座標で選び、再帰する型を末端までたどる検査]({{github}}/tests/StructuralView.GeneratorTests/GeneratedShapes.cs)や[辞書のキー照合の検査]({{github}}/tests/StructuralView.ViewKeys/MapAndCoordinate.cs)を試せます。表示中のビルドのリポジトリと[指定の SDK]({{github}}/global.json)を用意し、リポジトリのルートから実行します。

```sh
dotnet run --project tests/StructuralView.GeneratorTests -c Release -f net10.0
dotnet run --project tests/StructuralView.ViewKeys -c Release -f net10.0
```

[生成された選択式を調べる](../api/generator/) · [API 一覧を開く](../api/)
