[English](README.md)

# Immutive.Optimize

不変リストの明細を1件編集したとき、キャッシュや差分式を手書きせずに整数の合計を再利用できます。このローカルβ版は .NET 10 と C# 14 の一部の LINQ 呼び出しに対応します。

```csharp
using System.Collections.Immutable;

public readonly record struct Line(int Units, int Shelf);

public static class Orders
{
    static long Total(ImmutableList<Line> lines) => lines.Sum(x => (long)x.Units);

    public static void Main()
    {
        var lines = ImmutableList.CreateRange(Enumerable.Repeat(new Line(2, 1), 100_000));
        Console.WriteLine(Total(lines));                     // 200000
        var next = lines.SetItem(0, lines[0] with { Units = 5 });
        Console.WriteLine(Total(next));                      // 200003
    }
}
```

最初は全件を読みます。元の版が残っていれば、次は2を引いて5を足します。棚番号だけを変えた場合は加算する値が変わりません。ラムダから読む項目を導くので、式を `x.Shelf` に変えると追跡する項目も変わります。パッケージを外しても同じ例を実行できます。

## 試す

SDK 10.0.405 を使用します。ソースの `products/Optimize` で実行してください。対話例では毎回、全件を読んだ結果と照合します。行番号と数量を空白で区切って入力し、空行で終了します。

```sh
dotnet pack src/Immutive.Optimize -c Release -o artifacts/feed
dotnet run --project examples/Orders -c Release -- --edit
```

既存の net10.0 プロジェクトでは下のパスをローカルのパッケージ置き場に替えます。未公開の版です。呼び出しをコンパイルするプロジェクトから直接参照してください。手元で同一版を作り直したときは新しいパッケージキャッシュで試してください。

```sh
dotnet add package Immutive.Optimize --version 0.2.0-beta.2 --source /path/to/feed
dotnet build -c Release
```

## 適用できる呼び出し

- System.Collections.Immutable 10.0.0.0 の具体型 `ImmutableList<T>` を使います。任意で Immutive.ValueCollections のアセンブリ 1.1.1.0 を加えると `ValueList<T>` と `ValueArray<T>` も対象になります。他の Immutive 製品は不要です。
- int・long 自体、または値型の行の整数フィールドやソースで定義された自動プロパティを直接読むラムダに対応します。int から long へ拡張できます。Sum、Min、Max と Average（入力は int 限定）が対象です。Count、Any、All では `rows.Any(r => r.Units < 0)` のように整数定数と組み込み演算子で比較します。通常の拡張メソッド形式で書きます。
- SetItem、Insert、Add、RemoveAt から1回の変更を得ます。集計前に2回編集すると対応が失われて全件を読むことがあります。履歴は蓄積しません。更新自体は木で O(log n)、配列で O(n) です。集計は同じ版なら O(1)、確認できた変更なら木で O(log n)、配列で O(1)、通常処理に戻ると最大 O(n) です。
- 合計は途中和が収まる範囲を記録します。途中であふれる可能性があれば元の順序で検査付き加算を行います。最終値が範囲内でも例外になることがあります。件数なら数値1つ、Any と All なら結論が決まる最初の行を記録します。その行や極値を失うと再探索が必要な場合があります。空の入力は LINQ と同じ動作です。
- 参照型の行、外部変数、独自の getter、メソッド呼び出し、decimal や浮動小数点の演算、未知のオーバーロード、式木では元の処理を保ちます。結果オブジェクトは共有しません。属性だけから任意の処理の純粋性を推定したり、外部 DLL 内部の呼び出しを置換したりする機能はありません。

## StructuralView の行検索を確認する

StructuralView は元の行位置を自動で再利用できます。Core と Editing を対応する開発版にそろえ、C# 14 でビルドします。Optimize の導入も Immutive.Immutability の `[Immutable]` 属性も不要です。配布済みの StructuralView 1.1.0 では通常の検索を使います。

```csharp
using System.Collections.Immutable;
using Immutive.StructuralView;

public sealed record Item([property: StructureSchemaKey] int Id, int Units);

[GenerateStructureSchema("cart"), GenerateStructureEdits]
public sealed record Cart(ImmutableArray<Item> Items);

public static class CartExample
{
    public static int Read()
    {
        var cart = new Cart([.. Enumerable.Range(1, 100).Select(i => new Item(i, 3))]);
        var edit = Cart.StructureSchema.BeginEdit(cart);
        edit.Fields.Items.ByKey(7).Units.Set(5);
        return edit.Fields.Items.ByKey(7).Units.Value; // 5
    }
}
```

