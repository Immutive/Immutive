---
name: structuralview
description: Immutive.StructuralView 0.2.0 を使う .NET アプリで項目の選択、値の読み取り、比較、表示、保存した選択の移行を行うときに使います。
---

# StructuralView で明細を比較する

対象プロジェクトの .NET とパッケージの版を確認する。0.2.0 は .NET 10 以降、生成プロパティは C# 14 を使う。初めて導入するときは [GitHub Release](https://github.com/Immutive/StructuralView/releases/tag/v0.2.0) の nupkg をローカルの NuGet ソースに置き、`dotnet package add Immutive.StructuralView --version 0.2.0` を実行する。

1. `using Immutive.StructuralView;` とモデルの名前空間を読み込む。モデルを編集できる場合は注文に `[GenerateStructureSchema("orders")]`、明細の ID に `[StructureSchemaKey]` を付ける。位置引数を使ったレコードでは `[property: StructureSchemaKey]` とする。ID は同じ注文内で一意にする。
2. 生成した `Order.StructureSchema` で定義を取得する。手書きなら `StructureSchema.Define<T>` を使う。Native AOT では生成または手書きの経路を選ぶ。
3. 定義の合成を終えてから `Select` で必要な項目を絞る。例えば明細 7 の単価だけなら `var selected = Order.StructureSchema.Select(Order.StructureFields.Lines.ByKey(7).UnitPrice);` とする。
4. `var result = selected.Compare(before, after);` の `Changes` を調べる。左右の値は `result.Before.Values` と `result.After.Values` を使い、同じ結果を `result.RenderMarkdown()` で表示する。入力は使い終えるまで変更しない。
5. 明細 7 の単価が 100 から 50 に変わり、明細 8 も変わるケースを実行する。並べ替えても選んだ単価の変更だけが 1 件になり、再表示しても同じ値になることを確認する。欠損は null と区別する。

既存アプリの更新では [移行手順](https://github.com/Immutive/StructuralView/blob/v0.2.0/docs/upgrade-0.2.md) を使う。保存した定義の比較と選択の復元を分ける。形式 1 の選択が `ByKey` か `All` を含む場合は照合規則を確認し、現在の定義で選び直す。
