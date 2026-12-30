# [#484](https://github.com/Immutive/Immutive/issues/484)　保存履歴を使った複数プロジェクトの段階更新

## 安全に更新する

1. 更新前に、別のプロジェクトで定義した型を `AssumeImmutable` で信頼している箇所を確認する。編集中の参照を残して履歴を保存するときは、先に必要な値をコピーする。旧 DLL に可変性の指定がない場合は、利用側だけを更新しても誤った信頼指定は有効なまま。
2. Purity を使っている場合は、先に新旧両方の属性を認識する beta.7 以降へ更新する。次に DLL を参照するアプリで Immutability を更新する。最後に依存 DLL 側を更新する。両プロジェクトを同時に更新できる場合も、古いクライアントが新 DLL を読む組み合わせを残さない。
3. 各プロジェクトで alpha.1 の `[assembly: ImmutableByDefault]` と `[Mutable]` を使っていれば、Immutability の更新と同時に `using Model = Immutive.Immutability.ModelContracts;` を追加し、`[assembly: Model.ByDefault]` と `[Model.Mutable]` に置き換える。1.0.1 の `[Immutable]` やアプリ独自の同名属性はそのままにする。
4. コピーした値を観察する。元の下書きの数量を 3 から 4 に変えても、保存した数量は 3、単価 120 の金額は 360 のままになる。誤って参照を保存した例では保存した数量も 4 になる。確認用の直接保持に IMM001 が出ること、コピーに直すと警告が出ないことを照合する。古い指定がアプリ独自の属性を指すと、ビルド成功だけでは移行漏れに気付けない。

## 結果と判断

[実行結果](results.txt) は Linux x64、C# 14、SDK 10.0.405（net10.0）と 11.0.101（net11.0）の記録。1.1.0 は [7ee7e87](https://github.com/Immutive/Immutive/commit/7ee7e87c470fab78fa14bdf69c779285f83997a960b497beba7d9b71adf4934d) から作ったローカル候補で、ログ冒頭に各 nupkg の SHA-256 とソースのコミットを示す。各行は SDK、段階、DLL 側の版、利用側の版、Purity の版、利用側の指定方法、参照形式、保存方法、警告、実行結果の順。両 SDK で同じ結果になった。

**直接保持の誤りを見逃したのは次の4条件。** 各 SDK で参照を直接保持した14段階すべてで、保存した数量が3から4に変わった。うち9段階で履歴に IMM001、1段階で IMM002 が出た。残る4段階では履歴に警告が出なかった。2段階は無指定の旧 DLL を明示的に信頼した結果で、2段階は更新順を逆にした結果。意図的に同じ反例の条件を変えているため、実アプリでの見逃し率は推定できない。

| 段階 | 観測と判断 |
|---|---|
| `legacy`、`consumer-only` | 1.0.1 の DLL に明示的な可変宣言がない。1.0.1 と 1.1.0 の利用側がともに `AssumeImmutable` を信頼し、履歴が書き換わっても警告は出ない。アプリ独自のグローバルな同名属性の意味は変わらない。 |
| `remove-assumption` | 同じ DLL に対する利用側の信頼指定だけを外すと、未確認の `Supplier.Editor` を指す IMM002 が出る。 |
| `vendor-first`、`outdated-client` | 1.1.0 の DLL を先に投入すると、1.0.1 と alpha.1 の利用側は新しい除外指定を認識しない。信頼指定が残っているため、履歴の誤りを見逃す。 |
| `preview` → `purity-first` → `consumer-first` → `both-updated` | alpha.1 の両プロジェクトで、Purity、利用側、DLL の順に更新。どの段階でも直接保持と配列の IMM001 が各1件、除外した値型の PURE003 が1件。金額の計算に警告は出ない。 |
| `full-dll`、`vendor-only-mutable` | 実装 DLL を参照しても、DLL 側でアセンブリの既定指定を省き `[Model.Mutable]` だけを付けても、両者更新時の警告が揃う。 |
| `outdated-purity` | Purity beta.6 のまま両プロジェクトを更新すると、新しい除外指定を認識せず、`Excluded.Read` の PURE003 が消える。新しい既定指定も認識せず、今度は `Order.Total` に PURE003 が出る。警告の総数では区別できない。 |
| `stale-names` | 古い短縮名がグローバルな同名属性を指すと、既定の検査が始まらず、配列の IMM001 が消える。明示的に指定した履歴の IMM001 は残る。PURE003 の対象も入れ替わる。 |
| `without-assumption` → `copy` | 両者更新後は信頼指定を外しても、可変宣言による履歴の IMM001 が出る。数量を値として保存し、比較用の配列と除外型の例を取り除くと警告は0件。保存した数量は3のままだった。 |

