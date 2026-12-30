# 業務判断の静的検査

[English](README.md)

4つの状態モデルは Immutability の検査に通りました。**型付きの業務判断は4件とも Purity で確認できませんでした。** ジェネリックな戻り値に対して未確認の診断が出ます。それでも各関数に時計の読み取りを加えると、その箇所を検出できました。

## 再現手順

.NET 10 SDK と Python 3.10 以降を使います。パッケージを作成後、製品ディレクトリで実行します。解析器のソースが必要です。単独で試す場合は2行目の `--repo` で Immutive のチェックアウトを指定してください。

```sh
python3 -B analysis/Static/check.py
python3 -B analysis/Static/check.py --repo /path/to/Immutive
```

既定では `packages/Immutive.StateMachines.0.1.0-beta.1.nupkg` から DLL を取り出します。別の場所にある場合は `--package` でファイルを指定します。作業用の一時ディレクトリで、チェックアウトにある2つの解析器と属性の生成器を SDK の Roslyn に対して直接コンパイルします。解析器のパッケージの復元やインストールは不要です。`ModelContracts.ByDefault`、`PureByDefault` と算術オーバーフロー検査を有効にします。

## 結果の読み方

[測定記録](result.txt) は .NET SDK 10.0.405、net10.0 参照パック 10.0.16、[bbfd95c の解析器ソース](https://github.com/Immutive/Immutive/tree/bbfd95c93cea7aea4e49a8501d4e322254704227b08415dde88ceb2d02e65696/products) で取得しました。スクリプトの成功は、期待した診断と比較結果を再現できたことを意味します。[元の業務ファイル](../../samples/Operations/Business.cs) は変更しません。

| 入力 | 結果 |
| --- | --- |
| 状態・入力・外部操作のレコード | Immutability による可変・未確認メンバーの指摘なし。 |
| 4本の `Decide` | PURE003 が4件。戻り値 `Decision<S,E>` は未確認。 |
| 各業務関数に `Environment.TickCount` を追加 | PURE001 が4件。時計の診断が PURE003 より優先されます。 |
| 4つの状態型に null を許すバイト配列を追加 | IMM001 が5件。5件目は `SaveOrder.Value.Buffer` を経由します。 |
| 一時的に値タプルを返す形にした関数 | 既定の規則ではエラーなし。例外や信頼宣言の注意もエラーにすると、算術演算に PURE002 が4件出ます。実際にオーバーフローしたかどうかはこの診断からは分かりません。 |

[#401](https://github.com/Immutive/Immutive/issues/401) で見つかった戻り値の制限を切り分けるため、4本のメソッドのコピーで戻り値の型と生成処理だけを値タプルに変更します。条件式、計算、外部操作を作る式には元の業務関数を使います。[Compare.cs](Compare.cs) でコピーした関数と本物のパッケージの `Step` に同じ271件を渡しました。受理37件、拒否234件で、次の状態または元の状態、拒否理由、受理時の外部操作が一致しました。照合範囲はこの入力に限られます。値タプル版では生成処理の引数検査が省かれるため、元の実装の証明には使えません。保存、装置、実行順、物理的な作用もこの検査には含まれません。
