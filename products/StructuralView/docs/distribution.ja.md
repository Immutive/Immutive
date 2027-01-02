# 配布物とソースを照合する

[English](distribution.md) ・ [ガイド一覧](README.ja.md)

本体パッケージ `Immutive.StructuralView` には .NET 10 用の本体 DLL と XML、ソース生成器の DLL、README、LICENSE、NuGet の登録情報を収録します。生成器のビルド時に使う Microsoft.CodeAnalysis.CSharp 4.14.0 は `PrivateAssets="all"` です。Roslyn の DLL やソースは同梱せず、利用側に追加の実行時パッケージを要求しません。ビルド依存や同梱物を変えるときは再配布の条件と必要な表示を再確認します。

Git で取得したソースから [検証手順](verification.ja.md) を実行すると、[配布物の検査](../eng/verify_distribution.py) が実際の nupkg を開きます。

- ファイル一覧と重複、パッケージ名、版、作成者、リポジトリとコミット、依存関係を確認します。両 DLL と XML のバイト列をビルド結果と照合します。
- 両方の DLL に Portable PDB を埋め込みます。[デバッグ情報の検査](../eng/SourceLink/Program.cs)で PDB の識別子を CodeView と照合し、埋め込んだ生成ファイルのチェックサムを確認します。
- 同梱する日英両方の README をそれぞれの原稿（[日本語版](../src/StructuralView/README.ja.md)）と照合します。

## 開発版をローカルで試す

検査対象のコミットをチェックアウトし、`products/StructuralView` で未作成の出力先を指定します。

```sh
python eng/dev.py check packages --output artifacts/packages
```

[パッケージ構成](../eng/package_set.py)に従い、本体、`Immutive.Invariants`、`Validation`、`Editing`、`Blazor`、`WinForms`、`Wpf` の順で、共通のプレリリース版を付けた 7 個の nupkg を作成します。各ファイルの依存関係、XML ドキュメント、ソースのコミットを照合し、各パッケージを単独で参照したプロジェクトで生成コードをビルドします。デスクトップ UI の実行検査には Windows が必要です。

7 個の実行時 DLL と 2 個の生成器 DLL には [Release ビルド](../src/Directory.Build.props)で Portable PDB を埋め込みます。検査は nupkg を直接開き、各 DLL の CodeView、Source Link のコミット、C# と Razor のファイル名・内容、埋め込んだ生成ファイルを確認します。開発版の一時ビルドでは、生成した C# に限りプロジェクト別の `/_1/obj/` 以下も使います。共有ソースも Git の同じコミットで照合します。

不変条件を検証するファクトリだけを生成する場合は `Immutive.Invariants` を参照します。生成器とアナライザーを同梱しており、StructuralView 本体は不要です。本体だけを参照しても Invariants は導入されません。

スキーマを使った検証には `Immutive.StructuralView.Validation`、編集には `Immutive.StructuralView.Editing` を直接参照します。UI には対応するアダプターを指定します。出力したディレクトリを NuGet の取得元に追加し、コマンドの最後に表示される版に統一してください。Validation は本体と Invariants に依存し、両方の生成器を利用できます。Blazor や Windows 向けの Microsoft 製パッケージは NuGet.org から取得できます。

## 1.3.0 を公開せずに検査する

モノレポのルートから、変更のない作業ツリーと空きのディレクトリ名を使って次を実行します。CI と同じビルド設定で検査し、タグ作成やパッケージ送信は行いません。

```sh
export CI=true ContinuousIntegrationBuild=true
python3 -B eng/integrate.py --feed artifacts/local-feed
python3 -B eng/mixed_trial.py --feed artifacts/local-feed
python3 -B eng/release_route.py rehearse --commit "$(git rev-parse HEAD)" --feed artifacts/local-feed
```

リポジトリのルートにある `eng/products.json` から各製品のパッケージを選び、組み合わせて Source Link と利用側からの動作を検査します。StructuralView の配布対象は同一版の 6 パッケージです。Validation の依存下限には公開済みの Invariants 1.0.0 を使用し、今回の統合ビルドで作成した上位版でも利用側が動くことを確認します。

## インストールした版をデバッグする

