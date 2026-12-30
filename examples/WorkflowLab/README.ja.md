# Workflow Lab

[English](README.md) · [Immutive.StateMachines](../../products/StateMachines/README.ja.md)

**装置の応答が消えたとき、入力に誤りがあるとき、集計だけでは答えが出ないときに、どの値が確定したかを確認できます。** 3つの例はブラウザー内で動作します。合成データだけを使い、実際の業務データや秘密情報は入力しないでください。

## 起動する

リポジトリ全体を取得し、.NET SDK 10.0.405 と Python 3 を使って `examples/WorkflowLab` で実行します。初回は Blazor WebAssembly の依存パッケージを復元します。StateMachines はリポジトリ内のソースからビルドします。

```sh
dotnet publish Browser -c Release -o Browser/bin/site
python3 -m http.server 5131 --bind 127.0.0.1 --directory Browser/bin/site/wwwroot
```

ローカルで [装置制御](http://127.0.0.1:5131/?lang=ja&sample=device)・[データ処理](http://127.0.0.1:5131/?lang=ja&sample=data)・[レポーティング](http://127.0.0.1:5131/?lang=ja&sample=report) を開きます。サイトへの反映後は Immutive の [装置制御](https://immutive.github.io/Immutive/examples/workflow-lab/?lang=ja&sample=device)・[データ処理](https://immutive.github.io/Immutive/examples/workflow-lab/?lang=ja&sample=data)・[レポーティング](https://immutive.github.io/Immutive/examples/workflow-lab/?lang=ja&sample=report) からも試せます。

画面上部で例や言語を切り替えても入力と結果は残ります。「この例をリセット」は選んだ例だけ、ページの再読み込みは3例すべてを初期状態に戻します。残す結果は先に CSV で保存してください。

## 試す

### 装置制御

1. 目標位置12、速度5で「安全扉を閉じる」を外し、「移動する」を押します。軸は原点に留まり、実行回数は0です。
2. 扉を閉じて「応答消失を再現する」を選び、移動します。装置は **0 → 5 → 10 → 12** と動きます。装置の位置は12、確定位置は0です。次の移動はできません。
3. 「装置の記録を照合」を押すと、確定位置が12に変わり、実行回数は1のままです。

[AxisSession.cs](AxisSession.cs) は `Operation` をメモリ上の履歴と模擬装置に結び付けます。装置側の記録と未確定の依頼のキー・動作内容を照合してから、`Resolve` で確定します。実機には独立した安全機構、信頼できる証跡、再起動後も残る履歴が必要です。

### データ処理

1. 10、20、30を1行ずつ入力します。初回の取込前は先頭から最大3行の変換結果を確認できます。「まとめて追加」を押すと、各値を2倍にした合計 **120** が確定します。
2. 入力を「5」と「-1」の2行に置き換え、再び追加します。2行目が不正なので、1行目も加算されません。2行目を「1」に直して取り込むと、5件で合計 **132** になります。
3. 「この例をリセット」を押して「入力を10万行の例に置換」を選ぶと、0〜99を1,000回繰り返す入力に変わります。まだ合計は0です。「まとめて追加」を押すと、10万行で合計 **9,900,000** になります。

[DataSession.cs](DataSession.cs) は1回の入力全体に対して `Step` を実行します。拒否された場合だけ同じ規則で原因行を探します。入力は各行に半角数字1〜10桁の非負の32ビット整数を1個、変換後の累計は1億以下です。末尾の改行1つは許容し、空行は拒否します。同じ入力を再び追加すれば、その分も累計に含まれます。

### レポーティング

1. 母集団 ID と版を両方とも1、全10件のうち選択済みを6件とします。検証済みを8件に変えてみます。両方に該当する件数は4〜6件のどれでもあり得るため、発行できません。
2. 検証済みを10件に戻すと、選択済みの **6件** はすべて検証済みと分かります。「レポートを発行」を押し、CSV の `selected_and_verified` を確認します。同じ版では再発行できません。

[ReportSession.cs](ReportSession.cs) はプレビューと発行時に同じ判断を使います。発行済みの結果は次の発行が成功するまで維持します。発行先はこのタブのメモリです。外部への送信はありません。

## 既存アプリに取り入れる

[コンソール版](../../products/StateMachines/samples/Workflows/README.ja.md) と同じ C# の規則を [ブラウザー版](Browser/WorkflowLab.Browser.csproj) から参照しています。たとえば [設定エディター](../ConfigurationEditor/README.ja.md) に導入するなら、下書きを適用できるか判断する部分から `Step` に切り出せます。[注文の保存](../BusinessDataManagement/README.ja.md) のように応答消失を扱う場合は、依頼の識別方法と保存先の保証も必要です。画面、編集履歴、データベース処理は引き続きアプリ側で管理します。

## 検査する

```sh
dotnet run --project Checks -c Release
```

[自動検査](Checks/Program.cs) は、応答消失後の実行回数、不正な入力や累計超過の後の原本保持、古い版の拒否を確認します。レポートは母集団0〜6件の部分集合の組をすべて列挙し、集計値から答えが1通りに定まる場合と照合します。
