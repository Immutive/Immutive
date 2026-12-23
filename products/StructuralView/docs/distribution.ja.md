# 配布物とソースを照合する

[English](distribution.md) ・ [ガイド一覧](README.ja.md)

本体パッケージ `Immutive.StructuralView` には .NET 10 用の本体 DLL と XML、ソース生成器の DLL、README、LICENSE、NuGet の登録情報を収録します。生成器のビルド時に使う Microsoft.CodeAnalysis.CSharp 4.14.0 は `PrivateAssets="all"` です。Roslyn の DLL やソースは同梱せず、利用側に追加の実行時パッケージを要求しません。ビルド依存や同梱物を変えるときは再配布の条件と必要な表示を再確認します。

Git で取得したソースから [検証手順](verification.ja.md) を実行すると、[配布物の検査](../eng/verify_distribution.py) が実際の nupkg を開きます。

- ファイル一覧と重複、パッケージ名、版、作成者、リポジトリとコミット、依存関係を確認します。両 DLL と XML のバイト列をビルド結果と照合します。
- 両方の DLL に Portable PDB を埋め込みます。[デバッグ情報の検査](../eng/SourceLink/Program.cs)で PDB の識別子を CodeView と照合し、埋め込んだ生成ファイルのチェックサムを確認します。
- 同梱する日英両方の README をそれぞれの原稿（[日本語版](../src/StructuralView/README.ja.md)）と照合します。

## 開発版をローカルで試す

v0.4.0 の配布物は本体のみです。開発中の検証・編集・UI を試す場合は、検査するコミットをチェックアウトし、リポジトリのルートで次のコマンドを実行します。出力先には存在しないディレクトリを指定します。C# や Razor のソースがコミットと異なる場合は Source Link の照合で止まります。

```sh
python eng/dev.py check packages --output artifacts/packages
```

[パッケージ構成](../eng/package_set.py)に従い、本体、`Immutive.Invariants`、`Validation`、`Editing`、`Blazor`、`WinForms`、`Wpf` の順で、共通のプレリリース版を付けた 7 個の nupkg を作成します。各ファイルの依存関係、XML ドキュメント、ソースのコミットを照合し、各パッケージを単独で参照したプロジェクトで生成コードをビルドします。デスクトップ UI の実行検査には Windows が必要です。

7 個の実行時 DLL と 2 個の生成器 DLL には [Release ビルド](../src/Directory.Build.props)で Portable PDB を埋め込みます。検査は nupkg を直接開き、各 DLL の CodeView、Source Link のコミット、C# と Razor のファイル名・内容、埋め込んだ生成ファイルを確認します。開発版の一時ビルドでは、生成した C# に限りプロジェクト別の `/_1/obj/` 以下も使います。共有ソースも Git の同じコミットで照合します。

不変条件を検証するファクトリだけを生成する場合は `Immutive.Invariants` を参照します。生成器とアナライザーを同梱しており、StructuralView 本体は不要です。本体だけを参照しても Invariants は導入されません。

スキーマを使った検証には `Immutive.StructuralView.Validation`、編集には `Immutive.StructuralView.Editing` を直接参照します。UI には対応するアダプターを指定します。出力したディレクトリを NuGet の取得元に追加し、コマンドの最後に表示される版に統一してください。Validation は本体と Invariants に依存し、両方の生成器を利用できます。Blazor や Windows 向けの Microsoft 製パッケージは NuGet.org から取得できます。

## 未公開の 1.0.0 候補を検査する

確認するコミットで [Unpublished candidate](../.github/workflows/candidate.yml) を実行します。Linux で版を 1.0.0 に指定し、7 パッケージを一度だけ作成してデバッグ情報を検査します。検査用の成果物の保存期間は 14 日です。プロジェクトの版やタグは変更せず、NuGet・Releases・Pages に公開する操作も行いません。

同じ実行の[パッケージ別候補検証記録](../eng/candidate-quality.ja.md)を確認できます。混在試験では同じソースから別の版として作成した Invariants でもビルド済みクライアントを実行します。公開版との互換性は別途検証します。

手元で実行する場合は Linux x64 で変更のない作業ツリーから始め、新規のディレクトリを指定します。Windows でも**同じコミット**を取得し、同じパスに 7 ファイルすべてをコピーします。`HASH` は `pack` が表示した一覧全体の SHA-256 に置き換えます。各検査は利用前に 7 ファイルが一覧と一致することと、ビルド元のコミットを確認します。

