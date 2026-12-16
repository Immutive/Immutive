# パッケージを更新するときの確認

## v0.2.0 から更新する

モデルを定義したプロジェクトと、それを参照するプロジェクトのパッケージをそろえて再ビルドします。以前の定義と選択は、移行後の結果を確認するまで残しておきます。v0.1.0 を使っている場合は [v0.2.0 への移行手順](upgrade-0.2.md) も確認してください。

### breaking-change — 生成される補助型の改名

一覧を扱う補助型の名前が `Rows1` から `Repeat1`、要素を選んだ後の補助型が `Row1` から `Element1` に変わりました。末尾の番号はモデルの構成で変わります。以前の型名をコードに書いている場合は、[注文の例](../eng/compat/Program.cs) のように型推論を使えます。

| 更新前 | 更新後 |
|---|---|
| `OrderStructure.Rows1 lines = Order.StructureFields.Lines;` | `var lines = Order.StructureFields.Lines;` |
| `OrderStructure.Row1 line = lines.ByKey(7);` | `var line = lines.ByKey(7);` |

別のライブラリに項目を渡す場合は、例えば `StructureSelection<Order> price = lines.ByKey(7).Price;` と書けます。生成型を公開するモデル DLL だけを差し替えると、以前の戻り値の型を参照するコードが動かなくなる場合があります。呼び出し側も一緒に再ビルドします。

### そのほかの確認点

- `RepeatValues<TCollection, TElement>` が受け取る型の制約を `IReadOnlyList<TElement>?` から `IReadOnlyCollection<TElement>?` に広げました。既存のリストや配列はそのまま使えます。
- レコードの公開プロパティに指定する属性を `[field: StructureSchemaKey]` と書くと、非公開の格納先に付きます。生成時の診断 `SVGEN004` はこの指定を情報として通知します。公開プロパティをキーにしたい場合は `[property: StructureSchemaKey]` に変更し、照合規則と保存済みの選択を確認してください。
- 選択を復元できないときは `ArgumentException` を継承した `StructureSelectionRestoreException` が発生します。従来の `catch (ArgumentException)` は引き続き使えます。例外の型を完全一致で検査している場合は条件を見直します。新しい例外の `Errors` から選び直す項目を特定できます。

## 保存した選択を旧版でも使う場合

形式 2 でも、復元先に同じ定義と照合規則が必要です。[利用側の検査](../eng/compat/Program.cs) では明細 7 の価格を選び、v0.2.0 と候補版で互いに復元します。明細の順番が変わってもキーで同じ価格を取得します。

候補版で価格と追加項目 `DoublePrice` を一緒に保存すると、その項目がない旧定義では注文のスキーマ ID が同じでも選択全体が拒否されます。元の設定を保持したまま、旧版で必要な項目を確認し、例えば `schema.Select(lines.ByKey(7).Price).SaveSelection()` で別の設定として保存します。照合規則を変更する場合は [復元の条件](keys.md#保存した選択を復元する) も確認してください。

## 配布ファイルで互換性を検査する

[通常の検証](verification.md) は、今回作成したパッケージを参照して利用側をビルドし、[v0.2.0 の基準](../eng/compat/0.2.0) からの差分を照合します。候補版だけを検査する場合は、リポジトリのルートで次を実行します。

```sh
dotnet pack src/StructuralView -c Release -o artifacts/compat
python3 eng/compat.py artifacts/compat/Immutive.StructuralView.*.nupkg
```

出力先には候補版を一つだけ置きます。さらに [v0.2.0 の Release](https://github.com/Immutive/StructuralView/releases/tag/v0.2.0) に添付されたパッケージを `artifacts/baseline` に置き、次を実行できます。各パッケージの生成器と利用側のコードを実行するため、出所を確認したファイルを使ってください。

```sh
python3 eng/compat.py artifacts/compat/Immutive.StructuralView.*.nupkg \
  --baseline artifacts/baseline/Immutive.StructuralView.0.2.0.nupkg
```

`--baseline` は旧版の実物から基準を再確認し、両版での選択の相互復元と、追加項目を旧版に戻したときの拒否・再選択を検査します。さらに、v0.2.0 の生成器でコンパイルした実行ファイルを残し、実行時の `StructuralView.dll` だけを候補版に差し替えて起動します。これで確かめるのは例に含まれる呼び出しです。生成し直したモデル DLL と古い利用側の全組み合わせを保証する検査ではありません。

### 差分の読み方

[検査プログラム](../eng/compat.py) はパッケージごとに一時フォルダーを使い、単独のローカルフィードから指定した版を復元します。安定版の .NET 10 SDK に含まれる Roslyn で [DLL の宣言と診断](../eng/compat/Contracts.cs) を読みます。公開宣言と生成結果は順序をそろえ、基準から消えた行を `-`、増えた行を `+` で記録します。

| 検査 | 読み取れる変更 |
|---|---|
| [公開 API](../eng/compat/api.diff) | 公開型と入れ子の型、公開・継承先向けのメンバー、基底型、インターフェイス、引数名・型・既定値、戻り値、null 許容、ジェネリック制約、プロパティの取得・設定方法、列挙値、一部の属性 |
| [生成結果](../eng/compat/generated.diff) | 注文の入口、位置・キーでの選択、生成された補助型。候補版のみで検査する入れ子の在庫モデルには、辞書の `Key` と同名の項目や集合を含む |
| [診断](../eng/compat/diagnostics.diff) | ジェネリックなルート、矩形配列、重複キー、非公開フィールドへの属性に対する診断 ID と重大度 |
| [利用側の実行](../eng/compat/Program.cs) | 順序を変えた明細の価格差、欠損と null、表示の既定値、生成と実行時の項目選択、型全体と共有定義への追加で同じ配置を選んだ場合の保存・復元 |

登録済みの差分と違えば、追加だけでも検査が止まります。署名変更は古い行の削除と新しい行の追加として現れます。制約の緩和など既存の呼び出しを維持できる場合も、追加したオーバーロードによって呼び出しが曖昧になる場合もあります。変更の影響は該当する利用例で確認します。

意図した変更は、移行例と必要なテストを用意した上で、上のコマンドに `--update` を付けて差分だけを更新します。基準のファイルは維持します。`git diff -- eng/compat` で各変更を確認し、`--update` を外してもう一度検査してください。

診断文の文言、生成ソースの空白や内部実装、すべての属性、任意のモデルや比較関数の意味まで機械的には判定できません。値・順序・表示や保存形式の振る舞いは [検証手順](verification.md) の実行テストも合わせて確認します。