[増分ビルド](incremental.txt) も別に各 SDK で2段階ずつ試した。利用側で 1.1.0 と Purity beta.7 を使い、1.0.1 のライブラリの `Editor` を明示的に信頼する。初回ビルド後、アプリのソース、プロジェクトファイル、ビルド成果物を残したまま、ライブラリを 1.1.0 に上げて可変な型を宣言した。通常の `dotnet build` で利用側が再コンパイルされ、履歴に IMM001 が1件追加された。アプリの入力3ファイルの更新時刻が変わっていないことも照合した。

推奨順での試験では、新旧の可変宣言が検査に反映された。この結果は動作例2プロジェクトに限る。IDE、Windows、既存の大規模アプリの移行、利用者が自力で移行できる割合、公開後の成果物は対象外。DLL が同じ完全名と構造の属性を独自に定義した場合に、生成元のパッケージを特定できるわけではない。

## 手元のアプリで判断するための最小例

クラスライブラリとコンソールアプリを作り、両方に `Immutive.Immutability` 1.1.0 だけを追加する。アプリからライブラリへの `ProjectReference` を設定する。ライブラリに次の型を置く。試用版を使っているプロジェクトでは、既定指定と除外指定の両方を書き換える。

```csharp
using Model = Immutive.Immutability.ModelContracts;
[assembly: Model.ByDefault]

namespace Supplier;

[Model.Mutable]
public sealed class Editor { public int Quantity { get; set; } }
```

アプリの `Program.cs` は次のようにする。古い信頼指定が残った状況を意図的に作る。主試験とは別にこの最小例も両 SDK でビルドし、`History.Draft` に対する IMM001 が1件、実行結果が `4, 3` になることを確認した。実際の履歴には `Snapshot` を使い、誤った信頼指定は削除する。

```csharp
using Immutive.Immutability;
[assembly: AssumeImmutable(typeof(Supplier.Editor))]

var editor = new Supplier.Editor { Quantity = 3 };
var stored = new History(editor);
var snapshot = new Snapshot(editor.Quantity);
editor.Quantity = 4;
System.Console.WriteLine($"{stored.Draft.Quantity}, {snapshot.Quantity}");

[Immutable] sealed record History(Supplier.Editor Draft); // IMM001
[Immutable] sealed record Snapshot(int Quantity);
```

## 検査の内容

[stages.py](stages.py) で公開型 `Supplier.Editor` を持つライブラリと、これを参照する履歴アプリを用意した。各 SDK の開始時には空の NuGet キャッシュを使う。同一 SDK 内では同じキャッシュとプロジェクトを維持し、導入したバージョンとソースを段階ごとに変更する。主試験では各段階でクライアントのコンパイルをやり直す。解析器は通常の `PackageReference`、ライブラリは `ProjectReference` を使う。各 SDK で15段階のうち14段階は参照用 DLL を使う。1段階だけ直前のビルドで生成した実装 DLL を直接参照する。

- 復元した nupkg と指定した nupkg をバイト単位で照合する。コンパイラに渡した両解析器と、参照先の `obj/Release/<tfm>/ref/Supplier.dll` または実装の `bin/Release/<tfm>/Supplier.dll` のパスをビルドログで確認する。
- `report.sarif` の警告とエラーについて、件数、ID、重大度、行、理由または対象メンバーを確認する。明示した `[Immutable]` の履歴が受け取った型が `[Model.Mutable]` のとき、`History.Draft` に IMM001 を期待する。アセンブリの既定指定が有効なら、未指定の配列を持つ `Untagged.Items` にも IMM001 が出る。読み取り専用の値型を明示的に除外した例では、その計算 `Excluded.Read` に PURE003 を期待する。正しい注文モデルの `Order.Total` は検証される。
- 各段階でアプリを実行し、保存値・編集値・金額のほか、アセンブリの既定属性とライブラリ側の除外属性の完全名を実行時にも確認する。
- 再現用の反例では既定の警告レベルを維持し、ビルド後の誤動作を観察する。警告がある段階はそのまま採用しない。最後のコピー例は診断を期待しない。

