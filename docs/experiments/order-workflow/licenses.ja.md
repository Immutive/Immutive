# 受注フローの試作で使う依存関係とライセンス

[注文と在庫の管理の Server 版](../../../examples/BusinessDataManagement/BusinessDataManagement.csproj)が対象。生成した受注処理のために実行時パッケージを追加していない。ブラウザー単独版の SQLite WASM と、前回の実験の Python ソルバーは使わない。

## アプリの依存関係

Server 版の `obj/project.assets.json` の `targets["net10.0"]` を、NuGet キャッシュの各 `.nuspec` および製品のライセンスと照合した。

| 対象 | 版と表示 | 確認した内容 |
| --- | --- | --- |
| .NET と ASP.NET Core | 10.0.16、MIT | [画面](../../../examples/BusinessDataManagement/App.razor)が配信する `blazor.web.js` は `Microsoft.AspNetCore.App.Internal.Assets` に含まれ、同パッケージに `THIRD-PARTY-NOTICES.TXT` がある。 |
| [StructuralView と Invariants](../../../products/StructuralView/LICENSE) | 1.1.0 と 1.0.0、MIT | StructuralView 本体、Blazor、Editing、Validation と Invariants をプロジェクト参照で使用。 |
| [ValueCollections](../../../products/ValueCollections/LICENSE) | 1.1.1、Apache-2.0 | 製品に [NOTICE](../../../products/ValueCollections/NOTICE) がある。 |
| [Microsoft.Data.Sqlite](https://www.nuget.org/packages/Microsoft.Data.Sqlite/10.0.16) と `Microsoft.Data.Sqlite.Core` | 10.0.16、MIT | 前者が直接参照。後者に `Microsoft.Data.Sqlite.dll` がある。 |
| `SQLitePCLRaw.core`、`SQLitePCLRaw.bundle_e_sqlite3`、`SQLitePCLRaw.provider.e_sqlite3`、[SQLitePCLRaw.lib.e_sqlite3](https://www.nuget.org/packages/SQLitePCLRaw.lib.e_sqlite3/2.1.14) | 全て 2.1.14、Apache-2.0 | SQLite 経由の推移依存。最後のパッケージにプラットフォーム別のネイティブライブラリがある。 |

Linux x64 版の `runtimes/linux-x64/native/libe_sqlite3.so` は `sqlite3_libversion()` で **3.54.0** を返した。[SQLite の公式説明](https://sqlite.org/copyright.html)では本体はパブリックドメイン。SQLitePCLRaw の4パッケージにはそれぞれ Apache-2.0 と `Copyright 2014-2024 SourceGear, LLC` の記載がある。

配布前には対象 OS 向けの発行ディレクトリと `*.deps.json` を照合し、実際に含めるファイルのライセンス本文、著作権・許諾表示、該当する NOTICE と改変表示を確認する。自己完結型なら同梱ランタイムの第三者表記も確認する。[製品ごとの表示](../../../README.ja.md)からサンプル本体やロゴの利用条件までは判断しない。

## ビルド・画面検査

- .NET SDK 11.0.101 でビルド。インストール先に `LICENSE.txt`（MIT）と `ThirdPartyNotices.txt` がある。StructuralView と Invariants の生成器、[Immutability](../../../products/Immutability/LICENSE) の解析器（MIT）は `Microsoft.CodeAnalysis.CSharp` 4.14.0、ValueCollections の解析器は 4.8.0 を参照する。この Roslyn パッケージは両版とも MIT 表示で、参照は `PrivateAssets="all"`。
- 検査環境は CPython 3.12.14、Python 版 Playwright 1.66.1（Apache-2.0）、greenlet 3.5.6（MIT AND PSF-2.0）、ローカルの Chromium 156.0.8078.79。アプリには同梱しない。検査環境も配る場合は Python の `LICENSE.txt`、各 wheel のライセンス、Playwright 同梱の Node.js、`driver/package/NOTICE` と `ThirdPartyNotices.txt`、Chromium の `/usr/share/doc/chromium/copyright`（本体 BSD-3-Clause ほか）を確認する。
