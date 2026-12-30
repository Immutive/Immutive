# [#486](https://github.com/Immutive/Immutive/issues/486)　実装で使う数値比較と字下げの検証

## 選定

beta.7 の製品全体の調査では 1,968 件中 1,944 件が PURE003 だった。そのうち 1,463 件はシグネチャまたは動的な呼び先が、469 件は型初期化が最初の障害だった。型初期化の 469 件からインスタンスメソッドを除くと 93 件、さらにジェネリック型に属するものを除くと 71 件、ジェネリックメソッドも除くと 65 件となる。そこからスカラー以外の入力を除くと 5 件、スカラー以外の戻り値も除くと 0 件となる。これは beta.7 の `Methods[].Features` にある `instance`、`generic-owner`、`generic-method`、`non-scalar-input`、`non-scalar-result` を順に除いた数である。型初期化を一律に許可すると静的フィールドの初期化による外部状態の読み書きを見落とす。これだけで解決する件数も分からない。

そこで、メソッド本体まで進んでから未確認になった 12 件から、呼び先のシグネチャを限定できる 5 件を選んだ。実装の変更、AssumePure の追加、集計の除外は行っていない。

| 製品と元の行 | 対象 | beta.7 | 開発中の候補 |
|---|---|---|---|
| ValueCollections の FloatingPointComparers.cs 27、34 行 | DoubleComparer、SingleComparer の Equals | PURE003 | 2 件とも診断なし |
| 同 29、36 行 | DoubleComparer、SingleComparer の GetHashCode | PURE003 | 2 件とも診断なし |
| StructuralView の StructuredReportWriter.cs 12 行 | Indent | PURE003 | PURE002 |

表は [local.json](local.json) に記録した、該当する式を取り出した試験の結果である。製品全体の判定は別に採取する census を参照する。5 件のうち診断なしは 4 件で、全体に対する割合は小さい。Indent では引数によって例外が発生する。

## 検査の境界

- 対象は組み込みの float と double の同じ型を受け取る Equals と、引数なしの GetHashCode。object を受け取る Equals、IEquatable 経由、Nullable のハッシュ、文字列のハッシュ、任意の同名メソッドはこの規則で信用しない。ValueCollections の比較器はハッシュを取る前に NaN を正規化している。ハッシュ値の永続化やランタイム間の一致は保証しない。
- 文字列の反復は `new string(char, int)` に限定した。名前付き引数は仮引数の位置で扱う。回数が定数の 0 以上 0x3FFFFFDF 以下でなければ PURE002 を報告する。上限は CoreCLR の String.MaxLength に合わせた。上限以内でもメモリが足りなければ失敗し得る。巨大な割り当ては試験していない。
- 検査対象の式の引数やレシーバーは通常どおり走査する。型初期化、仮想呼び出し、インターフェイスの一般規則は変えていない。製品側の tests/Contracts/FrameworkValues.cs に 28 ケースを追加した。隔離した試験で変更前は float の Equals で PURE003、変更後は net10.0 と net11.0 のそれぞれでこのファイルの 184 ケースが通った。

## 再現

Python 3、.NET SDK 10.0.405 と 11.0.101、両ランタイムの言語・地域設定が必要となる。信頼できるローカルの nupkg または解析器 DLL を指定する。外部のパッケージフィードは使わない。

```sh
python3 -B replay.py /path/to/checkout/products \
  /path/to/Immutive.Purity.1.0.0-beta.7.nupkg \
  /path/to/Immutive.Purity.1.0.0-beta.8.nupkg \
  /tmp/purity-field.json
```

スクリプトは一時ディレクトリに FloatingPointComparers.cs 全文と Indent の宣言行をコピーする。後者は同じシグネチャの抽象メソッドを持つ試験用クラスを継承する。診断用のコンパイルではコピーにだけ Pure を付け、さらに比較の引数、ハッシュ計算のレシーバー、文字数を Environment.TickCount に依存させた対照例も検査する。両バージョン、両 SDK で対照例の 5 件すべてに PURE001 が必要である。結果が異なる場合は処理を失敗させる。

実行時の確認では同じ元コードを使う。各ランタイムの各解析器用プロセスで InvariantCulture、fr-FR、tr-TR の 3 条件を試した。各条件につき float と double それぞれ 10 値の全順序対、合計 200 組で、直接の Equals と比較器の判定を「数値が等しいか、両方とも NaN」と照合した。正負のゼロ、負の有限値、非正規化数、最大値、正負の無限大、符号やペイロードが異なる NaN も含む。等しい値の比較器ハッシュが等しいことと、直接のハッシュが同じプロセス内でカルチャに依存しないことも確認した。実測した正の無限大と NaN のハッシュは衝突する。ハッシュ単独で等価性を判定することはできない。

Indent は 0 段と 2 段の出力を確認し、−1 段と int.MaxValue 段で ArgumentOutOfRangeException の引数名が count になることを確認した。後者は既定の unchecked で 2 倍すると −2 になる。checked の場合はその手前でオーバーフローし得る。古い .NET Framework、異なる CPU、すべての NaN ビット列、各国の全カルチャは未確認である。

[local.json](local.json) は beta.7 のパッケージと開発途中のローカル DLL を使った予備試験である。ファイル先頭の SHA-256 は読み込んだ解析器本体と入力ソースを識別する。製品パッケージを使った再測定では解析器のハッシュが変わる。

## パッケージによる再試験

[packaged.json](packaged.json) は beta.7 と beta.8 の nupkg から取り出した解析器で同じ式と反例を調べた結果。両 SDK の5件すべてで事前の分類と一致し、時計を仕込んだ各5件は PURE001 になった。4製品の通常メソッド全件を再解析した[比較表](../methods.csv)でも、この5件だけに変更があった。
