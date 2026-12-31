# Immutive.Purity　計算結果を変える隠れた入力を見つける

[English](README.md) ・ [属性と診断の早見表](API.ja.md) ・ [使い方と対応範囲](Guide.ja.md)

Immutive.Purity は C# 用の Roslyn アナライザーです。計算が引数にない時刻や変更可能な設定を読んでいないか、ビルド時に検査します。呼び出し先で読み取った場合も、診断から原因と呼び出し経路を確認できます。共有データの更新やコンソール出力などの副作用も見つけます。

たとえば過去の見積もりを再計算するとき、送料の計算が今日の曜日を読んでいると、同じ注文でも結果が変わります。注文時の曜日を引数にすれば、いつの条件で計算するかを呼び出し側で選べます。

**既存コードでは1つの関数から始められます。** 入力型を完全に検査できなくても、計算に加わった時計の読み取りなどを検出できます。検出できる範囲には限りがあります。警告がないだけで、すべての副作用がないとは判断できません。

## 最初の計算を検査する

本番で使う場合は [安定版 1.0.0](https://github.com/Immutive/Immutive/releases/tag/purity/v1.0.0) の導入手順に従ってください。

プロセスに依存するハッシュ値や暗黙の OS 依存を検査するには [プレビュー版](https://github.com/Immutive/Immutive/releases/tag/purity/v1.1.0-alpha.3) から `Immutive.Purity.1.1.0-alpha.3.nupkg` を取得するか、ソースからビルドします。最初の例は .NET 10 のコンソールアプリです。次のうち該当する手順で準備してください。

**サンプル一式を展開した場合**　.NET 10 SDK または .NET 10 をビルド・実行できる新しい SDK を使います。`bin/feed` にパッケージがあるので、展開先で [復元と実行](#実行結果を確認する) に進みます。

**リポジトリから試す場合**　SDK 10.0.405 と 11.0.101 を用意し、`products/Purity` で次のコマンドを実行します。

```sh
dotnet pack src/Immutive.Purity -c Release -o ./bin/feed
```

**パッケージだけを入手した場合**　空の作業フォルダーに `bin/feed` を作り、`.nupkg` を置きます。次のコマンドでプロジェクトを作り、[下記のパッケージ参照](#自分のプロジェクトで使う) を `FirstCheck.csproj` に追加します。`Program.cs` をこのページのコードに置き換えてください。

```sh
dotnet new console --framework net10.0 --no-restore -o examples/FirstCheck
```

### 実行結果を確認する

`examples/FirstCheck/Program.cs` の全コードです。`[Pure]` を付けた `Total` が検査対象です。結果の表示は計算の外に置きます。

```csharp
using System;
using Immutive.Purity;

Console.WriteLine(Fees.Total(200, DayOfWeek.Monday));

static class Fees
{
    [Pure]
    public static int Total(int cents, DayOfWeek day) =>
        cents + (day == DayOfWeek.Sunday ? 0 : 50);
}
```

サンプルを復元して実行します。

```sh
dotnet restore examples/FirstCheck --source ./bin/feed
dotnet run --project examples/FirstCheck --no-restore
```

月曜日の料金 `250` が表示されます。商品代金 200 と送料 50 の合計です。

### 隠れた入力を加えてから直す

`examples/FirstCheck/Program.cs` の `day ==` を `DateTime.Today.DayOfWeek ==` に変えます。引数を使わずに実行日の曜日を読む変更です。

`[Pure]` を付けたメソッドでは、既定で PURE001 は警告です。今回は次のコマンドでエラーとして扱います。

```sh
dotnet build examples/FirstCheck --no-restore -p:WarningsAsErrors=PURE001
```

`DateTime.Today` に `error PURE001: Fees.Total reads DateTime.Today.` が出てビルドが止まります。計算の外で日付を選び、その曜日を渡せば解消できます。

変更した箇所を `day ==` に戻し、もう一度同じビルドを実行します。成功したら `dotnet run --project examples/FirstCheck --no-build` で `250` を確認します。

## 自分のプロジェクトで使う

Roslyn 4.14 以降を対象とする C# 用のアナライザーです。ソース生成器が属性をプロジェクト内に生成します。Purity 単体では、実行時の製品 DLL も他の Immutive 製品も不要です。

このプレビュー版を使うには、プロジェクトファイルの `<Project>` 内に次の参照を追加します。

```xml
<ItemGroup>
  <PackageReference Include="Immutive.Purity" Version="1.1.0-alpha.3" PrivateAssets="all" />
</ItemGroup>
```

`.nupkg` のあるフォルダーを NuGet のパッケージソースに追加し、プロジェクトのディレクトリで `dotnet restore` を実行します。既存の依存関係の復元先も残してください。

`using Immutive.Purity;` を追加し、最初に守りたい計算に `[Pure]` を付けて `dotnet build` を実行します。同名の属性がある場合は `[Immutive.Purity.Pure]` と書けます。

### 何をビルドエラーにするか

| 目的 | 選ぶ設定 |
|---|---|
| 既存の計算に副作用が混ざるのを防ぐ | `[Pure]` と下の設定で始めます。未確認の箇所は IDE で確認できます。 |
| 未確認の処理も見直す | 下の PURE003 を `error` に変更します。例外の可能性を示す PURE002 は別に選べます。 |
| 新しいプロジェクトで検査の付け忘れを防ぐ | `[assembly: PureByDefault]` を使い、入出力を担当するメソッドには `[Impure]` を付けます。既定では未確認もエラーになります。 |

段階的な導入には、プロジェクトの `.editorconfig` に次を追加します。個別の設定はアセンブリの既定値にも優先します。

```ini
[*.cs]
dotnet_diagnostic.PURE001.severity = error
dotnet_diagnostic.PURE002.severity = suggestion
dotnet_diagnostic.PURE003.severity = suggestion
dotnet_diagnostic.PURE004.severity = error
dotnet_diagnostic.PURE005.severity = suggestion
```

## 目的から例を選ぶ

| やりたいこと | 最初に見る例 |
|---|---|
| 可変の税率を読むヘルパーを見つける | [呼び出し経路を確認する](Guide.ja.md#呼び出し先の隠れた入力を見つける) |
| 外部の型が未確認でも、計算の変更を検査する | [既存のコードに混ざった副作用を検出する](Guide.ja.md#未確認のコードに混ざった副作用を検出する) |
| 記録済みの入力で処理を再現する | [実行されるラムダを切り替える](Guide.ja.md#記録済みの値と時計を切り替える) |
| 明細の絞り込みと集計を検査する | [LINQ と不変コレクションを使う](Guide.ja.md#ジェネリックメソッドを通して値を抽出する) |
| データの不変性と計算の両方を検査する | [Immutability と併用する](Guide.ja.md#計算とデータを既定で検査する) |
| 外部 DLL で確認済みの呼び方だけを許す | [信頼する条件を指定する](Guide.ja.md#別の-dll-の処理を条件付きで信頼する) |

[5つの属性と6つの診断](API.ja.md) ・ [実行例と検査の限界](Guide.ja.md) ・ [QuickStart の計算例](Guide.ja.md#呼び出し先の隠れた入力を見つける)
