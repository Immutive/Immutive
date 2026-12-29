# Immutive.Optimize 0.1.0-alpha.1

[English](README.md)

.NET 10 アプリの既存の呼び出しと参照 DLL を保ち、対象に選んだ文字列処理を高速化します。最初は元の処理を実行し、成功後に読み込んだ実装を検査します。現在は2種類の処理に限定したローカル試用版です。.NET 10 CLI と C# 14 で確認しました。

## 試す

キットを展開した場所で実行します。ソースから始める場合は、先に `dotnet pack Runtime -c Release -o packages` を実行してください。

```sh
dotnet run -c Release --project sample
dotnet run -c Release --project sample -- --off
```

どちらも `Invoice 0042`、`1,200.50`、連番 1 → 2 を返します。1回目の判定は FirstSegment、InvariantNumber、Unsupported、2回目は Disabled です。実行時間と割当量も表示します。候補を調べるには、**信頼できる手元の DLL** と公開型名を指定します。アセンブリを読み込み、対象メソッドは呼ばずに本体を検査します。

```sh
dotnet run -c Release --project sample -- --inspect sample/bin/Release/net10.0/ReceiptTools.dll ReceiptTools.Receipt
```

## アプリに組み込む

nupkg を置いたフォルダーをアプリの NuGet ソースに追加します。例えば ReceiptTools.dll をすでに参照している場合、プロジェクトに次を追加します。実際の対象を完全修飾名でカンマ区切りにしてください。選択が空なら何も置換しません。

```xml
<PropertyGroup>
  <ImmutiveOptimize>ReceiptTools.Receipt.Title,ReceiptTools.Receipt.Amount</ImmutiveOptimize>
</PropertyGroup>
<ItemGroup>
  <PackageReference Include="Immutive.Optimize" Version="0.1.0-alpha.1" PrivateAssets="all" />
</ItemGroup>
```

```csharp
using ReceiptTools;

string title = "Invoice 0042\r\nnotes".Title();
decimal amount = Receipt.Amount("1200.50");
```

このプロジェクトでコンパイルする直接呼び出しと拡張メソッド形式が対象です。他の DLL 内部、式木、メソッドグループ、クエリ構文、動的呼び出しは対象外です。手動で使う場合は対象選択をせず `var read = Immutive.Optimize.Optimizer.Bind<decimal>(Receipt.Amount);` を一度作り、`read(text)` を繰り返します。

## 確認と停止

- `Optimizer.Inspect(methodInfo)` で実装を検査できます。`Optimizer.GetStatus((Func<string, decimal>)Receipt.Amount)` は観測したメソッドの判定を返します。個々の呼び出しの命中回数は示しません。Inactive は成功した観測なし、Unsupported は元の処理を継続、IMOPT001 は置換可能な呼び出しなしです。綴り、引数、呼び出し元を確認してください。
- **最初に使う前**に `AppContext.SetSwitch("Immutive.Optimize.Disable", true)` を指定すると最適化を停止できます。変更時は再起動してください。設定を削除して再ビルドすると呼び出しの置換自体を取り除けます。
- FirstSegment は null・空を判定し、それ以外で `s.Split(new[] { '\r', '\n' }).FirstOrDefault()` とする形を認識し、後続行を生成しません。InvariantNumber は固定カルチャで int・long・double・decimal に直接 Parse する形が対象です。成功した128 UTF-16 コード単位以内の文字列を、物理スレッドごと・数値型ごとに最大1件保持します。呼び出しの識別子と文字列の内容を序数比較します。`Optimizer.ClearCurrentThread()` は現在のスレッドの保持を解除します。機密性のある入力には使用を避けてください。

## 制限

既知の最適化済み IL 命令列と .NET の呼び出し先が一致する場合に限ります。対象は公開された非ジェネリックのトップレベル型で、必須の string 引数1個を取る通常の公開 static メソッドです。別のビルドでは同じ C# でも適用されないことがあります。初回はリフレクションや JIT の費用がかかり、入力が毎回変わる場合や軽い計算には逆効果にもなります。実際の入力で測ってから有効にしてください。

通常の JIT と実行中に変わらない DLL を前提とします。Hot Reload、処理を変更する計測ツール、競合する interceptor との併用、AOT、トリミングは対象外です。元の処理を呼ぶ場合もスタックが変わるので、呼び出し元に依存する処理は避けてください。サンプルとローカルパッケージに外部製品の DLL は含めていません。
