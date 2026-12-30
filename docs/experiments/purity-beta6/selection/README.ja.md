# 小さな注文クラスの選択と最初の検査を分ける

[Immutive/Immutive#438](https://github.com/Immutive/Immutive/issues/438) の切り分けです。8個の自動プロパティと1個の計算を持つクラスを用意し、別のファイルの加算を時計の読み取りに変え、元に戻します。両版とも `PureByDefault` で実行します。

## 追試

Linux、.NET SDK 10.0.405 と同梱 Roslyn、Python 3 を使います。信頼できるローカルのアナライザー DLL を2つ用意します。両方とも実行するため入手元を確認してください。

```sh
python3 run.py /path/to/base/Immutive.Purity.Analyzers.dll /path/to/changed/Immutive.Purity.Analyzers.dll results.json
```

比較用のビルドは、各版の `products/Purity` から `dotnet build src/Immutive.Purity -c Release` で行います。DLL は `src/Immutive.Purity/bin/Release/netstandard2.0/` にあります。今回の比較では beta.5 から選択処理の差分だけを取り出し、同時に進めた他の検査の変更を含めていません。入力 DLL の SHA-256 を JSON の先頭に記録します。

## 測定範囲

- `k` が 0 → 1 → 1 → 0 の順に4回プロセスを起動します。各プロセスで `DOTNET_PROCESSOR_COUNT=1`、`DOTNET_TieredCompilation=0` とし、コンパイラの並列ビルドも無効にしました。`process_ms` はプロセス起動から終了までで、準備、検証、予熱後の反復と GC をすべて含みます。
- `first=true` はプロセス内の最初の一巡です。`compiler` は参照の読み込み、構文解析、コンパイルの作成を含みます。アセンブリの読み込みと計測用デリゲートの組み立ては先に済ませます。`generate` は新規のドライバーでマーカーを生成して追加する処理です。
- `initial`、`clock`、`restore` の各段階で `bind` は編集の反映、コンパイラ診断とセマンティックモデルの取得を含みます。`policy` はマーカーの解決、方針と仮定の読み取り、計測用コールバックの生成です。
- `selection` は型と自動プロパティ8個に対する実装内のコールバックです。どのプロパティにも明示属性がないため、単独の検査対象はありません。`first_root` は計算メソッドの選択と最初の本体の検査を合わせた値です。時計を読むときだけ呼び出し元にエラー PURE001 が1件出ること、関連位置が編集後のヘルパー内の時計の読み取りを指すことを確認します。
- `first=false` は新しいコンパイルで同じ手順を繰り返します。`n=2048` は、同じモデルでの方針の再作成、選択、または検査の反復合計です。検査の反復では同じ方針を使い、毎回新しい検査を開始します。各段階の `ms` は経過時間、`cpu_ms` はプロセス CPU 時間、`bytes` は計測スレッドの割り当てです。
- `retained_delta_bytes` は一巡後と二巡後の強制 GC 後の管理ヒープ使用量の差です。ランタイムや Roslyn のキャッシュも含み、負値になることがあります。`snapshots_alive` は二巡後も到達可能だった6組のコンパイルとモデルの個数です。実際の IDE の保持量を推定する測定ではありません。

非公開の選択処理を呼ぶため、バージョン間でメソッドの形が変わると計測側の調整が必要です。Roslyn のコールバック配信、生成コードの判定、診断のフィルター、ユーザーへの表示は測定していません。通常のビルドと文書の診断は製品側のテストで別に確認します。初回費用には JIT が含まれ、同時実行中の他の処理も時間に影響します。この2組からビルドや初回表示の時間短縮は判断しません。

## 記録した差

基準は `9c7846ef76c50e2cd3136ff5e43bca6a3e99107e8e80e558e76f781ac0e6e821` です。比較版は同じツリー上で `products/Purity/src/Immutive.Purity/` の `Contracts.cs` と `PurityAnalyzer.cs` だけを本変更に置き換えてビルドしました。実行環境は .NET 10.0.16、Roslyn 5.9.0.0 です。次の値は両組で一致しました。

|同一スレッドの割り当て|基準|変更後|
|---|---:|---:|
|初回の方針読み込み|3,200 B|3,088 B|
|初回の型と自動プロパティ8件の選択|1,968 B|96 B|
|初回の計算1件の選択と本体の検査|22,024 B|21,944 B|
|時計を入れた直後の計算1件|12,640 B|12,472 B|
|加算に戻した直後の計算1件|8,728 B|8,560 B|
|加算を2,048回検査した合計|3,194,928 B|2,850,864 B|
|時計を2,048回検査した合計|4,341,808 B|3,997,744 B|

反復時の本体検査での差は1件あたり168 B でした。どの実行でも強制 GC 後に残ったコンパイルとモデルは12個中0個で、ヒープの差は12,296〜36,872 B です。初回のコンパイル準備とバインドでは各々4 MB 以上を割り当てています。この例で削減できた総量はその一部です。

## 追加で見つかった文書診断の制約

SDK 同梱 Roslyn で、`partial` プロパティの宣言と実装を別ファイルに置くと、生成側1文書だけの要求で診断が得られない例がありました。beta.5 でも再現します。通常のプロパティを含む `partial` 型のテストとは区別します。

```csharp
// Model.cs
using Immutive.Purity;
[assembly: PureByDefault]
partial class Draft
{
    public static partial int A { [Pure] get; }
    [Pure] public static partial int B { get; }
    public static partial int C { get; }
}
```

```csharp
// Model.g.cs
partial class Draft
{
    public static partial int A => System.Environment.TickCount;
    public static partial int B => System.Environment.TickCount;
    public static partial int C => System.Environment.TickCount;
}
```

マーカー生成後に `Model.g.cs` のモデルで `GetAnalyzerSemanticDiagnosticsAsync(model, null, CancellationToken.None)` を呼び、その後に同じ解析対象で `GetAnalyzerDiagnosticsAsync()` を呼びます。前者は0件、後者は A と B に対する PURE001 が2件でした。getter とプロパティの両方で宣言側の属性を実装側のシンボルから読み取れることも確認しました。原因の特定と、文書の範囲や生成コードの扱いを維持した修正の検討が残ります。
