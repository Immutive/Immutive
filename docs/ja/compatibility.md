# 対応環境

[English](../en/compatibility.md) · [パッケージの利用](package.md) · [API契約](api.md)

## パッケージのアセットと検証

パッケージには`netstandard2.0`と`net10.0`のランタイムアセンブリを含めます。NuGetが利用側のプロジェクトに適合するアセットを選択します。

| 利用環境 | 選択するアセット | CIでの検証 |
| --- | --- | --- |
| .NET 10 | `net10.0` | 契約テスト、カバレッジ、独立したパッケージ利用コード |
| .NET Framework 4.8向け（`net48`） | `netstandard2.0` | Windowsランナー搭載の4.8以降で共通契約テストと独立した利用コードを実行 |
| .NET Framework 4.7.2 | `netstandard2.0` | 4.7.2の参照アセンブリに対する利用コードのコンパイル |

Framework側でも、現行.NET向けの検証ジョブで生成した同一のNuGetアーカイブを使います。レポートにはアプリのターゲットと、インストール済みランタイムの[レジストリRelease値](https://learn.microsoft.com/en-us/dotnet/framework/install/how-to-determine-which-versions-are-installed)を分けて記録します。net48アプリを4.8.1上で実行しても、元の4.8ランタイム自体を検証したことにはなりません。4.7.2についても同様です。それ以前のFrameworkや、その他の.NET Standard互換ランタイムは、この実行検証表の対象外です。

`netstandard2.0`のアセットは`System.Collections.Immutable`、`System.Memory`、`Microsoft.Bcl.HashCode`に依存します。推移的な依存もNuGetが復元します。ValueCollectionsのDLLだけをコピーせず、PackageReferenceと通常のrestoreを使ってください。Frameworkの実行ファイルでは自動バインドリダイレクトが必要になる場合があり、パッケージ利用側の検証でも有効にしています。

公開済み `1.0.0` を使用する独立した利用プロジェクトについて、Linux x64（Ubuntu 26.04、.NET SDK 10.0.405）で[探索CI](https://github.com/Immutive/ValueCollections/actions/runs/49899754851)を実行しました。TrimmingとNative AOTの両方で発行と実行に成功し、リンカー警告を抑制せずにQuickStartとRecipes（架空の分析計測シナリオを含む）を確認しています。[追加検証](https://github.com/Immutive/ValueCollections/actions/runs/49900849869)ではDeque、MultiMap、PriorityQueueの更新操作も成功しました。開発版では、実パッケージの[通常CI](https://github.com/Immutive/ValueCollections/actions/runs/49916506999)にLinux x64とWindows x64のTrimming・Native AOTの発行と実行を追加し、全ストレージ種別の代表操作も確認しています。候補版 `1.0.1-dev.1` で両RIDの検証に成功しました。この確認は対象シナリオとRIDに限ります。他のRID、全API、一般的なAOT互換性の表明は未検証です。

## FrameworkでNaNを扱う場合

Frameworkの標準Comparerでは、等価なNaNのpayloadから異なるハッシュ値が得られる場合があります。このデータを含むコレクションは、`FloatingPointComparers.Double`、`Single`、`NullableDouble`、`NullableSingle`の該当するComparerを明示して構築します。外部の標準HashSet／Dictionaryから所有権を移管する場合も、その構築時から同じ方針を適用してください。移管は格納済みのバケットを保持するため、不整合なComparerで構築済みのテーブルには再構築が必要です。契約と例は[浮動小数点の比較](api.md#浮動小数点の比較)を参照してください。object、タプル、アプリケーション独自型のComparerでは、その内部の浮動小数点フィールドについても整合させます。

## コンパイラーとAnalyzer

利用コードはC# 7.3のコンストラクター、配列、イミュータブルインターフェースで記述できます。`IValueList<int> values = [1, 2, 3]`のようなコレクション式にはC# 12対応のコンパイラー、null許容参照型の解析にはC# 8対応のコンパイラーが必要です。これらの構文や解析の選択で、コレクションの実行時の契約は変わりません。

同梱Analyzer（VC001・VC002・VC003）はRoslyn 4.8のAPIを対象にします。検証する最小のコンパイラーホストは.NET SDK 8.0.100で、Microsoftの対応表ではVisual Studio 2022 17.8に相当します。アプリケーションを実行するだけの環境に、このSDKは必要ありません。それより古いAnalyzerホストは対応する開発環境に含めません。

## ターゲット間のAPI

- `IValueList`、`IValueSet`、`IValueDictionary`、`IValueOrderedDictionary`、`IValueStack`、`IValueQueue`は、両ターゲットで対応する標準イミュータブルインターフェースを継承します。
- インターフェースは契約だけを持ち、デフォルトインターフェース実装を使いません。外部実装は、比較方針や一括操作を含む値インターフェースのメンバーと、継承した標準メンバーを実装します。
- .NET 10のアセットでは、値SetとSet Builderが標準の`IReadOnlySet<T>`にも対応します。この標準型は.NET Standard 2.0の契約にはありません。共通コードでは`IValueSet<T>`や`IImmutableSet<T>`を使ってください。
- 順序付き辞書は独自のstruct列挙子を公開します。公開署名は.NET 9で追加されたBCLのジェネリック`OrderedDictionary`に依存しません。
- Frozenストレージは公式のイミュータブルコレクション依存を通じて利用できます。速度はランタイムで異なり得ます。アルゴリズム上の契約は[計算量仕様](complexity.md)に記載しています。

古いC#構文では、次のように構築できます。

```csharp
IValueList<int> values = new ValueList<int>(new[] { 1, 2, 3 });
System.Collections.Immutable.IImmutableList<int> standard = values;
standard = standard.Add(4);
```

## ライブラリ自体の開発

ライブラリの開発には`global.json`のSDKを使い、null許容参照型の解析を有効にします。対応ランタイムの機能へ変換できる新しいC#構文は使用できます。デフォルトインターフェース実装など、新しいランタイムを要求する機能は互換用アセットへ導入しません。

Microsoftの言語とTFMの対応方針では、対象TFMに対応するものより新しい言語バージョンの使用はサポート対象外です。本ライブラリは互換用ビルドで使う新しい構文を、自身のコンパイル・実行検証で確認します。任意の言語とTFMの組み合わせをMicrosoftがサポートするという意味ではありません。[C#の言語バージョン](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/language-versioning)を参照してください。

C# 14と旧ターゲット、`System.Memory`を併用する場合、配列を変更しないLINQの反転には`Enumerable.Reverse(array)`を明示してください。`array.Reverse()`は配列を直接反転し、`void`を返すSpanの操作に解決される場合があります。Microsoftの[オーバーロード解決の変更](https://learn.microsoft.com/en-us/dotnet/csharp/whats-new/breaking-changes/compiler%20breaking%20changes%20-%20dotnet%2010#enumerablereverse)を参照してください。

参考: [Roslynホストの対応表](https://learn.microsoft.com/en-us/visualstudio/extensibility/roslyn-version-support)、[.NET Standardの互換性](https://learn.microsoft.com/en-us/dotnet/standard/net-standard)、[Microsoftのランタイムサポート期間](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core)。
