## 外部 C# の構文集計と意味解析

[#626 の計測計画](https://github.com/Immutive/Immutive/issues/626#issuecomment-8272848763) で挙げた [#507](https://github.com/Immutive/Immutive/issues/507)、[#501](https://github.com/Immutive/Immutive/issues/501)、[#502](https://github.com/Immutive/Immutive/issues/502) の固定版で、先にプロジェクトの選び方と除外条件を定めた。2アプリは [予備試験の第一親と tree](https://github.com/Immutive/Immutive/blob/997224102ddb065f99a1c780e356e7310c6b6af5ba05f1f5c5a8807ead300412/docs/experiments/oss-comparison/pins.csv) に一致する。

|対象と選定理由|全 .cs → 対象ディレクトリ → 選択|対象プロジェクト（該当ソースあり）|物理行|バイト|
|---|---|---:|---:|---:|
|[Math.NET](https://github.com/mathnet/mathnet-numerics/tree/84e9432bc1e8a6b2ae7acd32cda4175abeaeaed1) の src/Numerics、移動統計・配列・数値ループ|972 → 437 → 435|1 (1)|176,351|7,197,513|
|[Umbraco](https://github.com/umbraco/Umbraco-CMS/tree/86abc3528df6d54fe7d89bc295d6e931ccb5f0d0) の src、業務ロジック・DI・永続化|7,130 → 5,730 → 5,709|21 (18)|460,158|18,966,689|
|[PowerToys](https://github.com/microsoft/PowerToys/tree/e753ec51fbcb14fb307e7d371e98f45dd65e8f8c) の src/modules、ImageResizer の CLI・UI と OS 境界|3,943 → 3,204 → 2,618|105 (105)|285,510|10,319,411|

3集合の合計は 922,019 行。単一のアプリや依存関係を閉じた100万行の解析は未確認。物理行にコメント・空行と改行のない最終行を含める。最寄りの csproj の配下から通常の .cs をパスごとに1件取り、生成名・先頭の生成表示・テスト等のディレクトリやプロジェクト名・単純な Compile Remove 等を除く。Math.NET の Amos 2件、Umbraco の他者由来3件と EF プロバイダーの移行コード18件も除外。PowerToys はプロジェクト名489件（generator を含む実用品 ValueGenerator も落ちる）、生成84件、項目設定9件、外部由来と例示2件、プロジェクト外2件を除外した。手書き・製品用を完全に識別する判定ではない。

- Math.NET は SDK 8.0.100 / feature、net8.0・net6.0・net48・netstandard2.0、C# 7.3、nullable 無効。Umbraco は SDK 10.0.100 / latestFeature、net10.0、nullable と暗黙 using 有効。PowerToys は root global.json なし、CsWinRT の net10.0-windows10.0.26100.0、Windows 最低 10.0.19041.0、win-x64 / arm64。12件は言語版 preview、nullable の明記は有効41・無効3。Windows、VS、実画像や GUI での検証は従来通り保留。
- 直書きされた PackageReference Include の異なる名前は順に 2・62・77。ルートや import 由来の追加、条件判定、版・実体・推移依存の解決はしていない。各ルートの MIT 表示と Umbraco の NOTICES.txt、PowerToys の NOTICE.md、Math.NET の CERN や Garrappa、ImageResizer の Brice Lambson など個別の表示を維持。外部パッケージや素材の利用・配布判断は含めない。対象の csproj は XML として読み、MSBuild での評価、復元、プロジェクトのビルド、対象コードの実行、上流への投稿や素材の配布は行わない。

### 追試

Linux、Git 2.56.1、Python 3.12.14、SDK 10.0.405。実験の corpus ディレクトリから実行する。解析対象を SDK のソース自動取込から分離するため、WORK はリポジトリ外の空の一時ディレクトリにする。prepare.py は Git blob から許諾表示と該当ソースのみを展開する。集計側は読み込んだ各ファイルの小文字 SHA-256、空白2個、リポジトリからの相対パス（/ 区切り）、LF の行をパス昇順で UTF-8 に連結した SHA-256 を固定値と照合してから、そのバイト配列だけを解析する。

~~~bash
set -eu
dotnet build -c Release
WORK=$(mktemp -d /tmp/oss626.XXXXXXXX)
printf '%s\n' "$WORK"
while read -r name repo ref; do
    git init --bare --object-format=sha1 "$WORK/$name"
    git -C "$WORK/$name" fetch --depth=1 --no-tags "https://github.com/$repo.git" "$ref"
    python3 -B prepare.py "$name" "$WORK/$name" "$WORK/source"
done <<'PINS'
mathnet mathnet/mathnet-numerics 84e9432bc1e8a6b2ae7acd32cda4175abeaeaed1
umbraco umbraco/Umbraco-CMS 86abc3528df6d54fe7d89bc295d6e931ccb5f0d0
powertoys microsoft/PowerToys e753ec51fbcb14fb307e7d371e98f45dd65e8f8c
PINS
for round in 1 2 3 4 5; do
  for name in mathnet umbraco powertoys; do
    DOTNET_PROCESSOR_COUNT=1 timeout 600s dotnet bin/Release/net10.0/Corpus.dll "$WORK/source" --sources "$name"
  done
done
~~~

### 対象の数え方

C# 14、通常ソース、事前定義シンボルなし、ドキュメントコメントは Parse。解析器を Release で実行し、上流側の Debug/Release、checked、生成コード、暗黙 using 等は再現していない。ファイル自身の #define や #undef は有効で、#if の非選択部分は宣言・呼出し数に入らない。型解決、CFG、オーバーロード選択、型初期化や外部作用は未評価。

|対象|#if のあるファイル|通常メソッド（本体付き）|通常 static / 仮想等の印 / その他|コンストラクター|呼出し式|属性|
|---|---:|---:|---:|---:|---:|---:|
|Math.NET|5|6,087 (5,816)|2,816 / 1,907 / 1,364|467|18,163|362|
|Umbraco|13|15,735 (12,895)|2,761 / 5,697 / 7,277|3,747|56,255|8,531|
|PowerToys|41|10,012 (8,691)|3,515 / 1,539 / 4,958|1,295|39,828|3,841|

全 8,762 ファイルで構文エラー0件。MethodDeclarationSyntax 31,834 件（本体付き 27,402 件）を数えた。部分宣言を統合せず、ローカル関数、ラムダ、アクセス子、演算子、コンストラクターなどはこの分母に含めない。構文エラーがあれば、当該ファイルと回復中のメソッド数を残す。仮想等の印は interface 内、明示的実装、virtual・abstract・override のいずれか。残りを static の有無で分ける。この分類は呼出し先の確定を表さない。呼出し式はファイル全体の InvocationExpressionSyntax で nameof などを含み、暗黙の getter などを数えない。この構文集計だけでは意味の問いには全件 Unknown で、#626 の軽量解析や精度の目標の達成とは扱わない。

### 構文だけの費用

Linux x64、SDK 10.0.405 の Roslyn、共有ホストの上限は CPU 4 個相当・16 GiB。上記の構文集計を単独の Release 用試験プログラムから新規プロセスで実行。各回 Math.NET → Umbraco → PowerToys の順に直列で計5周、DOTNET_PROCESSOR_COUNT=1、各600秒まで。OS のファイルキャッシュは維持。全15回で同じ対象ごとの静的な集計値とハッシュが一致した。共有環境の同時負荷で CPU 制限がかかる試行もあったため、他実装との速度比較・予測には使わない。

|対象|準備 ms|構文 ms（範囲）|構文 CPU ms|構文割当 MiB|ピーク MiB|GC 後 MiB|
|---|---:|---:|---:|---:|---:|---:|
|Math.NET|282.3|7,126.0（1,623.5–24,761.1）|7,090.9|113.1|184.2|12.7|
|Umbraco|579.5|18,282.5（5,117.1–24,009.5）|16,720.0|308.0|232.6|20.5|
|PowerToys|771.5|12,014.4（2,858.9–35,687.8）|8,211.4|167.8|220.6|20.0|

ピークは各プロセス全体の最大ワーキングセットのうち最大値、他は各列の中央値。準備は .cs の列挙・読込・ハッシュ照合、構文は行数集計・解析・診断・ノード走査。対象の取得・展開、プロセス起動、最後の強制 GC や表示は両者に含まない。構文割当はこの区間の GC.GetTotalAllocatedBytes 差分。入力バイト配列と各ファイルの木を手放した後の GC.GetTotalMemory(true) はプロセス全体の管理メモリ量で、構文木や索引・要約を保持した費用は未測定。

固定ハッシュだけを自作の3ファイル用に置き換えた一時版で、構文エラー1件の回復、#if、BOM と CRLF、部分宣言および演算子やローカル関数を区別した。予想した宣言12件、本体8件、呼出し式6件、属性2件、Unknown 12件に一致した。ファイルの追加・改名・削除・同長の1バイト変更を別々に試し、4件とも結果の行を出す前に拒否した。

### Math.NET に対する意味の問い合わせ

上記の構文集計とは別に、同じ宣言を対象に [Roslyn で束縛して要約を取得](OssMethods.cs)した。435ファイルだけでは Airy、Bessel、Hankel に CS0103 が計29件ある。固定版から Amos の2ファイルを別ディレクトリに展開し、束縛のために加えた。2ファイルの宣言は選定の分母に含めない。C# 14、シンボルなし、通常の unchecked、.NET 10.0.16 の参照 DLL 167個、ライブラリ、Release、決定的な出力を指定する。構文集計と同じ方法で入力3組を検査する。コンパイルエラーがあれば中断。Roslyn がメモリ上に生成した実装画像と同じコンパイルのソースを個別に照会する。上流のビルド設定や配布 DLL との対応は未検証。対象のアセンブリをロードせず、生成器やビルド手続き、対象のメソッドを実行しない。

```bash
refs="$DOTNET_ROOT/packs/Microsoft.NETCore.App.Ref/10.0.16/ref/net10.0"
DOTNET_PROCESSOR_COUNT=1 dotnet bin/Release/net10.0/Corpus.dll "$WORK/source" --mathnet "$refs" > "$WORK/math.tsv"
sha256sum "$WORK/math.tsv"
```

- 通常の宣言6,087件、うち static 2,816件。非入れ子、非総称の型の、総称でない本体付き static メソッドから、現行の整数・述語・ヒープのいずれかで入口を表記できる候補を選択。属性、初期化子、実際の命令、完了可否では除外しない。候補は118件。ヒープ99、有限幅整数22、Int32 とアフィン各15、述語12、終了性3の計166照会。候補外には保証が無い。コードの複製をまとめていない。
- 初回（#655）に少なくとも1要約を得た宣言は C# で4件、IL で9件。双方で TFQMR の IsEven が数値型別に4件。IL のみで LinearRangeInt32 と4種類の Exchange が加わる。ソースの入口はそれぞれ配列初期化とタプル代入で止まる。通常 IL の81照会（51宣言）は最初の理由が型初期化。宣言型の初期化成功を外から仮定できる場合だけ、別枠の133照会で Euclid の IsEven、IsOdd、IsPowerOfTwo の int と long の6件を取得。無条件の成功には含めない。
- [独立な判定図の検査](MathNetChecks.cs)では14結果の真・偽・桁あふれを検査。偶奇の真は各半数、正の2のべきは符号ビットを除く各1ビットに対応する31個または63個。図を直接読み、個数だけの一致では済ませない。
- [ヒープの検査](MathNetHeapChecks.cs)では5要約を21入力で照合。LinearRangeInt32 は外部読書きなしを証明。引数が Int32 の最小値・最大値なら長さの計算が折り返し、新しい空配列を返す。0・最大値なら長さが負になり割当前に OverflowException。Exchange は流出なしを証明し、同一添字でも2回の読取りと書込みを観測した。二つ目の添字だけが範囲外になる例では書込みはない。有限の再生による確認と、全適格入力での作用の不在は別の保証。
- 実装画像の SHA-256 は `cfa23b035149aeab742f89202e316955cc770d6387a5f0f872335dc8f310522a`。初回の465行とヘッダーの TSV は `9c2e3e615d7196dde698660886201239b06c6a5cd1dafe157c377a4e130e8a32`。時間とメモリは標準エラーに出す。初回の版の1回の測定は画像生成まで105.0秒、全体108.4秒、プロセスのピーク約430 MiB、管理ヒープへの総割当約624 MiB。上流の実ビルド時間や定常時の費用は未測定。参照集合を空にした場合と、追加の Amos の1バイトを変えた場合は照会前に棄却した。Umbraco と PowerToys の意味照会は未評価。

### Math.NET の編集

配列初期化と for 文の追加後、同じ118候補で C# の完了が4件から5件になった。C# で LinearRangeInt32(int,int) についても外部の読書きなしが得られ、実装 IL と別に5入力を再生した。3引数の同名メソッドは別の未対応演算で止まる。4種類の Exchange のタプル代入も未対応。通常 IL 9件、初期化を仮定して追加6件と画像のハッシュは変わらない。更新版の TSV は `c87ce1dec6d5db092df300582446b594f3e8dff8fe29ba48dc457ab95655a0e1`。

上記の `--mathnet` を `--mathnet-edits` に替えると、同じ照会の後、メモリ上で Generate.cs の末尾に改行を追加した場合と、上昇列を作る右辺の + を - にした場合を独立に測る。宣言と候補集合が不変なので、C# のヒープ候補99件を前回と同じ名前で問い合わせた。[全再計算との比較](MathNetEdits.cs)では全件の成否、理由、モデル、前提、依存の集合を照合。完了1件については作用と具体評価も照合した。前者のみ同じ変換が返った。後者は外部の読書きなしという保証が変わらない一方、引数 (3,5) で生成される末尾の値は5から1になった。

|変更|更新 ms / 全件 ms|更新時 / 全件の総割当 MiB|更新時の同一変換 / 照会|
|---|---:|---:|---:|
|改行追加|12,831 / 52,110|201 / 207|1 / 99|
|加算から減算|5,175 / 4,373|208 / 201|0 / 99|

Linux x64、SDK 10.0.405、共有ホストで各1回。改行では全件、減算では更新を先に測った。変更済みコンパイルの生成後からセッションの構築・診断・再束縛と要約取得までを含む。時間外に照合する。更新側は先に実施した整数述語の候補4件も保持し、保持数は5件と全件側の1件で異なる。プロセス全体の管理ヒープへの割当を含めた。後者では更新の方が遅かった。編集によって効果が異なり、再利用件数が少ないと診断の費用を回収しにくい。反復・環境の分離を伴う比較や製品上の応答時間は未確認。

インスタンス呼出しの対応後も、この測定では同じ static の候補を使う。更新版の465行で成否・完了した結果を照合した。未対応理由の文言が16行で変わり、TSV の SHA-256 は `cda8ed72c101a72e04cae56b7009daa0d1ffafe9a46965c67acc4773b7fab451`。インスタンス入口の別集合は [SDK の測定](../heap.ja.md#sdk-の二つの分母)を参照。

## 同じプロパティをソースと実装で調べる

[選定条件](https://github.com/Immutive/Immutive/issues/626#issuecomment-8291255752)と上の Math.NET の固定入力を使う。静的メソッド118件は別の選定として維持する。再現には同じ `WORK` と `refs` を使う。

```sh
DOTNET_PROCESSOR_COUNT=1 dotnet bin/Release/net10.0/Corpus.dll "$WORK/source" --mathnet-getters "$refs" > "$WORK/math-getters.tsv"
```

[測定](MathNetGetters.cs)は Release の実装画像の SHA-256 を再確認し、[SDK の7画像と同じ選定](HeapGetterScope.cs)を使う。得られたプロパティが計測対象のソースにあることを Roslyn でも確認する。補助ファイルだけの宣言や対応先のない宣言は除く。今回は除外0件、345件をそれぞれ同じ選択子で C# と実装 IL に問い合わせた。データ行のトークンは両側を対応させるために使う。C# の根拠はソースにある。

[自動実装に対応する前の版](https://github.com/Immutive/Immutive/blob/f583c127f670acac3dbb1d38dc0a5591f726ea0642bf9f6d73538c4ceac302b6/docs/experiments/program-semantics/heap.ja.md#抽象クラスの非仮想宣言を解析する)では、既定で C# 26件、実装 IL 61件、両者で26件。実装 IL に初期化の仮定を加えると更に1件。各翻訳で外部書込みと新規物体の流出を排除した。経路を得たのは C# 25件、実装 IL 61件（前提付き1件を含む）。同じ件数の保証から実装間の等価性は導けない。

当時の実装 IL だけで翻訳できた36件について原本を確認した。32件は自動実装（int 18件、bool 14件）、4件は別の自動実装プロパティを読む式形式。NelderMeadSimplex.MaximumIterations は型初期化の前提を要する。実装 IL の未確認283件のうち181件が Double、19件が Double 配列で止まった。SDK で多かった SyntaxToken とは異なる制約である。この選定から OSS 一般の成功率は推定しない。

[ソースの自動実装プロパティを読む](../heap.ja.md#ソースの自動実装プロパティを読む)変更の前後で、同じ345件についてトークン、選択子、モデルを照合した。

|入力|既定で翻訳|初期化の仮定で追加|読取り経路を特定（前提付きも含む）|
|---|---:|---:|---:|
|変更前の C#|26|0|25|
|変更後の C#|61|0|60|
|実装 IL（前後共通）|61|1|61|

C# で増えた35件は自動実装の int 17件、bool 14件と、委譲する4件。既存の成功分と IL 全行の出力は変わらない。C# で未確認のまま停止理由が変わった102件は増加分に含めない。NelderMeadSimplex.MaximumIterations の C# は引き続き未確認。

両方の既定で翻訳できた61件は同じ宣言。両方で外部書込みと新規物体の流出を排除した。Permutation.Dimension は配列長を返し、両方で読取り経路が未確認。残り60件は戻り型、戻り値の由来、順序付きの読取り、各検査の対象経路と型、失敗までに済む読取り数が一致した。ソース位置と IL オフセットは比較しない。全観測での実装間の等価性は未確認。

具体例では GaussKronrodRule.Order が読む _gaussKronrodPoint に、Order が15で SecondOrder が7の物体を置く。両モデルとも2回読んで15を返し、値は2番目の場所に依存する。途中の参照が null なら1回、受け手が null なら0回の読取りで NullReferenceException になる。これは型付き入力での要約の評価であり、この入力に実際の構築手順で到達できるかは検査していない。

### 値型で止まった読取りの内訳

[測定条件](https://github.com/Immutive/Immutive/issues/626#issuecomment-8291565488)に従い、同じ TSV の ImplementationIL 行を最初の停止理由で分けた。実装画像をロードせず、トークンで MethodDef を引き、以下の順で絞った。数は各列で左の列の内数。

|型|この型で停止|この型を返す署名|同じ型のフィールドを直接返す|ソースの格納場所と対応|うち自動実装の格納場所|
|---|---:|---:|---:|---:|---:|
|Double|181|178|133|133|61|
|Double 配列|19|17|8|8|7|

- 型の符号列を T とする。Double は 0D、一次元のゼロ始まり配列は 1D 0D。メソッド署名が 20 00 T であることを確認し、本体全体が ldarg.0, ldfld, ret のものを調べる。ldfld がその宣言型の非静的 FieldDef で、署名が 06 T の場合だけ数える。例えば 060003DD DescriptiveStatistics.Mean は 040000E1 を読む。060001E3 Polynomial.Degree は途中で配列型を要するが戻りは Int32。
- 同じ宣言型で同じメタデータ名の非静的フィールドが一意で、型がプロパティと一致するかを Roslyn で照合した。さらに暗黙かつ AssociatedSymbol がそのプロパティの場合を右端に示す。全件がこの対応を持つと仮定しない。
- [SDK の getter](../heap.ja.md#標準型の参照先と全画像のプロパティ)では、未確認3,762件のうち SyntaxToken で止まった375件中366件で最後の2命令が SyntaxToken の newobj（0A001D41）と ret。ImmutableArray で止まった272件には、上記の直接返却の条件を満たす183件がある。宣言型が抽象クラスのものはそのうち35件。ジェネリック引数を含む型の符号列は同一モジュール内で比較した。

いずれも候補の分類。初期化、実装の束縛、浮動小数点の観測、構造体の内部参照を含む値のコピーの扱いは別の検査を要する。翻訳の成功には含めない。

### 数値を返す経路と実際の値を分ける

[測定条件](https://github.com/Immutive/Immutive/issues/626#issuecomment-8291784728)と上の `--mathnet-getters` を用い、同じ版の345件で [Double 読取りの観測](../heap.ja.md#数値を解釈せず格納場所をたどる)を追加した。選定、初期化の条件、出力行の意味は変えない。

|入力|既定で翻訳|初期化の仮定で追加|読取り経路を特定（前提付きも含む）|
|---|---:|---:|---:|
|C#|61 → 191|0|60 → 190|
|実装 IL|61 → 192|1 → 5|61 → 196|

- IL は事前に挙げた133件が既定129件、初期化を仮定して追加4件に分かれた。後者は Bucket の3件と NelderMeadSimplex の1件。さらに GaussLegendreRule の IntervalBegin と IntervalEnd の2件では、別の getter を通して異なる格納場所を読み取る。従って IL の増分は既定131件、前提付き追加4件。両端の経路と途中で失敗する例は [検査に含めた](MathNetGetters.cs)。
- C# の増分は130件。IL のみ既定で翻訳した RunningWeightedStatistics.TotalWeight は DataMember 属性を持つ _w1 を読む。C# は属性付きフィールドを未確認とし、IL では実装の命令とフィールド情報を検査する。差があることから両者の実行結果が異なるとは言えない。
- 既定で両方が翻訳した191件のうち190件で戻りの由来と順序付きの経路を照合できた。Permutation.Dimension は引き続き経路を特定できない。旧成功分の出力は不変。増加分とは別に、未確認理由が C# 42件、IL 41件で変わった。
- 前提付きも含めて IL で未確認の148件では、最初に止まる理由が Int64 で25件、Double 配列で20件、Vector の総称型で15件、ldc.r8 と Matrix の総称型で各14件。新たに数値の演算や比較が可能になった例は0件。数値としての等価性や具体値の取得には別の意味モデルを要する。

## 書込みの不在に必要な転送条件を絞る

[事前の条件](https://github.com/Immutive/Immutive/issues/626#issuecomment-8295576587)。#692 の[同じ固定8画像](https://github.com/Immutive/Immutive/blob/bb985277d53982b7736a704ad144549f68e3148a30c0d63466d5290ee0083bd0/docs/experiments/program-semantics/heap.ja.md#8画像での比較)、通常の展開、各入口の作業上限2,000。集計元は main [163948fc](https://github.com/Immutive/Immutive/commit/163948fcce24c456b04f43e7505e10922c58a152cc10a5c5c483cd307dfd9717) で、#692 からこの解析の変更はない。全体では書込みの不在が未確認で、既知部の全命令に書込み候補がなく、保留した転送での無書込みだけを仮定すれば不在を保証できる22,183入口を選んだ。未完の問い合わせや、需要に応じて切った既知の辺は含めない。

[検査](StorageObligations.cs)では各位置の命令とオペランドを元の本体で再照合する。位置は固定した画像、呼出し元 MethodDef、IL オフセットの組。1つの入口から同じ位置に複数回到達し得ても、その位置は一度だけ数える。各位置に必要なのは毎回の実行での無書込みであり、同じ参照番号でもその処理や受け手が各回で同じとは限らない。

|区分|メタデータから読み取った形|
|---|---|
|L|直接先の MethodSpec が画像内の MethodDef を指すか、MemberRef の親または親の総称型の定義が画像内の TypeDef。後者は継承、署名、仮想選択などの照合前。|
|V|既に仮想選択として保留した MethodDef、または MethodSpec が仮想 MethodDef を指し callvirt で呼ぶ位置。|
|X|MemberRef の親か親の総称型が TypeRef で、入れ子をたどった宣言の参照スコープが AssemblyRef。外部参照があっても実装を確認したことにはならない。|
|O|それ以外。間接転送、実行時の処理、constrained.、分類していない親など。|

これは根拠を探す場所の区別で、実行可能性、型の実体化、実装の一意性、外部作用の判定を含まない。L の MemberRef でも実装が別の画像にある可能性があり、X でも別の根拠で実装を確かめられる場合がある。

### 位置と問の分母

|区分|静的位置|入口との組|その区分を含む問|その区分だけの問|1位置だけでその区分の問|
|---|---:|---:|---:|---:|---:|
|L|12,092|12,696|6,478|4,362|3,352|
|V|8,327|12,805|6,256|3,919|3,338|
|X|31,322|50,054|13,750|9,743|5,390|
|O|101|343|87|6|3|

51,842位置、延べ75,898組。「含む」は重複する。1種類だけなら18,030問で、残る4,153問は複数の種類を必要とする。同一の既知部と保留位置を保つ限り、種類集合 S の全位置に無書込みの仮定を追加して残る条件を尽くせるのは、その入口の全位置が S に入る場合に限る。「その区分だけ」は、他の位置の条件を変えずに1種類の仮定だけを満たせたときに、この規則で保証へ進め得る上限。仮定は未検証であり、保証した問には数えない。実装を実際に展開すると新たな作用候補や転送が現れる可能性がある。経路条件で到達不能を示せる場合や、既知部から別の近似に変更する場合の上限でもない。

|画像|問|1位置だけ|L だけ|V だけ|X だけ|O だけ|混合|
|---|---:|---:|---:|---:|---:|---:|---:|
|Math.NET Numerics|2,897|987|729|3|1,628|3|534|
|Roslyn Common|4,704|2,461|1,195|721|1,780|1|1,007|
|Roslyn CSharp|8,228|5,454|1,658|2,700|2,412|0|1,458|
|MSBuild|3,353|1,560|622|271|1,808|0|652|
|Spectre.Console|541|257|54|24|286|1|176|
|NuGet.Packaging|667|275|11|47|508|1|100|
|NuGet.Protocol|1,117|747|29|69|908|0|111|
|Newtonsoft.Json|676|342|64|84|413|0|115|
|合計|22,183|12,083|4,362|3,919|9,743|6|4,153|

- 7,672位置は複数入口に現れる。最多の Roslyn CSharp 06008ECD のオフセット18（V）は281入口から参照され、そこで仮定を満たせば位置の条件を尽くせるのは3入口。06003534 のオフセット4（X）は227入口すべてで単独だった。出現頻度だけで次の作業を選ばない。
- 同じ画像内の種別・参照番号・命令だけでまとめると12,358問が1組で済むように見える。実際には12,083問だけが1位置で、275問には複数の位置がある。受け手や引数の条件を共有できるかは別に示す。V には final や封印型などで候補が1つの可能性もある。MemberRef 経由の仮想転送は V に限られない。
- L の1位置だけの3,352問では、MemberRef の親が総称型でその定義が TypeDef のものが2,949問。このうち call 563問と newobj 179問の計742問は全8画像にある。残る2,207問は callvirt。MethodSpec が MethodDef を直接参照し V に入らない374問（call 367、callvirt 7）も8画像すべてにある。残り29問は MethodSpec が MemberRef を通る。
- X だけの9,743問を改善するには、外部実装を照合するか、効果に関する明示的な契約と適用条件が要る。引数や初期化の仮定を無条件に共有できない。入力画像だけでたどれる可能性のある L からは、まず宣言を MethodDef まで直接たどれる374問で、型引数が違っても成立する性質と、具体化に依存する性質を分けて検査できる。個別のライブラリのメソッド名で契約を仮定する必要はない。

### 追試の手順

[固定ソース](#追試)を用意してこの調査ブランチの corpus で実行する。比較用の demand は #692 の既存の TSV でもよい。対象画像のコードは実行しない。

```bash
dotnet build -c Release
refs="$DOTNET_ROOT/packs/Microsoft.NETCore.App.Ref/10.0.16/ref/net10.0"
sdk="$DOTNET_ROOT/sdk/10.0.405"
out="$(mktemp -d)"
export DOTNET_PROCESSOR_COUNT=1
dotnet bin/Release/net10.0/Corpus.dll "$WORK/source" --storage-obligations "$refs" "$sdk" > "$out/positions.tsv"
sha256sum "$out/positions.tsv"
# 0db67570c0fb0e0184079fe0468344232df55146dbc62b149e825691ab4bf7fe
dotnet bin/Release/net10.0/Corpus.dll "$WORK/source" --storage-demand "$refs" "$sdk" > "$out/demand.tsv"
python3 -B check_obligations.py "$out/positions.tsv" "$out/demand.tsv"
```

[集計](check_obligations.py)で #692 の通常版・予算2,000 の flat-write-reason が gap の画像と入口トークンの集合に一致することを確認した。別途、画像と入口を一意に並べた結果のバイト一致と、画像・呼出し元・オフセットでの位置数、区分の単独・混合の集計を照合した。
