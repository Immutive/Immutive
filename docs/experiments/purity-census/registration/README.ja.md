# 文書単位の登録に切り替える案を見送った理由

Roslyn に構文ノードごとに検査を依頼する方法と、文書ごとに全ノードを列挙する方法を比べました。後者では、同じファイル内で一部の宣言だけに生成コードの属性がある場合の扱いが変わりました。

## 再現

Linux と .NET SDK 10.0.405、11.0.101 を使います。調査用のこのフォルダーから実行し、一時コピーにだけ差分を反映します。ソースのコピー元は Immutive のチェックアウトです。ビルドした解析器をロードするので、信頼できるコードで実行します。

```sh
set -eu
repo=/path/to/Immutive
base=1482646be0735063bb4ad3cc57b802f80978a01f8b0f97e700a4c0092908dbee
work=$(mktemp -d)
git -C "$repo" archive "$base" products/Purity | tar -x -C "$work"
patch="$PWD/Document.patch"
for arm in original document; do
  if [ "$arm" = document ]; then (cd "$work" && git apply "$patch"); fi
  (cd "$work/products/Purity" && dotnet build src/Immutive.Purity -c Release)
  folder="$work/$arm"
  mkdir "$folder"
  cp Program.cs Comparison.csproj global.json "$folder/"
  dll="$work/products/Purity/src/Immutive.Purity/bin/Release/netstandard2.0/Immutive.Purity.Analyzers.dll"
  (cd "$folder" && dotnet build Comparison.csproj -c Release -p:CandidateAnalyzer="$dll" &&
    dotnet bin/Release/net10.0/Comparison.dll)
done
```

## 観測

`Program.cs` は同じソースに対してファイル名を変え、範囲指定あり、文書全体、コンパイル全体の順に診断を表示します。空行は診断がない場合です。

- 通常の Example.cs で全体の PURE001 は元の版で2件、変更案で6件でした。変更案は `[GeneratedCode]` の付いた型の属性のない Hidden にも診断を出しました。範囲指定でも元の版の0件に対して6件を返しました。
- Example.g.cs の全体では両版とも明示指定した Explicit の1件でした。ファイル全体を生成扱いする例だけでは差を発見できません。

生成判定や要求された範囲に関する意味の違いを解消できるまでは、構文ノードの登録を維持します。各社の IDE の表示や診断の更新頻度まではこの試験の対象に含めません。
