# Immutive.Optimize 0.1.0-alpha.2

[English](README.md)

.NET 10 の C# に書いた呼び出しから、文字列処理などの候補を探します。自作コードでも NuGet の関数でも、既知の実装に限って元の処理と候補を実際の呼び出しで比較します。アプリ全体が速くなる保証はありません。ローカル評価用です。

## 試す

キットを展開して .NET 10 SDK、C# 14、Release で実行します。ソースから使うときは先に `dotnet pack Runtime -c Release -o packages` を実行してください。

```sh
dotnet run -c Release --project sample -- --trace
dotnet run -c Release --project sample -- --off
dotnet run -c Release --project sample -- --cost
```

最初の2つは `Invoice 0042`、金額 `1,200.50`、連番 1 → 4096 を出力します。先頭行と金額の実行時間・割当を比較できます。金額は同じ場所で、反復 → 64値の循環 → 再び反復の順です。標準エラーの `use` は採用、`pass` は見送り。選択は実行ごとに変わります。`--cost` は同じ金額を最初から何回処理したかに対する累積時間と割当です。

## アプリに組み込む

ローカルの nupkg のあるフォルダーを NuGet ソースに加え、呼び出しをコンパイルするプロジェクトに追加します。アプリでランタイム DLL も参照できるようにします。下はサンプルの ReceiptTools を既に参照した例です。

```xml
<ItemGroup>
  <PackageReference Include="Immutive.Optimize" Version="0.1.0-alpha.2" PrivateAssets="all" />
</ItemGroup>
```

```csharp
using ReceiptTools;

string title = "Invoice 0042\r\nnotes".Title();
decimal amount = Receipt.Amount("1200.50");
```

属性や対象リストは不要です。コンパイル中の直接呼び出しと一部の拡張メソッドを探索します。配布済み DLL 内部、別プロジェクトの内部呼び出し、式木、メソッドグループ、クエリ構文、動的呼び出しは書き換えません。

## 観察と停止

- `dotnet build -c Release -p:EmitCompilerGeneratedFiles=true` で `obj/Release/net10.0/generated` の `OptimizedCalls.g.cs` に候補、番号、ファイル名、行を出します。source は同一コンパイル、reference は参照先、framework は対応する .NET API です。
- 起動前に `IMMUTIVE_OPTIMIZE_REPORT=1` で終了時に集計、`trace` で判断時にも標準エラーへ出力します。最初の64回を超えた箇所だけが対象です。eligible は選択器に届いた対象回数、skip は入力条件外、use / pass は判断回数、reset は連続不一致による撤回回数です。原処理へ直行した回数やキャッシュの命中数は含みません。reason は disabled、unsupported-body、guard、sampling、measured、forced です。入力値は記録しません。
- `-p:ImmutiveOptimize=off` で再ビルドすると生成を止められます。実行時は起動前の `IMMUTIVE_OPTIMIZE_MODE=off` または使用前の `AppContext.SetSwitch("Immutive.Optimize.Disable", true)` で自動最適化を止めます。生成済みの分岐は残ります。比較用の `force` は適格な候補の速度判定を省きます。
- α1 のメソッド名リストと `Optimizer.Bind` は別の手動経路で速度判定の対象外です。明示指定に候補がないと IMOPT001 が出ます。`Optimizer.Inspect` やサンプルの `--inspect PATH TYPE` は実装の検査です。信頼できる DLL にだけ使用してください。`GetStatus` は手動経路で観測された分類で、採用状況はレポートで確認します。

## 適用範囲と費用

- 通常の static メソッドで string 1個を受け取る非ジェネリックのトップレベル型が中心です。読み込んだ IL の分岐・引数・呼び先が一致した場合だけ、固定区切りの Split の先頭を切り出す処理、固定カルチャで int・long・double・decimal を Parse する処理を置き換えます。区切りは1〜2文字の集合、一部の定数 NumberStyles も認識します。同じ C# でもビルドにより適用外になります。
- .NET の直接呼び出しでは一部の数値 Parse、BigInteger の短い数字列と 10 の 0〜28 乗、DateTime.TryParseExact の限られた日付書式も扱います。カルチャを使う高速経路は InvariantCulture のみです。不適合時は元の処理を呼びます。
- 物理スレッド・箇所ごとに最初の64回は原処理です。その後は実際の呼び出しを32件ずつ交互に割り当て、順番も入れ替えます。成功分の合計で7組中5組以上、20%超かつ平均15 ns超の短縮が採用条件です。比較目的の二重実行はありません。32,768回後に再評価し、数値の再利用は連続32回外れると早期に見直します。未採用でも試行中は候補を使います。
- 直前の数値変換の成功結果と入力（128 UTF-16 コード単位以内）を物理スレッド・結果型ごとに最大1件保持し、所有者と文字列の内容を照合します。`Optimizer.ClearCurrentThread()` でそのスレッド分を解除できます。機密入力には使用を避けてください。別途、温まった箇所ごとの状態と、診断時は終了まで集計用オブジェクトが残ります。
- .NET 10 の通常の JIT と固定した DLL を前提にします。Hot Reload、実装を書き換えるツール、他の interceptor、AOT、トリミングとの併用は対象外です。スタックや呼び出し元を観察する処理には使えません。検査・計測・分岐の費用や入力の偏りで逆効果もあります。導入なしのアプリと実際の入力で比べてください。キットに第三者の DLL は含めていません。