Core では本体とソース生成器のそれぞれにデバッグ情報を埋め込んでいます。デバッガーで Source Link を有効にしてください。IDE が外部コードをスキップする場合は、ライブラリ内にステップインできるように設定します。デバッガーはビルド時のコミットを指定して GitHub からソースを取得できます。生成ファイルは埋め込んだ PDB に含まれます。別途シンボルパッケージを用意する必要はありません。Git で管理するソースのパスは `/_/products/StructuralView/src/` で始まります。CodeView には PDB のファイル名だけを記録します。

公開後に同じ版のタグをチェックアウトし、取得したファイルを `products/StructuralView/packages` に置いて `products/StructuralView` で実行します。

```sh
python3 eng/verify_source_link.py packages/Immutive.StructuralView.1.3.0.nupkg --online
```

製品の配布ワークフローでは、Git から取り出した配布対象のソースと、各 PDB に記録されたパスと SHA-256 を照合します。GitHub 上のソースを取得できることと各 PDB との一致も確認する場合は、上記のように [Source Link の検査](../eng/verify_source_link.py)に `--online` を付けて実行します。

## パッケージからガイドを開く

NuGet のクライアントでは、手元にリポジトリがなくても README を読めます。そこで、英語版と日本語版のどちらにも HTTPS の絶対 URL を使います。[パッケージの作成時](../src/Directory.Build.props)に、言語の切り替えと GitHub の資料へのリンクをパッケージのコミットに固定します。NuGet には `README.md` が表示され、パッケージには `README.ja.md` も含まれます。英語の一覧は `docs/README.md`、日本語の一覧は `docs/README.ja.md` です。開発が進んでも、そのパッケージを作った時点のガイドが開きます。

GitHub Pages の版選択でパッケージと同じ版を開きます。main は開発版です。パッケージ内のリンクからはビルドに使用したコミットを確認できます。

[導入手順の検査](../eng/verify_usage.py)では、オンラインガイド一覧の URL を言語ごとに確認し、版を固定したリンクの言語と参照先を同じコミットのファイルと照合します。相対リンク、`main` へのリンク、存在しないファイルへのリンクは検査でエラーになります。この照合で GitHub への接続は不要です。

## 入手したファイルを確かめる

StructuralView 1.3.0 の添付は、6 個のパッケージ、各パッケージの品質報告 6 件、目録 `release.json` の計 13 件です。例えば Blazor を使う場合は、目録の `sha256` で `Immutive.StructuralView.Blazor.1.3.0.nupkg`、`quality` で `Immutive.StructuralView.Blazor.json` のハッシュを確認します。報告の `id`、`version`、`commit` と `sha256` が対象パッケージと一致することも確認します。

品質報告は梱包時の記録です。公開後も `stage` は `candidate`、`publication` は `false` のままです。両 OS の後続検査と公開の成否はリリースノートの「配布時の検査」から確認します。報告の `unverified` はその記録では未確認という意味です。過去の測定値がないときも、性能が変わらなかったとは判断できません。

