# Immutive.Purity　属性と診断の早見表

[English](API.md) ・ [導入と最初の検査](README.ja.md) ・ [実行例と対応範囲](Guide.ja.md)

## 検査する範囲を選ぶ

`using Immutive.Purity;` で次の5つの属性を使用できます。ソース生成器がコンパイルごとに生成する `internal` 型です。他の名前空間の同名属性は検査を有効にしません。

| 属性 | 指定先 | 効果 |
|---|---|---|
| `[Pure]` | 通常メソッド、ラムダ、インスタンスコンストラクター、プロパティ、getter、クラス、構造体 | 指定した計算と、たどれる呼び出し先を調べます。属性だけで呼び出し先を信頼することはありません。 |
| `[Impure]` | メソッド、インスタンスコンストラクター、プロパティ、getter、クラス、構造体など | 入出力など、副作用を許す境界です。検査対象からその境界を呼ぶと PURE001 です。 |
| `[assembly: PureByDefault]` | アセンブリ | 通常メソッド、主コンストラクターを含むインスタンスコンストラクター、実装のある getter を原則として検査します。 |
| `[assembly: AssumePure(...)]` | 利用側アセンブリ | 利用者が確認した外部静的メソッドの1つのオーバーロードを信頼します。 |
| `[assembly: AssumePureWhen(...)]` | 利用側アセンブリ | 1つまたは2つの引数が指定の値を取ると確認できた呼び出しだけを信頼します。 |

- `[Pure]` と `[Impure]` は、メンバー、直接宣言した型、アセンブリの既定値の順に適用します。getter では getter 自身の指定がプロパティより優先されます。同じ宣言で両方を指定すると PURE006 です。
- 型の指定は partial の各部分を含み、入れ子の型や継承先には引き継ぎません。自動 getter の単独検査には個別指定が必要です。読み出す側でも保存状態を調べます。
- トップレベル文、静的コンストラクター、setter、ローカル関数、ラムダ、生成コードは既定の独立した検査対象から外れます。呼び出し先として調べる場合があります。入出力を行う明示的な `Main` には `[Impure]` を指定します。

## 診断を読んで直す

| ID | 通常 | PureByDefault | 意味と対応 |
|---|---|---|---|
| PURE001 | 警告 | エラー | `[Impure]` の呼び出し、可変の静的フィールドや自動プロパティ、時計へのアクセス、コンソール出力、呼び出し側の配列の更新などがあります。必要な時点の値を引数にし、書き込みは呼び出し側に移します。 |
| PURE002 | 情報 | 情報 | 明示的な throw、算術例外、null 参照などで計算が中断する場合があります。int 同士の積は `checked((long)p * q)` で乗算前に拡張します。`checked((long)(p * q))` は拡張の前にあふれる可能性があります。 |
| PURE003 | 警告 | エラー | 純粋性を確認できません。表示されたシグネチャ、呼び出し先、演算を確認します。`HashCode.Combine(x)` などの外部呼び出しは未確認です。 |
| PURE004 | 警告 | エラー | 信頼宣言を適用できません。メソッドの引数型と順序、条件の引数名と値の型、宣言の重複を確認します。 |
| PURE005 | 情報 | 情報 | この呼び出しは利用者の信頼宣言に依存しています。関連箇所から宣言に戻り、実装が契約を守るか確認します。 |
| PURE006 | エラー | エラー | 同じ宣言に `[Pure]` と `[Impure]` があります。片方を外します。 |

