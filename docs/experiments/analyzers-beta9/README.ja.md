# Purity 1.0.0-beta.9 の検証記録

[製品変更 #517](https://github.com/Immutive/Immutive/pull/517) に対し、前版と同じ入力を固定した。検証と試作用の記録はこのブランチに残す。製品への取り込みやパッケージの公開はこのブランチから行わない。

## 検査対象

| 対象 | コミット | パッケージの SHA-256 |
| --- | --- | --- |
| beta.8 | [c5637d6](https://github.com/Immutive/Immutive/commit/c5637d6b0f67f8ea9bff857332438eb233d5edf4c0823a4e2d93385df30a9506) | `4b6f4d9178b87478329c748971cd36016bc66e4652d88c2911c8278b6a0755ad` |
| beta.9 | [c1ec8b0](https://github.com/Immutive/Immutive/commit/c1ec8b0f5c35d440343fe946ddef2201c5f9dcd0d2c413b4909f7152c81a2937) | `c15b4b3aa57e68a6c211418ffa8d681e8b7ad22cd66f12c9b0cdaf92b777160f` |

品質試験のパッケージは上記のチェックアウトでビルドした。比較する4製品のソースと分析用プログラムは両方とも候補版のコミットを使い、読み込むパッケージだけを替えた。並行開発の [ValueStack の変更 #514](https://github.com/Immutive/Immutive/pull/514) と [ValueArray の変更 #518](https://github.com/Immutive/Immutive/pull/518) はこの入力に含まない。

## 何が変わったか

- 4製品1,968件で副作用なしと検証できたのは29→30件。診断なしは13件のまま、例外の可能性は16→17件、未確認は1,939→1,938件。変わったのは StructuralView の `Group.OriginalPosition` で、添字の範囲までは確認できなかった。
- インスタンス1,440件の未確認は1,430→1,429件。ジェネリック型内の1,012件では1,007件、型引数を取るメソッド481件では480件が両版で未確認。初期化を通過した16件も全件が次の理由で未確認になった。未確認のうち署名や呼び出し先が最初の理由となるものは1,463→1,477件に増えた。うち引数は905件。検査できるようになった初期化と、メソッド全体の判定は分けて扱う。
- 追加2製品の133件で検証できたのは4→9件。改善は Decision.cs の5件で例外の可能性がある。副作用の検出は両版で7件。診断なしは両版で0件。別に選んだ17件では両版16件（94.1%）で、目標95%に届かなかった。残る1件が呼び出す SyntaxFacts.GetKeywordKind では引き続き外部型の初期化を判断できない。17件それぞれに追加した4種類の副作用は全68件で検出した。
- .NET 10 と 11 の実パッケージで、インスタンス50件、型引数40件、型初期化46件、同名ファクトリーと実装差し替えなどの反例を確認した。行網羅率は2,592 / 2,676（96.9%）、分岐網羅率は6,715 / 11,262（59.6%）。カバレッジの対象は .NET 10 の解析器、生成器、コード修正。

## 悪化と判断

- 選定例の検証率95%以上、3例すべてで未導入比の再ビルド増加10%以内、どちらも未達。順番を入れ替えた6組の経過時間の比の中央値は、8か所・128か所・受注例の順で未導入比 +15.29%・+3.79%・+6.54%、beta.8 比 +4.53%・−6.06%・+3.78%。CPU 時間の中央値は3例とも前版より増え、128か所では初回の所要時間も8.054→8.797秒だった。初回は各条件1回の観測に限る。
- 編集後の1文書の診断時間中央値は、8か所で14.88→24.78 ms、128か所で18.39→23.42 ms と悪化した。受注例は17.52→9.74 ms と改善。割り当てや同一処理の回数を減らしただけで待ち時間が短くなるとは言えない。測定結果からどの機能が遅延の原因かは特定できない。
- 次の検証では、署名の条件を広げる前に、引数905件のうち実際に読まれる値、呼び出す関数、保存や転送の有無を確認する。初期化が終わった後の読み取りまで通る例を選び、比較器などの呼び出しが本当にないかも確認する。待ち時間は小規模な編集で変更を一つずつ外して測り、初回と繰り返しを分ける。

## 試験と追試

- [#508](https://github.com/Immutive/Immutive/issues/508) の [読み取るメンバーの特定](receivers/README.ja.md)、[型引数とファクトリー](generics/README.ja.md)、[追加2製品](extra/README.ja.md)。1件の実装で複数条件を試したときには、元の件数に加えない。
- [#509](https://github.com/Immutive/Immutive/issues/509) の [初期化の依存関係](initializers/README.ja.md) と [469件の追跡結果](initializers/results.txt)。入力型の探索と共通の予算256、演算などの予算4,096を使う。別々の部分宣言にまたがる順序、明示的な静的コンストラクター、独自の初期化関数や循環は対象外。
- [#510](https://github.com/Immutive/Immutive/issues/510) の [処理回数](work-counts/README.ja.md)、[ビルドの時間とメモリ](builds.ja.md)、[編集時の時間と割り当て](editing.ja.md)。メソッドごとの検査を省いていない。
- [#511](https://github.com/Immutive/Immutive/issues/511) の [外部 DLL の照合](binary/README.ja.md)。通常の参照では PURE003。信頼した入力から署名と MVID を含む宣言を明示的に作ると PURE005。参照専用や別ビルドに置き換えると PURE003 と PURE004。実行時の DLL や、同一 MVID を使った別実装の同一性は保証しない。
- [全件の対応表](methods.csv)、[診断別の集計](populations.ja.md)、[差分とテストの集計](census-summary.json)。同名の自作ファクトリーが例外を投げる既存テストでは、閉じた ImmutableArray の戻り値まで検査できると PURE003 から PURE002 に変わる。ImmutableList は引き続き PURE003。時計に変更した反例ではどちらも PURE001。

## 同じ環境で測る

Linux で .NET SDK 10.0.405 と 11.0.101、dotnet-coverage 18.12.0 を使用。候補版をチェックアウトしたリポジトリの products/Purity から実行する。信頼できる両パッケージのパスと、Immutability 1.1.0 に含まれる Immutive.Immutability.Analyzers.dll のパスを指定する。比較した DLL の SHA-256 は `0c007d5bef2d8a497cc202764a881c15a1e34e7a4f56b812980d7219215736c5`。results に新しいディレクトリの絶対パス、experiments にこの記録のルートを指定する。

```sh
DOTNET_PROCESSOR_COUNT=4 NuGetAudit=false python3 -B eng/quality.py --package "$candidate" --baseline "$baseline" --companion "$fixed" --out "$results"
cd "$experiments"
python3 -B compare_results.py "$results"
python3 -B populations.py "$results" > populations.ja.md
python3 -B initializers/compare.py "$results/baseline-census.json" "$results/census.json" > initializers/results.txt
```

起動順、マシン負荷、復元やキャッシュの影響を受ける。時間とメモリはこの環境での観測値。全利用者に対する性能の保証や、任意のコードでの見逃し率・誤検出率を示す試験ではない。

## main への統合時の再検査

[統合時の集計](integration.ja.md)は上の比較と別に示す。[統合コミット](https://github.com/Immutive/Immutive/commit/f29bc331be91b3ae9111fe5ab8b65f1356b0a7705e4d85396596041a31ab3fa9)と同じソースツリー `d71d67e223c71479e507230ad6ec468d88c98353787122be6faca22adcf6ffa0` で同じ Field プログラムに両パッケージを渡した。4製品の入力中、ValueStack.cs と ValueArray.cs のハッシュが変わり、後者の `ValueArray<T>.ComputeHash()` が1件増えた。両版でこの1件が PURE003。ファイル、署名、戻り値、診断 ID の組と出現数を比べ、他に増減はなかった。1,969件での未確認は1,940→1,939件。両版で挿入した副作用68件を検出し、候補版は更新後の ValueCollections との実行試験も .NET 10 と 11 で成功した。この入力でビルド時間を測り直してはいない。

統合コミットの products/Purity から、次のように集計できる。ここでも2つのパッケージには上記と同じファイルを使う。

```sh
mkdir -p "$integration"
dotnet run --project tests/Field -c Release -- --census "$integration/census.json" --package "$candidate"
dotnet run --project tests/Field -c Release --no-build -- --census "$integration/baseline-census.json" --package "$baseline"
python3 -B "$experiments/populations.py" "$integration"
```
