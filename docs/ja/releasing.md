# パッケージのリリース

[English](../en/releasing.md) · [開発](development.md) · [パッケージの導入](package.md)

## リリースに使う情報

リリースワークフローは[release.yml](https://github.com/Immutive/ValueCollections/blob/main/.github/workflows/release.yml)です。パッケージのバージョンに`v`を付けたタグのpushで公開を開始します。タグは`Directory.Build.props`の`Version`と完全に一致する必要があります。安定版とプレリリース版で同じ検証を行い、プレリリースの接尾辞がある版はGitHubでもプレリリースとして扱います。

ライセンスはApache-2.0で、`LICENSE`と`NOTICE`を含めます。パッケージのメタデータ、Source Link、リリースのmanifestはタグが指すコミットを記録します。公開後のバージョンタグは変更しません。

## 検証とdry-run

PRでは、Linuxでの通常検証、同一アーカイブを使ったWindowsの.NET Framework検証、リリース準備を実行します。release-candidateのartifactには、検証したNuGetパッケージ、チェックサム、manifestを含めます。この事前検証ではGitHub Releaseを公開しません。

リリースワークフローには、手動の`workflow_dispatch`によるdry-runもあります。選択したコミットと、そのコミット内のパッケージバージョンを使い、候補成果物の準備まで実行します。バージョンタグを作る前に、ワークフローの結果とartifactを確認できます。

## 公開手順

1. `Directory.Build.props`の`Version`を変更し、レビューとCIを通して`main`へ取り込みます。
2. 公開するバージョンを持つ、検証済みのmainコミットを選びます。
3. バージョンと一致するタグを作り、pushします。バージョンが`0.1.0-alpha.1`の場合は、次の`VERIFIED_MAIN_COMMIT`を実際のコミットIDに置き換えます。

```bash
git tag v0.1.0-alpha.1 VERIFIED_MAIN_COMMIT
git push origin refs/tags/v0.1.0-alpha.1
```

4. ワークフローがタグのソースを検証し、候補成果物を準備して、GitHub Releaseへassetを添付します。実行結果と公開されたassetを確認してください。

公開ジョブはリポジトリの短命な`GITHUB_TOKEN`を使います。NuGetのAPIキーや個人アクセストークンは不要です。検証には読み取り権限、Releaseの公開には`contents: write`を割り当てます。

## 中断した公開の再実行

既存のReleaseとassetが、対象コミットと内容に一致する場合はタグのワークフローを再実行できます。内容の異なるassetを暗黙に上書きしません。不一致を調べ、パッケージの変更が必要な場合は新しい版を公開します。

利用者は`SHA256SUMS`でダウンロードしたassetの内容を照合できます。manifestには識別情報と生成元を記録します。チェックサムは発行者の電子署名ではありません。