`.editorconfig` の個別設定で重大度を変更できます。[段階的な導入](README.ja.md#何をビルドエラーにするか)では未確認と例外の可能性を提案に残せます。両方ともビルドで止めるには、代わりに次の設定を使います。

```ini
[*.cs]
dotnet_diagnostic.PURE001.severity = error
dotnet_diagnostic.PURE002.severity = error
dotnet_diagnostic.PURE003.severity = error
dotnet_diagnostic.PURE004.severity = error
```

信頼宣言に依存する呼び出しも止めるには `dotnet_diagnostic.PURE005.severity = error` を追加します。情報レベルの診断は端末に出ないことがあります。

### 複数の問題がある場合

検査対象のメンバーやラムダごとに PURE001、PURE003、PURE002 の優先順で主診断を1件報告します。PURE004 は未使用の宣言にも出ます。PURE005 は検査でたどった信頼宣言の使用箇所ごとに別途出ます。

PURE001 では主位置に加え、別の副作用を重複を除いて最大16か所、Roslyn の `Diagnostic.AdditionalLocations` に記録します。端末で主位置しか見えないときは、プロジェクトのディレクトリで `dotnet build --no-incremental -p:ErrorLog=purity.sarif%2Cversion=2.1` を実行し、`purity.sarif` の `relatedLocations` を確認します。修正後に再ビルドしてください。

### 例外をどう扱うか

例外を許す計算では PURE002 を情報のままにできます。Purity は実行時に例外を捕捉したり、再送出したりしません。元の例外とスタックトレースを呼び出し側で確認できます。

Roslyn の修正機能が使える環境では、`checked((long)(p * q))` のように int の積・和・差を long に明示変換する箇所で、計算前に long に広げる修正を選べます。従来のあふれ例外を必要とする場合は適用しません。個別にプレビューしてください。

符号付き整数の除算では、ゼロを除外しても `MinValue / -1` が残ります。除算と剰余では、同じ int または long 引数が正のときだけ計算する `q > 0 && p / q <= limit`、`q > 0 ? p / q : 0` や、最後の return の直前にある `if (q <= 0) return false;` を判別できます。正でないときに何を返すかは業務規則に合わせます。負の除数も使う場合は、例えば `q != 0 && q != -1` で危険な2値を除外した経路も判別できます。複雑な事前判定では PURE002 が残ることがあります。

## 外部実装の信頼を限定する

[別の DLL の例](Guide.ja.md#別の-dll-の処理を条件付きで信頼する) では、利用側の `App/Program.cs` と外部の `Vendor/Rules.cs` を照合します。通常のビルドで DLL しか見えない場合、実装を検査できなかった呼び出しは PURE003 です。値を引数で渡せる場合は、まず計算の外で取得することを検討してください。

`AssumePure` と `AssumePureWhen` のコンストラクター引数は共通です。

| 引数 | 指定する値 |
|---|---|
| `Type declaringType` | 外部メソッドを宣言した公開非ジェネリック型 |
| `string methodName` | 公開静的な通常の非ジェネリックメソッドの名前 |
| `params Type[] parameterTypes` | すべての引数型を宣言順に指定。引数がない場合にだけ省略可 |

引数と戻り値は値渡しのスカラーに限ります。対応するのは `bool`、符号付き・符号なしの8～64ビット整数、`char`、`float`、`double`、`decimal`、`string`、列挙型です。自分のソース、.NET 中核ライブラリ、明示された `[Impure]` 境界の検査を上書きする用途には使えません。

| 名前付き引数 | 対象 | 指定する値 |
|---|---|---|
| `string WhenParameter` と `object Is` | AssumePureWhen で必須 | パラメーターの正確な名前と同じ型の非 null 定数 |
| `string AndParameter` と `object AndIs` | AssumePureWhen で任意 | 同時に成立させる別のパラメーター名と定数。2つを一緒に指定 |
| `string ModuleVersionId` | 両方で任意 | 検討した実装 DLL のモジュール ID を GUID 文字列で指定 |

**条件値に使える型** は `bool`、`byte`、`sbyte`、`short`、`ushort`、`int`、`uint`、`long`、`ulong`、`char`、`string`、列挙型です。例えば `byte` には `Is = (byte)1` を指定します。`Is = 1` は `int` なので一致しません。`float`、`double`、`decimal` は条件値に使えません。

価格と税率の組が `(100, 8)` の場合にだけ、次のように信頼します。`examples/ExternalRules/App/Program.cs` で `using Immutive.Purity;` と `using Vendor;` の後にある `Pricing.Tax` の無条件の宣言を置き換えます。

```csharp
[assembly: AssumePureWhen(typeof(Pricing), nameof(Pricing.Tax), typeof(int), typeof(int),
    WhenParameter = "price", Is = 100, AndParameter = "rate", AndIs = 8)]
```

同じ引数名の組で属性を繰り返すと別の候補を追加できます。`(200, 10)` を追加しても `(100, 10)` は対象外です。条件の重複、引数名の組の不一致、無条件宣言との混在はそのオーバーロードの宣言全体を無効にします。

**外部の本体と初期化は利用者が確認します。** 信頼宣言の適用中も引数を検査し、例外は伝播します。モジュール ID は署名ではありません。参照 DLL と実際に配布される DLL を照合し、依存先の更新時に再確認してください。