```sh
python eng/dev.py check candidate pack --feed artifacts/candidate
python eng/dev.py check candidate apps --feed artifacts/candidate --sha256 HASH
python eng/dev.py check candidate website --feed artifacts/candidate --sha256 HASH
python eng/dev.py check candidate desktop --feed artifacts/candidate --sha256 HASH
```

- **Linux x64**。`apps` で SDK 10 の利用例、.NET 10・11 のガイド例、生成したファクトリ、編集、Blazor の描画、Core の Native AOT を検査します。`website` には [Chromium の準備](../website/operations.ja.md)が必要です。パッケージの版を固定して日英サイトを生成し、復元したファイル、API リファレンス、サンプル ZIP とブラウザーでの動作を照合します。
- **Windows**。`desktop` で .NET 10・11 の WinForms、WPF とクリップボードを検査します。

`apps` では Editing 経由のアナライザーを含め、生成器の正常利用と誤用を検査し、行の抽出・単位変換・Blazor の描画を計測します。[Core の比較](../eng/paired/run.py)では同じ nupkg の生成・Reflection・選択を計測します。候補が固まったら `python eng/paired/run.py artifacts/candidate/Immutive.StructuralView.1.0.0.nupkg --external` を手動で実行して外部 4 製品と比べます。時間と割り当ての比較は結果が一致する条件に限ります。入力、結果と除外理由は `artifacts/paired` で確認できます。[より広い競合比較](../benchmarks/Competitors/README.ja.md)は別途ソースからビルドします。

Windows で実際の候補を試すには、その実行の `candidate-DesktopPlayground-win-x64-` で始まる ZIP をすべて展開します。`BUILD.txt` のコミットと一覧の SHA-256 を照合し、`DesktopPlayground.exe` を起動します。実行に必要な 6 個の Immutive DLL は各 nupkg とバイト単位で照合します。Blazor とコンパイル専用の生成器はこのアプリの実行には不要です。タイトルには両 UI の表示倍率と Windows のコントラスト設定を表示します。[自動検査](verification.ja.md)と実機での確認を区別してください。

