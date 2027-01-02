# Immutive.SemanticCollections

[English](README.md)

整列済みの列を補正しても正しい位置を検索でき、範囲の両端と同じ値も漏れなく数えられます。

## 時刻と得点を同じ方法で調べる

映像のインデックス 4（0 始まり）の時刻を 1 秒から 1.125 秒に直すと、1.0625 秒以降の最初の位置は 5 から 4 に変わります。得点は降順で、60 点の2人も数えます。

```csharp
using Immutive.Collections;
using Immutive.SemanticCollections;

var frames = SteppedSequence.Create(start: 0, step: 0.25, count: 9);
var corrected = frames.WithValue(4, 1.125);
Console.WriteLine(frames.LowerBound(1.0625));    // 5
Console.WriteLine(corrected.LowerBound(1.0625)); // 4

var scores = StoredSequence.Copy([90, 72, 60, 60, 45],
    descending: true, allowDuplicates: true);
Console.WriteLine(CountInRange(scores, 60, 72));      // 3
Console.WriteLine(CountInRange(corrected, 1, 1.0625)); // 0

static int CountInRange<T>(ISortedSequence<T> source, T a, T b)
{
    if (source.OrderingComparer.Compare(a, b) > 0) (a, b) = (b, a);
    return source.UpperBound(b) - source.LowerBound(a);
}
```

昇順でも降順でも、`LowerBound` は指定値より前の件数、`UpperBound` は同順位も含めた件数です。どちらも列の比較器に従います。位置が `Count` なら末尾に達しています。例の関数は両端を比較順に並べてから差を取ります。

## 変更を訂正する

上の例に続けて、72 点を 95 点に変えてみます。先頭の 90 点を超えるため拒否され、元の列から再試行できます。

```csharp
try
{
    _ = scores.WithValue(1, 95);
}
catch (ArgumentException)
{
    var revised = scores.WithValue(1, 75);
    Console.WriteLine((scores[1], revised[1])); // (72, 75)
}
```

`WithValue` は順序と重複の指定を守り、常に `StoredSequence` を返します。生成列を補正した後は `Step` を参照できません。以後の検索には戻り値を使います。

### 補正結果の使い忘れをビルドで見つける

`frames.WithValue(4, 1.125);` とだけ書くと、元の列を検索するため結果は 5 のままです。上の例のように戻り値を `corrected` に受けて検索すると 4 になります。

[サンプルの .editorconfig](sample/.editorconfig) では、SDK 標準の CA1806 にこのメソッドのシグネチャを追加しています。利用側で同じ警告を出すには、次の設定をアプリの `.editorconfig` に追加します。CA1806 の既定の検査対象にも警告が出るため、適用するファイルの範囲を選んでください。

```ini
[*.cs]
dotnet_diagnostic.CA1806.severity = warning
dotnet_code_quality.CA1806.additional_use_results_methods = M:Immutive.SemanticCollections.SortedSequence.WithValue(System.Int32,System.Double)
```

このディレクトリで `dotnet build sample -p:DefineConstants=IGNORED_UPDATE` を実行すると、補正結果を捨てた行で CA1806 を確認できます。

SDK 10.0.405 と 11.0.101 では、`frames?.WithValue(4, 1.125);` の使い忘れは検出できません。入力が null になり得る場合は、戻り値を受けて null かどうかを確認してから検索します。例外の確認など意図的な破棄には、上の例のように `_ =` を使えます。

## 参照先を選ぶ

- [Immutive.Collections.Abstractions](src/Immutive.Collections.Abstractions/Immutive.Collections.Abstractions.csproj) は .NET Standard 2.0 の契約です。[検索関数の DLL](sample/Queries/Search.cs) はこのプロジェクトだけを参照します。`ISortedSequence<T>` は読み取りと順序・境界検索を、`ISteppedSequence` は有限な double の生成規則も表します。
- [Immutive.SemanticCollections](src/Immutive.SemanticCollections/Immutive.SemanticCollections.csproj) は .NET 10・11 で列を作成・更新する実装です。契約を参照しています。上の例にはこのプロジェクトを参照し、標準の暗黙的な using を有効にします。
- いずれもソース参照用の開発版です。旧 Axes を使っていた場合は参照先と名前空間を変更し、OrderedAxis、UniformAxis、SampledAxis を順に SortedSequence、SteppedSequence、StoredSequence に置き換えます。

## 列を作る

- `SteppedSequence.Create` は各点を `Math.FusedMultiplyAdd(step, i, start)` で生成します。負の刻みは降順です。刻み 0、負の個数、非有限値、丸め後の重複を拒否します。隣接差は丸めで変わります。切り出した列の先頭から式を組み直すと元の値がずれるため、各点は添字で読みます。
- `StoredSequence.Copy` はコピーしてから指定された順序を検査します。自動整列や近似はしません。既定は重複なしの昇順です。入力の変更とコピーを同時に行わないでください。
- 両実装は空列を扱えます。要素と検索値は有限の double に限り、符号付きゼロは同順位です。共通の `SortedSequence.Range(low, high)` は**降順でも数値の小さい端から**指定します。閉区間の先頭位置と件数が元の並びで返ります。該当なしなら件数は 0 です。

## 契約を信頼できる範囲

実装者は列の内容、列挙順、比較結果を安定させ、サポートするキーの範囲を明示します。外部実装が契約を名乗るだけでは正しい順序や所有権は確認できません。信頼できない double 列は入力が安定した時点でコピーして検査します。単位や他のデータとの対応は利用側の責務です。

比較器が同順位とみなす要素でも、値が等しいとは限りません。内容による等価性やハッシュが必要な場合は [ValueCollections](../ValueCollections/README.ja.md) の契約を確認してください。今回の2つのプロジェクトは ValueCollections に依存しません。

## 検査と費用

SDK 11 と .NET 10・11 のランタイムで、このディレクトリから `python3 eng/ci.py` を実行します。[利用例](sample/Program.cs) と [線形探索との照合](tests/Program.cs) が両方で動きます。

生成列の保持は定数です。丸めの衝突を式だけで除外できない場合は構築時に全点を調べます。検索は逆算した位置を検査し、必要なら二分探索します。保存列は二分探索を使います。`Slice` は元の生成式と位置、または元の配列全体を保持します。`ToArray()` と `WithValue` は長さに比例した配列を確保し、大きすぎる列では失敗することがあります。外部実装の計算量は別途確認してください。

[生成と補正の比較](https://github.com/Immutive/Immutive/issues/270) ・ [契約分離の比較と限界](https://github.com/Immutive/Immutive/issues/618)
