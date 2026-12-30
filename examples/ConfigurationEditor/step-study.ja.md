# 設定の確定を StateMachines へ移すと短くなるか

[#487](https://github.com/Immutive/Immutive/issues/487) の調査。既存の設定エディターで、保存を許可する判断だけを移すことはできた。今回は既存アプリの実装を維持する。

## 比較

基準は [4d4df3a](https://github.com/Immutive/Immutive/tree/4d4df3a94ef6065d312bbe28e2fd49e9b24a27acf5a02a90a4619a3828c864ba/examples/ConfigurationEditor)。既存の `Commit` は既に `Settings.Evaluate` を1回呼び、拒否なら先頭の診断、成功なら保存済みの設定を返す。今回も検証規則は [Model.cs](Model.cs) のまま。保存の判断を [Revisions.Save](Documents.cs) に移し、[画面](Workspace.razor) が `Step` の結果を受け取るようにした。

- 初期値は上限10、割当8。上限7では日英の具体的なエラーを返し、保存済みの設定は同じ参照のまま。上限8なら確定候補を作れる。プレビューだけでは履歴は増えない。
- `Apply` 後に「前の保存」で戻る。元と同じ設定を再度保存しても「次の保存」で復元できた。
- [Checks.cs](Checks.cs) の追加分23行を除くと、両ホストへの参照追加を含め18行追加、6行削除。画面の行数は変わらない。元の処理は現在値を参照せずに下書きだけから確定可否を判断でき、状態遷移を導入しても規則や履歴処理が減らない。
- `Step` の拒否理由は文字列。入力欄ごとの複数の診断、編集途中の表現、差分、履歴、ファイル読込時の版競合は既存の責務を保つ。ローカライズ済みの文字列は保存や再実行の識別に使わない。外部への要求や、現在の状態と入力の組で許可する操作が変わるときに再検討する。

## 追試

Linux、.NET SDK 10.0.405、Python 3、Playwright と Chromium。リポジトリ全体を取得し、`examples/ConfigurationEditor` で実行する。ソース管理連携の指定は64桁のコミット ID を使う検証環境用。

```sh
dotnet run -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false -- --check
dotnet publish Browser -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false -p:CompressionEnabled=false -o Browser/bin/site
python3 -m http.server 5131 --bind 127.0.0.1 --directory Browser/bin/site/wwwroot
```

別の端末で同じディレクトリから実行する。

```sh
python3 -B verify.py http://127.0.0.1:5131/
git diff --numstat 4d4df3a94ef6065d312bbe28e2fd49e9b24a27acf5a02a90a4619a3828c864ba HEAD -- '*.cs' '*.csproj' '*.razor'
```

基準版の `--check` は124件、試作は134件成功。ブラウザーは試作の発行物をローカルで配信し、既存の `verify.py` の `check` で日英・4画面幅、入力エラー、差分、履歴、処理順、読込競合、JSON を確認した。Blazor Server の画面、永続化、実機接続、速度差はこの比較の対象外。試作ブランチの変更を製品やサイトには取り込まない。