対象コミット、ワークフロー、ハッシュ、実機確認の残件を [#16](https://github.com/Immutive/StructuralView/issues/16) に記録します。公開前にはタグから作成した配布物を改めて確認します。

## インストールした版をデバッグする

v0.4.0 では本体とソース生成器のそれぞれにデバッグ情報を埋め込んでいます。デバッガーで Source Link を有効にしてください。IDE が外部コードをスキップする場合は、ライブラリ内にステップインできるように設定します。デバッガーはビルド時のコミットを指定して GitHub からソースを取得できます。生成ファイルは埋め込んだ PDB に含まれます。別途シンボルパッケージを用意する必要はありません。ソースのパスは `/_/src/` で始まるように正規化し、CodeView には PDB のファイル名だけを記録します。

ダウンロードしたパッケージを調べる場合は、同じ版のタグをチェックアウトし、ファイルを `packages` に置いてリポジトリのルートで次のコマンドを実行します。

```sh
python3 eng/verify_source_link.py packages/Immutive.StructuralView.0.4.0.nupkg --online
```

[Source Link の検査](../eng/verify_source_link.py)では、各 PDB にあるソースのパスと SHA-256 を、同じコミットの Git の内容と照合します。`--online` を付けると、GitHub から対象ファイルを取得し、内容も照合します。通常の CI では手元の照合を行い、配布ワークフローではアップロード前に両方を検査します。

## パッケージからガイドを開く

NuGet のクライアントでは、手元にリポジトリがなくても README を読めます。そこで、英語版と日本語版のどちらにも HTTPS の絶対 URL を使います。[パッケージの作成時](../src/Directory.Build.props)に、言語の切り替えと GitHub の資料へのリンクをパッケージのコミットに固定します。NuGet には `README.md` が表示され、パッケージには `README.ja.md` も含まれます。英語の一覧は `docs/README.md`、日本語の一覧は `docs/README.ja.md` です。開発が進んでも、そのパッケージを作った時点のガイドが開きます。

GitHub Pages は `main` で検証を通過した変更を反映します。現在の入門は**配布版 v0.4.0** が対象です。ページに記載した版を確認してください。開発が先に進んだ場合も、パッケージの版固定リンクから配布時点の説明を読めます。

[導入手順の検査](../eng/verify_usage.py)では、オンラインガイド一覧の URL を言語ごとに確認し、版を固定したリンクの言語と参照先を同じコミットのファイルと照合します。相対リンク、`main` へのリンク、存在しないファイルへのリンクは検査でエラーになります。この照合で GitHub への接続は不要です。

## 入手したファイルを確かめる

[GitHub Releases](https://github.com/Immutive/Immutive/releases/tag/structuralview/v0.4.0) から nupkg を取得します。ダウンロード先で次のコマンドを実行し、リリースノートに記載された SHA-256 と照合します。

```sh
sha256sum Immutive.StructuralView.0.4.0.nupkg
```

リリースノートの SHA-256 は GitHub から取得したファイルの値です。NuGet.org では公開時にリポジトリ署名が加わるため、ファイル全体のハッシュ値は変わります。NuGet.org で配布された版では[署名を検証して内容を照合](../eng/README.ja.md#github-の配布物を-nugetorg-で公開する)します。`.signature.p7s` 以外の全ファイルが GitHub の配布物と一致することを確認します。

PowerShell では `Get-FileHash Immutive.StructuralView.0.4.0.nupkg -Algorithm SHA256` を使えます。照合先は v0.4.0 のリリースノートです。

### v0.2.0 の基準を照合する

手動の[性能比較](assurance.ja.md)で使う v0.2.0 の SHA-256 は `96a6d5c433bd4abaaf5b0a4dd6de838d0f48762baecba1fa4885612547c59dae` です。別の版では、その版のリリースノートに記載された値を使ってください。

## 利用条件を確認する

この版の本体とソース生成器には [MIT License](../LICENSE) を適用します。著作権表示は `Copyright (c) 2026 Immutive` です。ソフトウェアの複製物または重要な部分を配布するときは、著作権表示と許諾文を含めてください。パッケージのルートに全文を収録しています。

[パッケージの設定](../src/StructuralView/StructuralView.csproj)でライセンス式に `MIT` を指定し、[共通のビルド設定](../Directory.Build.props)で著作権表示を指定します。検査では配布物の登録情報と両者を照合し、同梱した `LICENSE` がリポジトリの原文とバイト単位で一致することを確認します。公開済みの v0.2.0 のパッケージにはライセンス指定がありません。[採用の記録](https://github.com/Immutive/StructuralView/issues/70)

## 配布前の確認

README と XML、サンプルの識別子に個人情報が含まれていないことを確認します。

配布候補が固まったら、[競合比較の記録](../benchmarks/README.ja.md#他の実装との比較)と候補の間に測定対象の変更があるか確認します。新しい測定が必要なときは[手動の実行手順](../benchmarks/Competitors/README.ja.md)に従い、リリースの作業記録から結果をたどれるようにします。配布用ワークフローは競合比較を実行しません。

## 製品ごとに配布する

最初に `python eng/dev.py check products` で [製品定義](../eng/products.json)を確認します。開発中の 0.x は未公開の検査専用です。製品別の配布は v1 から始めます。初回は `InvariantsVersion` を決め、単独の `invariants/vX.Y.Z` を検証します。StructuralView は `Version` を使い、`structuralview/vX.Y.Z` で本体、Validation、Editing、Blazor、WinForms、Wpf の 6 件を同時に配布します。既存のタグは変更しません。

Validation が必要とする最小の公開済み Invariants を `invariantsMinimum` に指定します。新しい Invariants が出ても自動で引き上げません。正式版では下限のタグ、品質記録、NuGet.org の署名と配布内容を確認し、その版の原本でコンパイルします。未公開のリハーサルでは、代わりに隔離した 1.0.0 を使って 1.1.0 の 6 件を作り、利用側から復元します。混在版の検査は 1.0.1 への更新も試します。どちらも今回のソースを使うため、過去の公開版との互換性を保証しません。

製品ごとに、検査済みのコミットを指すタグと空の下書きを用意し、[配布用ワークフロー](../.github/workflows/release-package.yml)を実行します。下書きの対象には完全なコミット SHA を指定します。承認時に実行結果の `**SHA-256**` と `**StructuralView quality SHA-256**` または `**Invariants quality SHA-256**` を添付物と照合し、リリースノートに転記します。各 ID の `.quality.json` には対象版と検査範囲があります。Windows 実行や性能を含まない検査を、それらの合格として扱いません。

GitHub Release と NuGet.org の公開は個別に承認します。公開対象の製品と版、原本のハッシュを固定します。一部の送信に失敗した場合は反映を待ち、公開済みの署名、所有者、内容を再照合してから不足分だけを送信します。通常は 14 日間の Actions 成果物を使います。GitHub Packages の利用は権限と容量を確認した承認済みの RC に限ります。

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
