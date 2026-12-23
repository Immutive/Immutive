# モノレポで配布候補を準備する

[Product release preparation](../.github/workflows/release-route.yml) の担当範囲は、検証したファイルを製品別に分けて引き継ぐところまで。タグの作成、GitHub Release・GitHub Packages・NuGet.org への送信や削除、公開権限の変更は行わない。[組織の公開方針](https://github.com/Immutive/.github/blob/main/docs/releases.md) と [4製品の台帳](../eng/products.json) を参照する。旧 ValueCollections の `v` は履歴用。モノレポでは `valuecollections/v` を使う。

## 製品を一つ選ぶ

main の手動実行で、製品キー、開発ツリーに設定済みの版、想定する配布先を指定する。新しい版を作るときは、先に製品の設定と変更理由を PR でレビューする。既存パッケージの版を上書きする入力はない。

| 想定先 | 照合する範囲 |
|---|---|
| `rehearsal`（既定） | 全製品の現行版を試せる。同じ版番号の移行ビルドはここに限定し、外部用に流用しない |
| `github-release` / `nuget.org` | 製品別の正式タグ案と1.x以上の安定版。下記の初回プレビューに限り GitHub Release のみを許可する。StructuralView は6 ID 全てを同じ版で扱い、Invariants の安定版下限を要求する |
| `github-packages` | 1.x以上の `X.Y.Z-rc.N` だけ。非公開を前提に原本をここから共有しない。安定版に転用しない |

[Immutability の初回候補](immutability-release.md)は `1.0.0-preview.1` のみを GitHub プレリリース用に準備できる。配布用に取り分けた nupkg を両 SDK で復元し、診断結果を品質 JSON に記録する。タグ作成と公開は下書きの照合後に別途承認する。

旧 StructuralView 0.4.0 と ValueCollections 1.0.2 を含む旧版は [移行時の記録](../eng/cutover.json) で照合する。モノレポの製品別タグと合わせ、同版以下の安定版・その RC を外部用候補から除外する。

PR と main でこの経路を変更すると、9パッケージを一度作り、Source Link、利用側、最低依存版と上位版を検査する。4製品の各候補を分離して再照合し、原本は残さない。手動実行で外部用候補を選んだ場合は、main 先端の製品別 CI で対象の Ubuntu と Windows が成功したことも照合する。Invariants では StructuralView の成功も必要。対象検査が省略されたコミットは受け付けない。

手動実行でもファイル共有は既定で無効。安定版原本の外部閲覧が明示的に承認された場合だけ `share_candidate` で7日間保持できる。公開リポジトリの Actions 成果物は第三者がダウンロードできる。非公開 RC・リハーサル・Immutability プレビューはいずれも Actions から共有不可。保管が必要ならアクセスを管理した検証環境で下記の原本を保持する。

## 引き継いだ原本を照合する

作成元のコミットを全履歴・タグ付きでチェックアウトし、クリーンな作業ツリーで実行する。以下は検証済み main から Immutability のプレビュー原本を準備する例。PR での予行では `--check-main` を外し、想定先を `rehearsal` にする。予行の原本は添付しない。

```sh
work=$(mktemp -d)
commit=$(git rev-parse HEAD)
python3 eng/integrate.py --feed "$work/feed"
python3 eng/mixed_trial.py --feed "$work/feed"
python3 eng/release_route.py prepare --check-main --feed "$work/feed" --out "$work/review" \
  --commit "$commit" --product immutability --version 1.0.0-preview.1 --destination github-release
```

受け手は再 pack しない。引き継いだディレクトリを `review` に、準備時の記録から別途取得した release.json の SHA-256 を `digest` に設定する。製品・版・想定先も承認対象と照合する。外部用の準備を手元で再現するときは作成時に `--check-main` を付ける。

```sh
python3 eng/release_route.py verify --out "$review" --digest "$digest" \
  --commit "$commit" --product immutability --version 1.0.0-preview.1 --destination github-release
```

`release.json` は製品、コミット、版、想定先、タグ案、各 nupkg と [候補品質記録](../assurance/README.ja.md) のハッシュを固定する。品質記録の未確認項目を合格にしない。原本の紛失・期限切れ・不一致時は保留し、新しい候補を改めて検査する。

## GitHub Releases で更新を判断できるようにする

1. 公開単位は製品と版の組。例えば ValueCollections のタグ形式は `valuecollections/vX.Y.Z`。StructuralView の6件は同じ Release にまとめる。組織全体の「Latest」を各製品の最新として使わず、ドキュメントからは該当する製品タグへ直接リンクする。旧版の再公開や版の再利用はしない。
2. 新しいタグを作る前に、全履歴とタグを取得し、`github-release` 用に作った原本で以下を実行する。手動の準備ジョブでも同じ本文案をサマリーに載せる。ファイルや権限の変更、GitHub 上のドラフト作成は行わない。

```sh
python3 -B eng/release_route.py notes --out "$review" --digest "$digest" \
  --commit "$commit" --product "$product" --version "$version" --destination github-release
```

3. タイトルは製品名と版。生成した本文案に日英で対象者、変更点、移行例、依存下限、制約、未確認範囲を記入し、該当版のガイドと品質報告を結ぶ。比較リンクは同一製品の直前タグからのリポジトリ全体の差分なので、無関係な製品の変更は本文に含めない。最初の製品タグでは比較リンクを省く。
4. 安定版では承認したタグとドラフト、初回プレビューではタグ案と非公開ドラフトを用意したら下記の照合を行う。添付は `release.json` と各パッケージの nupkg・品質 JSON。1パッケージなら3点、6パッケージなら13点。すべて一致し、記入漏れがないことをレビューしてから、承認された範囲で公開する。公開済みの原本は差し替えない。候補の品質記録を配信確認の実績として扱わない。
5. 再取得・復元後に検証結果を記録する。NuGet.org は別の承認と取得確認が済むまで導入先として案内しない。旧 StructuralView 0.4.0 と ValueCollections 1.0.1・1.0.2 は一覧非表示・非推奨で、現行の導入対象から除外する。

## 公開元を切り替える前の残件

1. [移行記録](retirement.md)に沿って旧タグと退避した配布物を照合する。新しい版の nuspec の projectUrl と RepositoryUrl が移行先を指すことも確認する。旧版用の検証入力は新規配布に使わない。対象版の既発行・未反映・予約状況と全 ID の所有権を実レジストリで同期直前にも確認する。手元のタグだけで配布可否は決まらない。
2. 製品別の品質・互換性・対応環境・依存下限の実配布を確認し、公開元、保護環境、署名、権限、製品、版、検証済みハッシュを配布先ごとに承認する。GitHub Release と NuGet.org は別承認。NuGet.org の Trusted Publishing で対象リポジトリとワークフローを照合する。GitHub Release 後の NuGet.org 送信は既存原本を再取得して比較し、二度目の候補作成をしない。
3. GitHub Packages は[共通側の許可先](https://github.com/Immutive/.github/blob/main/tools/rc_delivery.py)、関連先、アクセス範囲と容量、直近10世代保持・依存下限を確認する。Invariants の混合版検査は現在、安定版形式だけに対応する。RC に未対応の検査がある場合は保留する。
4. 承認された送信経路を製品ごとに有効化してから切り替える。旧経路との二重送信を防ぐ。配布後の再取得、署名・内容・復元・品質報告の照合まで旧配布資産と復帰手段を維持する。失敗時は追加送信を止め、既発行分を上書きせず、原本と配布状況を確認する。

## GitHub Release のドラフトへの引継ぎを照合する

[読取専用の照合](../eng/release_handoff.py)は、配布先を `github-release` として準備した後に使う。

### 初回プレビュー

アクセスを制限した環境で原本を保管し、対象コミット、準備時のダイジェスト、ドラフト ID を指定する。リモートに同名タグがないことを確認してから、完全な SHA を指定してプレリリースの下書きを作成する。下記の照合を添付前後に実行する。

```sh
python3 -B eng/release_handoff.py --review "$review" --draft "$draft" \
  --product immutability --version 1.0.0-preview.1 --commit "$commit" --digest "$digest"
```

タグ案での照合は `tag_verified=false`。公開の承認後にタグを作成したら参照先の一致を再確認する。

### 安定版

対象は明示的に共有を承認した Actions 成果物と、別途承認・作成されたタグおよび非公開ドラフト。ドラフトの対象はブランチ名でなくコミットの完全な SHA を指定する。準備段階では実タグ・ドラフトを作成しない。PR のテストは模擬応答だけで検査する。

信頼できる検証環境で対象コミットをチェックアウトする。原本 ZIP を再圧縮せず、GitHub の準備実行 ID・試行番号・成果物 ID・リリース ID と、別経路で確認した製品キー・版・コミット・実行サマリーの `release.json` の SHA-256 を指定する。GitHub CLI はリポジトリ・Actions・対象ドラフトの読み取りに使う。

```sh
python3 -B eng/release_handoff.py --archive "$zip" --run "$run" --attempt "$attempt" \
  --artifact "$artifact" --draft "$draft" --product "$product" --version "$version" \
  --commit "$commit" --digest "$digest"
```

手動実行の成功、main、ソース、成果物の有効期限・ZIP ハッシュ、展開経路、全ファイル、実タグの参照先を照合する。照合時に許す同版タグは承認 SHA に解決できる対象タグだけ。ZIP とパッケージの検査上限は各128 MiB。想定外の添付、重複、サイズ・ダイジェストの相違、不明な状態では停止する。

照合対象の添付名は `release.json`、各 nupkg、各 `quality/<ID>.json` のファイル名部分。空・部分添付のドラフトでは `missing` が不足名、`matched` が一致数となる。全件一致の `complete=true` でも `publication=false`。照合時点の一覧であり、送信・公開の許可や品質の最終判定は含まない。承認後も添付直前と直後に再照合し、原本の置換を禁止する。送信・再取得・公開の実行経路は別に扱う。
