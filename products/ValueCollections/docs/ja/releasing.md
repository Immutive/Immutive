# パッケージのリリース

> **旧リポジトリの手順を記録した資料です。** 現在は [モノレポの配布手順](https://github.com/Immutive/Immutive/blob/main/docs/release-route.md) に従い、タグに `valuecollections/vX.Y.Z` を使います。以下の旧ワークフローから配布しないでください。

[開発](development.md) · [パッケージの導入](package.md)

## 採番と試用範囲

`Immutive.ValueCollections` は Analyzer を同梱して独立採番します。`eng/products.json` は対象 ID とタグの接頭辞を定め、版は `Directory.Build.props` の `Version` だけで管理します。候補作成と再検証では、対象の追加、接頭辞の変更、版の二重指定を拒否します。

通常の試用には、CI の `release-candidate` を取得してチェックサムを照合し、隔離したローカル NuGet ソースから復元します。GitHub Packages は複数の開発環境で RC を共有する必要があるときの任意の配布先です。利用前に配布の承認、閲覧権限、残容量と保持期限を確認します。通常の PR ではこのレジストリへ送信しません。NuGet.org への配布には別途承認が必要です。

## リリースに使う情報

リリースワークフローは[release.yml](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/.github/workflows/release.yml)です。バージョンタグのpush、またはレビューしたリリース要求の`main`へのコミットで公開を開始します。タグは`Directory.Build.props`の`Version`に`v`を付けた名前と完全に一致する必要があります。安定版とプレリリース版で共通の検証を行い、安定版ではさらに最新の公開用測定データを確認します。プレリリースの接尾辞がある版はGitHubでもプレリリースとして扱います。

ライセンスはApache-2.0で、`LICENSE`と`NOTICE`を含めます。パッケージのメタデータ、Source Link、リリースのmanifestはタグが指すコミットを記録します。公開後のバージョンタグは変更しません。

## 検証とdry-run

PRでは、Linuxでの通常検証、同一アーカイブを使ったWindowsの.NET Framework検証、リリース準備を実行します。release-candidateのartifactには、検証したNuGetパッケージ、チェックサム、manifest、[品質報告書](quality.md)の `quality.zip` を含めます。manifest は検証した nupkg と品質報告書の SHA-256 を記録し、SHA256SUMS はこの両方と manifest を照合します。この事前検証ではGitHub Releaseを公開しません。

リリースワークフローには、手動の`workflow_dispatch`によるdry-runもあります。選択したコミットと、そのコミット内のパッケージバージョンを使い、候補成果物の準備まで実行します。バージョンタグを作る前に、ワークフローの結果とartifactを確認できます。

## バージョンタグによる公開

1. `Directory.Build.props`の`Version`を変更し、レビューとCIを通して`main`へ取り込みます。
2. 公開するバージョンを持つ、検証済みのmainコミットを選びます。
3. バージョンと一致するタグを作り、pushします。バージョンが`1.0.0-rc.1`の場合は、次の`VERIFIED_MAIN_COMMIT`を実際のコミットIDに置き換えます。

```bash
git tag v1.0.0-rc.1 VERIFIED_MAIN_COMMIT
git push origin refs/tags/v1.0.0-rc.1
```

4. ワークフローがタグのソースを検証し、候補成果物を準備して、GitHub Releaseへassetを添付します。実行結果と公開されたassetを確認してください。配布物を再取得してチェックサム、report と nupkg の版・コミット・ハッシュ、ZIP 内の測定記録を確認します。

公開ジョブはリポジトリの短命な`GITHUB_TOKEN`を使います。NuGetのAPIキーや個人アクセストークンは不要です。検証には読み取り権限、Releaseの公開には`contents: write`を割り当てます。

## mainへのリリース要求による公開

レビュー対象の変更として、`.github/release-request.json`を追加または更新します。ファイルには次の2項目だけを指定し、バージョンを`Directory.Build.props`と一致させます。

```json
{
  "schema": 1,
  "version": "1.0.0-rc.1"
}
```

PRの検証成功後に`main`へ取り込みます。このファイルを変更するmainへのpushが、リリースワークフローを開始します。**そのmainコミットを、パッケージとバージョンタグの生成元にします。** ワークフローは同じパッケージでmodernとFrameworkの完全検証を実行し、候補成果物を準備してから、公開ジョブに書き込み権限を与えます。

要求の処理では、リポジトリ、mainのpushイベント、checkoutのコミット、作業ツリー、コミットされた要求、パッケージのメタデータ、検証レポート、manifest、チェックサムを確認してからタグを作ります。タグが存在しない場合だけ作成し、ローカルとリモートの両方で対象コミットを照合します。既存タグが別コミットを指す場合は停止し、タグを移動しません。タグの確認後にmanifestを更新し、タグのワークフローと同じdraft作成・upload・digest照合で公開します。

タグの作成にはrunnerの短命な`GITHUB_TOKEN`を使います。[このトークンによるpushは別のワークフローを開始しない](https://docs.github.com/en/actions/concepts/security/github_token)ため、同じ公開ジョブでリリースを完了します。手動の`workflow_dispatch`はdry-runのままで、PRからは公開しません。

要求ファイルは残しておき、次のリリース要求でバージョンを更新します。通常のソース変更では、この公開経路は起動しません。ファイルの整形や削除も起動条件の変更に含まれますが、要求の欠落・形式不正・バージョン不一致はタグ作成前に失敗します。

## 中断した公開の再実行

既存のReleaseとassetが、対象コミットと内容に一致する場合は、同じタグまたはmain要求のワークフローを再実行できます。内容の異なるassetを暗黙に上書きしません。不一致を調べ、パッケージの変更が必要な場合は新しい版を公開します。

利用者は`SHA256SUMS`でダウンロードしたassetの内容を照合できます。manifestには識別情報と生成元を記録します。チェックサムは発行者の電子署名ではありません。

1.xのCIでは実パッケージをチェックサム照合済みの公開1.0.0と比較する。安定版preflightでは性能関連入力の不一致や公開用測定データの不整合を拒否する。


## NuGet.orgへの正式配布

[Trusted Publishing](https://learn.microsoft.com/ja-jp/nuget/nuget-org/trusted-publishing)を利用する。NuGet.orgの個人アカウントから所有者 `Immutive` のポリシーを作成し、Repository Owner=`Immutive`、Repository=`ValueCollections`、Workflow File=`publish-nuget.yml`、Environment=`nuget-org`、対象パッケージ=`Immutive.ValueCollections`、新規パッケージおよび新バージョンの公開に必要な権限のみを設定する。GitHub側の環境はmainからの公開に限定する。長期APIキーは登録しない。

1. GitHub Releasesの正式版が公開済みであることを確認する。開発版・プレリリースは対象外。
2. ActionsのPublish stable package to NuGet.orgをmainから手動実行し、`tag`に正式版タグを指定する。既定の`dry_run=true`では認証・公開せず、タグ・成果物（1.0.2 以前は3点、以後は品質報告書を含む4点）・チェックサム・パッケージメタデータを照合する。
3. 検証成功後、同じタグで`dry_run=false`、`nuget_user`にポリシーを作成した個人のNuGet.orgユーザー名（メールアドレスではない）を指定して実行する。OIDC認証の直前に再取得・再照合し、検証済みパッケージだけを送信する。重複は失敗として扱う。公開失敗時はNuGet.orgの実状態を確認してから再実行する。
4. 公開ページで所有者・バージョンを確認し、公開フィードからの導入・実consumer検証を行い、Issue #70と#7を更新する。公開登録後のNuGet.org署名等によってアーカイブ全体のハッシュが変わり得るため、署名を除くパッケージ内容も照合する。


### レビュー済みmain要求によるNuGet.org配布

手動実行権限を持つブラウザや長期APIキーを必須にしないため、レビューする `.github/nuget-publication-request.json` のmainへの変更でも起動できる。例は **dry-run** でありNuGet.orgに送信しない。

```json
{
  "schema": 1,
  "tag": "v1.0.0",
  "dry_run": true,
  "nuget_user": ""
}
```

正式公開する場合は、公開許可および同じタグでのdry-run成功を確認した上で `dry_run: false`、個人のNuGet.orgユーザー名を指定する。PR自体では公開しない。この4項目を厳密に検証し、mainのコミットされた要求以外を使わない。通常のソース変更で公開を起動しない。検証・公開ジョブ間でもパッケージのSHA256を照合する。

### 公開フィードの検証

検証ジョブはNuGet.org V3サービスインデックスからパッケージ配布URL・検索URLを取得し、対象版が未公開であることを確認する。既存IDの場合は検索結果の所有者がImmutiveのみでなければ失敗する（初回IDの取得保証ではない）。公式仕様は[Package Content](https://learn.microsoft.com/nuget/api/package-base-address-resource)・[Search](https://learn.microsoft.com/en-us/nuget/api/search-query-service-resource)を参照。

公開成功後はOIDC権限なしの独立ジョブで最大15分程度インデックス登録を待つ。公開検索で所有者と版、GitHub Releaseとの全ZIPエントリ内容（NuGet.orgが付与する署名のみ別扱い）、NuGet署名、埋め込みPDBとSource Link、公開フィードのみから隔離復元した実consumerとAnalyzerの誤用検出を検証する。復元したnupkgのハッシュも公開フィードから取得したものと照合する。公開後検証が失敗した場合は公開を再実行せず、公開状態と失敗ジョブを調べ、`verify-public-feed`ジョブのみを再実行する。

## GitHub Packages で RC を検証する

[GitHub Packages RC](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/.github/workflows/github-packages.yml) は main から手動実行します。既定の `check` では `X.Y.Z-rc.N`（X と N は1以上）を作り、実パッケージで利用例を検証します。検査済みの nupkg を Actions 成果物に14日間保持します。登録や削除は行いません。公開リポジトリの成果物は非公開レジストリと閲覧範囲が異なるため、機密情報を含めないでください。

公開済みの版より新しい候補を使います。同梱 Analyzer と本体は同じ版で検査します。Linux の RC 検査は Windows での検証や正式な品質評価とは区別します。

非公開の GitHub Packages に登録する場合に限り、対象、依存版、容量・予算、アクセス権と[10世代の保持規則](https://github.com/Immutive/.github/blob/main/docs/releases.md)を確認します。承認後に `publish` を選び `PRIVATE-RC-10` と入力します。登録ジョブは同じ実行で検証した原本を使います。全件の再取得と SHA-256 照合後に、製品単位で最新10世代を残します。失敗時は反映を待ち、同じ実行の失敗ジョブだけを再実行します。NuGet.org への送信やタグの作成は行いません。
