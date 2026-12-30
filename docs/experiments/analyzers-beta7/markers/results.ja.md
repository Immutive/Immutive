# 既定の不変性検査を選んだときの属性の参照先

[Immutability #445](https://github.com/Immutive/Immutive/issues/445) の互換性試験。2026-12-30、Linux x64、C# 14、.NET SDK 10.0.405 と 11.0.101 を使用した。既存コードの検査ではコンパイルの成否と診断に加え、実行時の属性の完全名も照合する。両 SDK で39回ずつコンパイルした。78回中、反例として失敗を期待した8回だけが失敗し、診断と実行結果はすべて期待どおりだった。

## 属性名の比較

| 同一ソースに対する変更 | 観測結果 |
|---|---|
| 1.0.1 から alpha.1。アプリと製品の両名前空間を `using` | 同名の `ImmutableByDefault` と `Mutable` で CS0104 が2件。既存名の修飾で復旧 |
| 同じ変更でアプリの属性がグローバル | ビルドは成功し、アプリ側が選ばれる。新しい検査を選んだつもりでも既定検査は始まらない |
| 1.0.1 から入れ子型の比較案。既存の `using static Immutive.Immutability.ImmutableAttribute;` | 通常は不要なインポートでも結果が変わる。同じスコープなら CS0104 が1件、内側で静的インポートすると `[Mutable]` が暗黙に製品側へ変わる |
| 1.0.1 から beta.1。アプリの名前空間、グローバル、静的インポート | 変更せずにビルドでき、属性はアプリ側のまま。既存の `[Immutable]` の配列だけが従来どおり IMM001 |

未公開の 1.1.0-alpha.1 を使っていた場合は、既定と除外の2指定を書き換える。`[assembly: ImmutableByDefault]` を `[assembly: Model.ByDefault]` に、`[Mutable]` を `[Model.Mutable]` に移す。

新しい2属性は `Immutive.Immutability.ModelContracts` に分けた。[履歴モデル](usage.py) は別名 `using Model = Immutive.Immutability.ModelContracts;` で `[assembly: Model.ByDefault]` と `[Model.Mutable]` を指定する。グローバルの同名属性と共存しても、別名と完全修飾の双方が製品側を参照した。編集用オブジェクトを直接持つ `History.Editor` と配列を持つ `Direct.Items` の2件で IMM001。コピーした `Saved.Items` は元の配列を 3 から 7 に書き換えても 3 のままだった。新設した名前空間内で同じ完全名を既に定義している場合の衝突までは避けられない。

### 名前と移行の判断

- 全員に既存名の修飾を求めると、既定検査を利用しないプロジェクトにも変更を強いる。新しい属性の単純な改名では、変更した名前と同じ利用者の属性があると同じ問題が起きる。既存の型に入れ子として追加する方法には静的インポートの反例がある。
- 専用の名前空間は診断がなくてもソース上で利用者自身の属性と区別できる。短い別名は任意で、既存の名前があれば変えられる。完全修飾は長いため、少数の属性を移行するときや共通の別名を使えない場所に向く。名前の補完候補と実エディターでの入力時間は測定していない。
- 1.0.1 の公開済みの使い方を変えずに導入できるため、メジャー更新は採らなかった。今回の変更対象は未公開の alpha.1 の指定方法。以前の表記が別の属性に結びつくことがあり、ビルドが通っただけでは移行を保証できない。安定版を決める前に、依存するプロジェクトから先に更新し、モデルの保持とコピーで意図した診断が出入りすることを利用者が再現できるか確かめる。

## DLL の更新順

[DLL 試験](dll.py) は各パッケージから取り出した分析器でライブラリと利用側を別々にコンパイルする。利用側は `AssumeImmutable(typeof(Vendor.Editor))` で明示的に信頼し、`[Immutable]` の保存モデルに入れる。

- beta.1 の利用側は alpha.1 と beta.1 の両方の DLL で明示した可変性を検出し、`Saved.Item` に IMM001 を出した。alpha.1 側が独自の `ModelContracts.MutableAttribute` だけを持つ場合も、既存の指定が有効だった。
- 1.0.1 と alpha.1 の利用側は beta.1 の明示的な除外を認識できず、この信頼指定で警告が出なかった。DLL の提供元より先に利用側の検査を更新する。
- 1.0.1 で独自に宣言した同名の2属性や新名の可変属性だけでは警告が増えなかった。名前だけで判定した初期案では既存アプリの独自属性でも IMM001 が増えたため、適用対象を含む2属性の組み合わせを確認する。DLL で生成元は確定できない。alpha.1 と同じ属性名、可視性、適用対象などを手書きで再現した場合は明示的な可変性として扱われた。

## Purity との組み合わせ

[注文モデル](usage.py) では数量 4 と単価 300 を保存した後に編集側の数量を 5 に変更する。各組み合わせで保存済みの金額 1200 と編集後の数量 5 が得られた。

- beta.1 と Purity beta.7 の組み合わせでは、既定検査の対象の `Order.Total` を検証できた。製品の `DefaultRules` でも両方の既定検査を有効にしたまま動作した。そこから編集側の除外を消し、計算の中で時計を読むと IMM001 の警告と PURE001 のエラーが1件ずつ出た。`Order` を除外した読み取り専用値型に変更すると PURE003 が出た。
- beta.1 と Purity beta.6 では通常の `Order.Total` で PURE003 が出た一方、除外した読み取り専用値型で PURE003 が出なかった。Purity を先に更新する。
- Purity beta.7 は alpha.1 の旧指定でも `Order.Total` を検証でき、1.0.1 と新しい名前の独自属性だけの場合は PURE003 になった。

## 追試

それぞれのログの各パッケージ名に続けて SHA-256 と nuspec のコミットを記録した。

1.0.1 は [公開版](https://github.com/Immutive/Immutive/releases/tag/immutability/v1.0.1) をハッシュ照合する。[1.1.0-alpha.1](https://github.com/Immutive/Immutive/commit/10115b8ab9565f45a8464a64d2ce9d3867c6478ef3db8b9db9756cb3d982a9cf) と [Purity 1.0.0-beta.6](https://github.com/Immutive/Immutive/commit/c3feb1b6030b9968b5c1870c2428cc2eedd0efed3be0ea317700b3cf5734e090) は前回の候補。今回の [製品候補のソース](https://github.com/Immutive/Immutive/commit/7e30336e5983458da2b5f8bc520efbe9466de949e77723baf6a27ac34eb42094) で Immutability 1.1.0-beta.1 と Purity 1.0.0-beta.7 をパッケージ化した。再パック時にハッシュは変わり得る。

採用しなかった入れ子型の試作だけは作業途中のパッケージで、同じ版番号でもハッシュが異なる。CLI のビルドと実行を確認した範囲であり、IDE や公開後の配布確認は含まない。

Python 3.10 以降、両 SDK の `dotnet` と `DOTNET_ROOT`、ターゲットパック 10.0.16 と 11.0.1 が必要。このフォルダーに移り、各 `.nupkg` を置いたディレクトリを `feed`、製品候補のチェックアウトを `product` に絶対パスで指定して実行する。信頼するパッケージを使用する。

`probe.py` の既存コードと `usage.py` の製品例では、SDK ごとに新しいプロジェクトとキャッシュを作り、ローカルから復元した NuGet パッケージの内容も照合する。他の比較では名前解決や分析器の違いを調べるため、パッケージの分析器 DLL を直接 SDK の C# コンパイラに指定する。警告とエラーは SARIF で検査する。

```sh
set -eu
stable="$feed/Immutive.Immutability.1.0.1.nupkg"
alpha="$feed/Immutive.Immutability.1.1.0-alpha.1.nupkg"
candidate="$feed/Immutive.Immutability.1.1.0-beta.1.nupkg"
oldPurity="$feed/Immutive.Purity.1.0.0-beta.6.nupkg"
purity="$feed/Immutive.Purity.1.0.0-beta.7.nupkg"
example="$product/products/Purity/examples/DefaultRules/Program.cs"

python3 -B probe.py "$stable" "$alpha" "$candidate"
python3 -B static_import.py "$stable"
python3 -B static_import.py --nested
python3 -B static_import.py "$candidate"
python3 -B usage.py "$candidate"
python3 -B dll.py "$stable" "$alpha" "$candidate"
python3 -B usage.py "$candidate" "$purity" "$example"
python3 -B usage.py "$candidate" "$oldPurity"
python3 -B usage.py "$alpha" "$purity"
python3 -B usage.py "$stable" "$purity"
```

`static_import.py --nested` は試作パッケージなしでも、名前解決に必要な宣言だけで再現できる。実際の試作パッケージを使う場合は `--nested` に続けてそのパスを渡す。上の78回には両方の実行を含めた。

実行ログは [1.0.1 と alpha.1](previous.txt)、[静的インポート](static.txt)、[新候補](candidate.txt)、[DLL](dll.txt)、[併用](combined.txt)。
