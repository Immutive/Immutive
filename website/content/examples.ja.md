# 目的から選ぶ利用例

調べたいことを選んでください。各リンクから、同じ架空のサービス `checkout` を入力や表示規則を変えて試せます。「Model.cs」でレコードを、「API の値」で元の値と経路を確認できます。

## 申請の内容を調べる {#review}

| Playground で試すこと | 確認する結果 |
|---|---|
| [意図しない変更を見つける](../playground/) | タイムアウトが倍になり、試行回数も増えます。[比較する C#](../guide/) を確認します。 |
| [ルートを逆順にする](../playground/?reversed=1&tab=tree) | `pay` が移動しても、変更は 2 件とも同じルートにあります。[キーで追う方法](../selection/)を確認します。 |
| [1 項目だけ比較する](../playground/?scope=time) | 比較範囲内の変更は 1 件です。試行回数は比較対象外です。 |
| [両方を比較して片方だけ隠す](../playground/?compact=1) | 変更 2 件のうち 1 件が非表示です。タイムアウトを 1000 に戻し、[変更が 1 件残る理由](../display/)を確認します。 |
| [別のルートだけを変更する](../playground/?pair=other) | 「2 項目」から「サービス全体」に切り替えると変更が 0 件から 1 件になります。 |
| [同じ入力同士を比較する](../playground/?pair=same) | 選択範囲内もサービス全体も変更は 0 件です。 |

## 過去の申請を再確認する {#history}

<!-- editing -->
[最大試行回数を訂正します](../playground/?tab=edit)。0、次に 2 を入力して、初回は保存を拒否し、再試行します。どの時点でアプリが新しい値を受け取るか、[編集ガイド](../editing/)に沿って確認します。
<!-- /editing -->

デモには 3 つの入力を用意しています。[申請案 A と訂正版 B](../playground/?pair=a-b)では試行回数が 3 から 2 に、[本番と B](../playground/?pair=live-b)ではタイムアウトが 1,000 ms から 2,000 ms に変わります。B はまだ申請案です。

[本番と B のツリー](../playground/?pair=live-b&tab=tree)でルートの順番を確認し、[同じ比較結果を Markdown に出力](../playground/?pair=live-b&tab=report)できます。言語を切り替えて「API の値」で経路と件数を照合してください。各版の記録とレビュー担当者の閲覧権限の判断はアプリが担います。

## 小さな例を手元で試す {#exercises}

[プロジェクトをダウンロード]({{base}}sample.zip)して[実行します](../guide/#run)。次の検査は `website/sample/Exercises.cs` にあります。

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
