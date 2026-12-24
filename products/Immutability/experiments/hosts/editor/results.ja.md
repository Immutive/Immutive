# 未保存の編集と Roslyn の診断

2026-12-24、Linux x64、C# 14。[b4e095e](https://github.com/Immutive/Immutive/commit/b4e095ef0db4b8065c719ccdb2859d3a7fb949a1788ff3032f465f43f3663d86) の `Immutive.Immutability.1.0.0-alpha.1.nupkg`（SHA-256 `bf6685ab7cf9697e4ccc588917c93f60893abed25ce6af57459a2c665f4aeda1`）を使用した。

[検査プログラム](Program.cs) は nupkg から取り出した DLL を `AnalyzerFileReference` として登録する。`AdhocWorkspace` で同じ文書を開いたまま `[Immutable] sealed record Sample(ImmutableArray<int> Values);` の引数型を変更する。各時点で本文と属性の生成を確認し、更新したコンパイルに対して明示的に診断を実行した。保存・ビルドは挟んでいない。

| 編集順 | 引数型 | 全3環境で一致した結果 |
|---|---|---|
| 1 | `ImmutableArray<int>` | 警告・エラーなし |
| 2 | `int[]` | IMM001 が1件。原因は `Sample.Values (array int[])` |
| 3 | `IReadOnlyList<int>` | IMM002 が1件。原因は `Sample.Values (unverified type IReadOnlyList<int>)` |
| 4 | `ImmutableArray<int>` | 警告・エラーなし |

両警告とも `Models.cs` の4行27列にある型名 `Sample` の6文字を指した。SDK 11 の検査用コピーで期待経路を `Sample.Other` に変えると、手順2で不一致を検出した。

| Workspaces の入手元 | Roslyn | ランタイム |
|---|---|---|
| SDK 10.0.405 の dotnet-format | 5.9.0-1.26570.119 | 10.0.16 |
| SDK 11.0.101 の dotnet-format | 5.12.0-1.26569.104 | 11.0.1 |
| [Microsoft.CodeAnalysis.LanguageServer.linux-x64](https://pkgs.dev.azure.com/azure-public/vside/_packaging/vs-impl/nuget/v3/flat2/microsoft.codeanalysis.languageserver.linux-x64/index.json) の同梱 DLL | 5.4.0-2.26179.14 | 10.0.16 |

## 再実行

製品ディレクトリから、検査対象のファイルの絶対パスを `package` に設定して実行する。出力の SHA-256 と Roslyn 版を確認する。

```sh
dotnet run --project experiments/hosts/editor/Editor.csproj -c Release -- "$package"
```

既定では製品の `global.json` に従う。SDK 10 で再現する場合は [Editor.csproj](Editor.csproj)、[Program.cs](Program.cs)、[Reanalysis.cs](Reanalysis.cs) を空のディレクトリにコピーし、そこで `dotnet new globaljson --sdk-version 10.0.405 --roll-forward disable` を実行してから `dotnet run -c Release -- "$package"` を実行する。Language Server の同梱 DLL を使う場合は別の空のディレクトリで同様に SDK 10 を指定する。上表の版のパッケージ（SHA-256 `f1a38f8a81c1b7d6ebbd27c2a889b87fd64ffa51db4552d6a0598413d3ea7553`）を展開し、`content/LanguageServer/linux-x64` の絶対パスを `host` に設定して `dotnet run -c Release -p:RoslynHost="$host" -- "$package"` を実行する。

## 単体の Language Server と実 IDE の違い

Language Server 本体も標準入出力で LSP の初期化まで確認した。`project/open` で MSBuild の [BuildHost への接続](https://github.com/dotnet/roslyn/blob/287a2d5cd5c356e7ec7ba0a73c7fe7a76c1b9bad/src/Workspaces/MSBuild/Core/MSBuild/BuildHostProcessManager.cs#L455-L460)（原文 `NamedPipeUtil.CreateClient`）が失敗した。検査環境で Unix ドメインソケットを作成できず、ログは `SocketException (13): Permission denied`。LSP での診断は未確認。

その後、[Visual Studio](../visualstudio/results.ja.md) と [VS Code](../vscode/results.ja.md) を GitHub Actions 上で起動し、実際のプロジェクトで未保存の編集を確認した。1,000型の [再解析の負荷](../../performance/README.ja.md) は別に測定した。