公開後に [GitHub Releases](https://github.com/Immutive/Immutive/releases) から nupkg を取得し、次のコマンドの結果をリリースノートの同名ファイルのハッシュと照合します。

```sh
sha256sum Immutive.StructuralView.1.3.0.nupkg
```

リリースノートの SHA-256 は GitHub から取得したファイルの値です。NuGet.org では公開時にリポジトリ署名が加わるため、ファイル全体のハッシュ値は変わります。NuGet.org で配布された版では[署名を検証して内容を照合](../eng/README.ja.md#github-の配布物を-nugetorg-で公開する)します。`.signature.p7s` 以外の全ファイルが GitHub の配布物と一致することを確認します。

PowerShell では `Get-FileHash Immutive.StructuralView.1.3.0.nupkg -Algorithm SHA256` を使えます。照合先は v1.3.0 のリリースノートです。

### v0.2.0 の基準を照合する

手動の[性能比較](assurance.ja.md)で使う v0.2.0 の SHA-256 は `96a6d5c433bd4abaaf5b0a4dd6de838d0f48762baecba1fa4885612547c59dae` です。別の版では、その版のリリースノートに記載された値を使ってください。

## 利用条件を確認する

この版の本体とソース生成器には [MIT License](../LICENSE) を適用します。著作権表示は `Copyright (c) 2026 Immutive` です。ソフトウェアの複製物または重要な部分を配布するときは、著作権表示と許諾文を含めてください。パッケージのルートに全文を収録しています。

[パッケージの設定](../src/StructuralView/StructuralView.csproj)でライセンス式に `MIT` を指定し、[共通のビルド設定](../Directory.Build.props)で著作権表示を指定します。検査では配布物の登録情報と両者を照合し、同梱した `LICENSE` がリポジトリの原文とバイト単位で一致することを確認します。公開済みの v0.2.0 のパッケージにはライセンス指定がありません。[採用の記録](https://github.com/Immutive/StructuralView/issues/70)

## 配布前の確認

README と XML、サンプルの識別子に個人情報が含まれていないことを確認します。

配布候補が固まったら、[競合比較の記録](../benchmarks/README.ja.md#他の実装との比較)と候補の間に測定対象の変更があるか確認します。新しい測定が必要なときは[手動の実行手順](../benchmarks/Competitors/README.ja.md)に従い、リリースの作業記録から結果をたどれるようにします。配布用ワークフローは競合比較を実行しません。

## 製品ごとに配布する

[製品別の配布手順](https://github.com/Immutive/Immutive/blob/main/docs/release-route.md) に従います。StructuralView では同じコミットで 6 パッケージと品質報告、Invariants の依存下限、日英のリリースノートを確認します。承認後にだけタグを作成します。レジストリへの送信には別途承認が必要です。

## タグから配布候補を作る

以下は製品別採番を導入する前のタグでの手順です。

[配布用ワークフロー](../.github/workflows/release-package.yml) は、検証済みのコミットを指す既存のタグと、同じタグの添付物がない下書きを対象にします。実行には配布に関する判断が必要です。タグ名は `v0.4.0` のように `v` と ドットで区切った 3 個の整数を使います。開発版の `-alpha.1` などの接尾辞は受け付けません。下書きの `target_commitish` には、タグが指すコミットの完全な SHA を指定します。

1. [作成スクリプト](../eng/pack.py) が変更のない作業ツリー、タグのコミット、パッケージの版と登録情報を照合し、各ファイルを一度だけ作ります。
2. 本体を別のアプリから .NET 10、.NET 11、Linux x64 Native AOT で使い、実行結果を比較します。検証前後の SHA-256 が一致することを確かめます。
3. リモートのタグと下書きを再確認し、検査済みの全ファイルを下書きに添付して、再ダウンロードした内容と比較します。既存の添付物を上書きしません。SHA-256 は実行結果の概要で参照できます。
4. 公開の判断は別に行います。公開後はダウンロードしたファイルの SHA-256 と記録を照合します。

タグに `eng/quality/policy.json` がある場合は [Invariants の品質記録](../eng/quality/README.ja.md)も下書きに添付します。概要から `**Invariants quality SHA-256**` の行もリリースノートに転記し、添付の JSON と照合してください。7 個の nupkg の一覧と NuGet への送信対象には JSON を含めません。再計測で同じ版番号のファイルを作り直しても、検証したファイルの代替には使えません。

7 個を配布するタグでは、開発版と同じ導入検査も実行します。リリースノートには、実行結果の概要にある `**SHA-256**` の行を転記します。これは上記の依存順で、各行を「小文字の SHA-256、空白 2 個、ファイル名、LF」とした一覧全体の SHA-256 です。v0.4.0 など従来のタグには本体ファイルの SHA-256 を使います。一部の添付に失敗した場合は下書きを確認し、添付物がない状態で再実行します。

以下は本体ファイルとその個別の SHA-256 を照合する手順です。履歴を含むリポジトリでタグをチェックアウトし、Release でビルドします。下書きと公開後の両方でファイルを取得し、その都度 2 行目を実行します。環境変数 `PACKAGE` には取得したファイルのパス、`SHA256` には配布用ワークフローに記録された値を指定します。タグ、ビルド結果、埋め込んだ Source Link の情報、README のリンクをオフラインで照合します。

```sh
dotnet build src/StructuralView -c Release
python eng/dev.py check release "$PACKAGE" --sha256 "$SHA256"
```

配布物を確認したら、[利用中の版に合う移行手順](compatibility.ja.md)に進めます。