生成器は、再帰しないルートモデル直下の `ImmutableArray<T>` について、行の型とキーを確認します。元のスナップショットは変更しないでください。行はモデルと同じアセンブリに宣言し、基底レコードや `partial` を使わない位置指定の `sealed record class` にします。キーは `[property: StructureSchemaKey]` を付けた位置指定の `int` で、コンパイラーが生成した getter を使います。ほかの一覧には `EditScope.Rows` を使います。

元の表が16～8,192行の場合、初回の検索でキーを走査します。キーが一定の間隔で増加または減少していれば、次回から先頭のキーと間隔を基に行位置を計算し、位置配列を確保しません。それ以外では、次の検索で最大32 KiBの位置データを持つ `short[]` を作る場合があります。不規則なキーで幅（最大値 − 最小値 + 1）が16,384または行数の8倍を超える場合は通常の検索を使います。ホットリロードが利用できる環境では、どのキーでも通常の検索を使います。

下書きごとに保持するのは直近の1表分です。元の配列とキー取得関数がどちらも同じ場合に行位置を再利用します。準備は O(n)、その後の元行の検索は O(1) です。追加行は毎回走査し、削除、保留中の入力、検証は従来どおり確認します。検索回数が少ない場合や表を頻繁に切り替える場合は、かえって遅くなることがあります。

このβ版を導入すると、`explain` で生成された `*.Editing.g.cs` の `// Optimize` に選択理由が出ます。`IndexedRows` は再利用の候補です。行検索は LINQ の実行回数に含みません。`-p:ImmutiveOptimize=off` を指定すると、プロジェクト全体でこの行位置の共有を無効にできます。Optimize を外すと StructuralView の既定の動作に戻ります。ファイル単位の除外は Optimize がなくても使えます。ルートスキーマの宣言ファイルに指定してください。[以前の実アプリ測定](https://github.com/Immutive/Immutive/issues/482)

## 確認と無効化

```sh
dotnet build -c Release -p:ImmutiveOptimize=explain -p:EmitCompilerGeneratedFiles=true
dotnet build -c Release -p:ImmutiveOptimize=off
dotnet remove package Immutive.Optimize
```

explain では `obj/Release/net10.0/generated` 配下の `Immutive.Optimize.g.cs` で場所・読む項目・見送り理由を確認できます。既定の警告は増やしません。同じスレッドで操作前後の `Immutive.Optimize.Optimization.Current` を比べると、Scans は新たな評価、Hits は同じ版の再利用、Updates は変更からの更新、Bypasses は採算の判断で LINQ に戻った回数です。Bypasses には委譲先で例外が発生した場合も含みます。他の回数は成功時だけで、検出対象外の処理は含みません。既定の auto では集計しません。ファイルを除外する場合は .editorconfig に書きます。

```ini
[Orders.cs]
immutive_optimize = off
```

## 制限と検証

利用側のアセンブリごとに、各スレッドで集計箇所ごとに1件の結果のキーと行型ごとに1組の編集元・先を弱参照で持ちます。スレッドの切り替わり、分岐、GC による回収で再走査することがあります。128件未満では LINQ を使います。4回連続で再走査すると次の対象8回は記録を休みます。採算の判断で業務処理を二重実行したり、時間を計ったりしません。初回や再利用の少ない用途では負担が増えます。対応する版の信頼できるアセンブリ、不変なスナップショット、実行中にプログラムを変えないことを前提とします。依存先の変更後は再ビルドしてください。.NET がホットリロード可能と報告した場合は再利用しません。式を変えたら再起動してください。他のインターセプターと競合した場合は該当ファイルを除外してください。

製品ディレクトリの `python3 eng/ci.py` でパッケージを作り、実物の NuGet の検査、新規プロジェクトでの追加・無効化・削除を試します。対象は .NET 10 CLI です。トリミング、Native AOT、Blazor WebAssembly 構成では置換を無効にします。他の SDK、IDE の性能、一般の外部コードの自動最適化はこのβ版の保証外です。CompilerServices 名前空間の型は生成コード専用です。

[製品の範囲と計測](https://github.com/Immutive/Immutive/issues/463) · [アプリの検査](https://github.com/Immutive/Immutive/issues/464)