## 再現手順

Linux 上に .NET SDK 10.0.405 と 11.0.101、ターゲットパック 10.0.16 と 11.0.1、Python 3.10 以降を用意する。環境変数 `feed` に nupkg の置き場所を絶対パスで指定する。指定する nupkg 内のアナライザーを実行するので、信頼できるパッケージだけを入力にする。

1.0.1 は [GitHub Release](https://github.com/Immutive/Immutive/releases/tag/immutability/v1.0.1) の配布ファイルを使用する。残りのパッケージを再現するには、[実行結果](results.txt) の冒頭にある各コミットのチェックアウトを使う。Immutability はその版の `products/Immutability/` で `dotnet pack src/Immutive.Immutability -c Release -o "$feed"`、Purity は `products/Purity/` で `dotnet pack src/Immutive.Purity -c Release -o "$feed"` を実行する。再生成したファイルと手元の記録でハッシュが異なる場合がある。このディレクトリに戻って次を実行する。

```sh
python3 -B stages.py \
  "$feed/Immutive.Immutability.1.0.1.nupkg" \
  "$feed/Immutive.Immutability.1.1.0-alpha.1.nupkg" \
  "$feed/Immutive.Immutability.1.1.0.nupkg" \
  "$feed/Immutive.Purity.1.0.0-beta.6.nupkg" \
  "$feed/Immutive.Purity.1.0.0-beta.7.nupkg"
```

`--sdk 10.0.405` または `--sdk 11.0.101` で SDK を絞れる。`--quick` は利用側の移行、両者更新、コピーの3条件に限定する。`--incremental` は、アプリの入力とビルド成果物を残し、DLL 側だけを更新する2段階の試験を行う。

## 公開後の確認

[GitHub Release](https://github.com/Immutive/Immutive/releases/tag/immutability/v1.1.0) の3ファイルを取得して照合した。配布元は 5413c14d71e564529c9cbd897d1039be2fece5f935c4b2ad946e0c0558cf0b3b。配布用パッケージの SHA-256 は `2079ec34dcd0c41eed983d4f9c9a29493ab4747bee371e9092e9cc9cf99b3444`。品質 JSON は `68bf61bce8c76c3aa771b579a4a9b9fd8d6a6b76762db9a2f96a2e9ffe0d2b83` で、284件中の期待診断154件と実測154件が一致した。配布目録は検査時の状態（tested）を保存する。公開は[製品タグのワークフロー](https://github.com/Immutive/Immutive/actions/runs/52704161786)と添付の再取得で確認した。

[公開パッケージと beta.8 の併用](release-quick.txt) は、上の第3引数を配布版に、第5引数を 1.0.0-beta.8 に替え、`--quick` を指定した。SDK 10 と 11 のいずれでも、利用側を先に更新した時点と両方の更新後に保持した可変型を検出した。コピーでは診断がなく保存数量3を保持した。

同じ配布版と beta.8 で、短縮指定を外した[30条件すべて](release.txt)と、`--incremental` での[増分ビルド4条件](release-incremental.txt)を確認した。各段階の診断、対象のメンバー、実行結果を行単位で照合すると、前述の候補と beta.7 の実測と同じになった。4条件の見逃しも同じ。短縮試験の6条件は30条件と重複するため合算しない。

公開後のサイト更新で main が進み、[公開通知からの配信](https://github.com/Immutive/Immutive/actions/runs/52704743492)は旧コミットの配信を拒否した。[後続の main](https://github.com/Immutive/Immutive/actions/runs/52705461799) が配信し、[日本語](https://immutive.github.io/Immutive/Immutability/v/1.1.0/ja/)と[英語](https://immutive.github.io/Immutive/Immutability/v/1.1.0/)の両方で、1.1.0 の版名、公開タグ、上記コミットに固定した README へのリンクを確認した。既定検査の指定と移行手順の詳細は [README](https://github.com/Immutive/Immutive/blob/5413c14d71e564529c9cbd897d1039be2fece5f935c4b2ad946e0c0558cf0b3b/products/Immutability/README.ja.md#新しい型を既定で検査する)を参照。
