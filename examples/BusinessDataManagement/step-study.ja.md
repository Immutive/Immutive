# 注文の置換を Step に移すと何が減るか

[#487](https://github.com/Immutive/Immutive/issues/487) の比較用ブランチ。基準は [3013398](https://github.com/Immutive/Immutive/tree/301339822126c9a3283df3209ea01fe0b5a6032b1227c9992948782efc24de3e/examples/BusinessDataManagement)。

[Ledger.cs](Ledger.cs) で、注文をいったん外した仮の台帳に変更後の明細を追加する。受け入れられなければ元の注文も引当も維持する。元の `WithOrder` では失敗時に元の台帳を明示的に返していた。試作では `Book.Replacements` を台帳ごとに1回作り、`replace.Step(Current, (id, draft))` で同じ判断を呼び出す。拒否時の原本保持はライブラリから得られる。判定中も含め、商品台帳はアプリの起動後に変化しないことが前提。

## 判別例

在庫40個に対して、注文1は8個、注文2は10個を引当済み。注文1を1〜40個のそれぞれに置換し、既存の置換ロジックとは独立に求めた許容範囲と比較した。30個までなら引当総数は変更後の個数に10を足した値になる。31個以上なら元の台帳と同一の参照が残り、引当総数は18個。別商品を挟む複数行、ID 重複、商品不明などの既存の拒否例も維持した。

- 基準版の `--check` は1,525件成功。基準版の `WithOrder` にも上記の40件を追加し1,565件成功。試作の [Checks.cs](Checks.cs) でも1,565件成功。
- 試作のブラウザー版は [verify_browser.py](verify_browser.py) に成功。合成商品10万件を用い、日英・4画面幅、応答消失後の再試行で注文が重複しないこと、書込失敗、オフライン再試行、再起動、複数タブの排他を確認した。
- テストとこの記録を除き、両ホストの参照を含め15行追加、10行削除。既存の在庫検査は再利用できる。置換だけなら5行増えるため既存アプリには取り込まない。複数の更新経路で原本保持の規則が繰り返される場合に改めて検討する。
- `Step` は保存候補の作成までを扱う。SQLite の版照合、保存処理、起動後の読込、応答消失で依頼が確定したかの判別は既存のアプリに残る。外部システムへの送信の保証はこの比較からは導けない。

## 追試

Linux、.NET SDK 10.0.405、Python 3、Chromium、Playwright を使い、リポジトリの `examples/BusinessDataManagement` で実行する。基準版では最初のコマンドだけを実行する。追加40件を基準版でも照合するには、[CheckReplacement](Checks.cs) のループで `result`・`state`・`error` を代入する3行を `var error = old.WithOrder(products, 1, For(units), out var state);` に置き換え、そのループを基準版の同名のメソッドの `Draft Change` の手前に加える。

```sh
dotnet run -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false -- --check
dotnet publish Browser -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false -p:CompressionEnabled=false -o Browser/bin/site
export SQLITE_WASM_TGZ="$(mktemp)"
curl -fsSL https://registry.npmjs.org/@sqlite.org/sqlite-wasm/-/sqlite-wasm-3.55.0-build1.tgz -o "$SQLITE_WASM_TGZ"
python3 -B publish_storage.py
python3 -B verify_browser.py
git diff --numstat 3013398 HEAD -- '*.cs' '*.csproj' '*.razor'
```
