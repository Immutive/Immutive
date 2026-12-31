# 製品タグで GitHub Release を公開する

**権限を持つ担当者が、現在の main 先端を対象に [Product tag release](../.github/workflows/release-route.yml) を手動実行するか、新規の製品タグを push すると、その製品・版の GitHub Release 公開を承認したことになる。** どちらも同じ CI が検査から公開、再取得までを行う。PR のマージや main の検査成功だけではパッケージを公開しない。試験には[公開しない予行](#公開せずに試す)を使う。

どちらの方法でも、CI は同じファイルを両 OS で検査するために Actions 成果物として1日間保持する。公開リポジトリの成果物は Release 公開前や後続検査の失敗時にも第三者が取得できる。公開可能なファイルだけを対象にする。

[共通方針](../policy/development.md) ・ [品質報告](quality.md) ・ [公開方式と容量の評価](release-evaluation.md) ・ [製品台帳](../eng/products.json) ・ [Immutability の配布判断](immutability-release.md)

## 公開前の必須検査

製品のタグはリリース単位を指定する。全12パッケージを一時フィードで組み合わせ、依存下限と異版を検証する。配布対象のファイルは Linux と Windows で同じものを検査する。StructuralView と Invariants は利用側、品質、Native AOT の検査を行う。ValueCollections は [1.0.0 の原本](https://github.com/Immutive/Immutive/releases/tag/valuecollections/v1.0.0)との API 互換性、Linux と Windows の同一バイト照合を必須にする。該当ジョブの失敗、取消、スキップは公開を止める。週次検査はタグや Release を作らない。

移行した旧版の9件は[当時の配布物](retirement.md)を保持する。新たな版の採番には旧安定版を含める。移行前の alpha と RC は直前の安定版との比較リンクには使用しない。

## タグを付ける前に

1. 製品の設定にある版と変更理由、互換性、依存下限、検査結果を PR で確認する。初回安定版は製品ごとに保証範囲と以後の比較基準を決める。
2. 同じ PR で `releases/<タグ名>.md` をレビューする。[Immutability の Alpha 候補](../releases/immutability/v1.0.0-alpha.1.md)のように、`## English` と `## 日本語` の各節で対象者、変更点、移行例、必要な依存版、制約、未確認事項、ガイドと品質記録を示す。CI が `__COMMIT__` を対象コミットの完全な SHA、`__CI_URL__` を今回の実行 URL に置き換える。変更の比較元は同じ製品の直前の安定版とする。
3. マージ後に main 先端の SHA、製品、版、同名のタグ・Release（下書きを含む）の有無を確認する。タグ名は台帳の `tagPrefix` と版を連結する。タグを動かしたり、既存版を再利用したりしない。

| 製品 | タグ | 公開単位と条件 |
|---|---|---|
| StructuralView | `structuralview/vX.Y.Z[-段階.N]` | 同じ版の6パッケージ。安定版は Invariants の最低依存版も v1+ の安定版が必要 |
| Invariants | `invariants/vX.Y.Z[-段階.N]` | 1パッケージ。Invariants を使う StructuralView も検査する |
| ValueCollections | `valuecollections/vX.Y.Z[-段階.N]` | 1パッケージ。旧リポジトリの `v` は履歴用 |
| Immutability | `immutability/vX.Y.Z[-段階.N]` | 1パッケージ。安定版は [1.0.0、1.0.1、1.1.0 の GitHub Release](immutability-release.md) のみ許可。両レジストリへの送信は無効 |
| Purity | `purity/v1.0.0`、`purity/v1.1.0-alpha.1`、`purity/v1.1.0-alpha.2`、`purity/v1.1.0-alpha.3` | [初回安定版](../releases/purity/v1.0.0.md) と [標準 API の拡張](../releases/purity/v1.1.0-alpha.1.md)、[契約辞書](../releases/purity/v1.1.0-alpha.2.md)、[作用の分類](../releases/purity/v1.1.0-alpha.3.md) の各1パッケージを GitHub Release に限定。Linux と Windows で同じ DLL の契約、診断、利用例を検査。両レジストリへの送信は無効 |
| StateMachines | `statemachines/v1.0.0-rc.1` | [初回候補](../releases/statemachines/v1.0.0-rc.1.md)の1パッケージを GitHub Release に限定。レジストリ、非公開 RC と他の版は対象外 |
| RollingStatistics | `rollingstatistics/v1.0.0-alpha.1` | [初回の1パッケージ](../releases/rollingstatistics/v1.0.0-alpha.1.md)だけ。GitHub Release に限定し、他の版やレジストリへの送信は無効 |

安定版は 1.0.0 以降で、製品別タグと[移行時の記録](../eng/cutover.json)に残る安定版を上回る版にする。旧 StructuralView 0.4.0、ValueCollections 1.0.1 と 1.0.2 は一覧非表示・非推奨。非表示後も採番履歴に含める。

### プレリリースの採番

タグ名は全製品で `<製品台帳の tagPrefix>X.Y.Z[-段階.N]` とし、NuGet 版はタグのうち版の部分と一致させる。例えば `structuralview/v1.0.0-alpha.1`、`invariants/v1.0.0-beta.1`、`valuecollections/v1.1.0-rc.2`。

| 段階 | 意味・品質目標 |
|---|---|
| `alpha.N` | 開発初期。API・仕様の変更を許容し、既知の制約を明示する。 |
| `beta.N` | 機能完成候補。主要機能を実装し、契約と対応環境の検査を進める。 |
| `rc.N` | 正式版候補。正式版相当の必須検査を満たすことを目標とする。 |
| サフィックスなし | 安定版。既存の正式版条件をすべて満たす。 |

X、Y、Z は 0 または先頭ゼロのない非負整数、N は 1 から始まる先頭ゼロのない正整数。段階名は小文字に限定し、同じ基底版・段階で N を単調増加させる。優先順位は SemVer の `alpha < beta < rc < 安定版`、同一段階は N の数値順。全段階を経る必要はない。一度発行した版は再利用しない。新規タグには `dev`、`preview`、`nightly`、ビルドメタデータなどを使わない。`dev.N` は従来どおりローカル・CI 候補専用。

StructuralView、Invariants、ValueCollections、Immutability は 0.x を含む Alpha・Beta・RC を GitHub Releases に公開できる。**RollingStatistics の対象は `1.0.0-alpha.1` のみ。StateMachines の対象は `1.0.0-rc.1` のみ。Purity の対象は安定版 `1.0.0` と `1.1.0-alpha.1`、`1.1.0-alpha.2`、`1.1.0-alpha.3` のみ。**

現在の main 先端を対象とする[公開承認](#公開の実行)、版の一致、日英のリリースノート、既存の必須検査の成功が必要。CI は `prerelease=true`、`make_latest=false` とし、検査・添付の照合・公開後の再取得を安定版と同様に行う。サイトのある製品のプレリリースは [Pages の転送先](pages-route.ja.md) を開発版とし、安定版の `latest`・マイナー別の入口を上書きしない。RollingStatistics のガイドは同梱 README、品質記録は Release 添付の `Immutive.RollingStatistics.json` から確認する。

履歴（失敗したタグを含む）を製品単位で SemVer の順に比較し、同一版、段階の逆行、連番の逆行、既存の安定版以下の候補を拒否する。RC から同じ基底版の安定版への昇格は可能。過去タグの移管記録も比較に含める。非公開 RC と NuGet.org の別承認・配布保留は維持する。公開した旧タグ・添付は変更しない。

Invariants の最低依存版は製品の版と同じ PR でレビューする。[確認済みの公開版](../eng/floor.py)は、開発版と同じ番号でも GitHub Release の添付と SHA-256 が一致するものを使う。未公開の同一版だけローカルビルドを利用できる。その他の版は事前に SHA-256 を指定し、プレリリースは GitHub Releases、安定版は NuGet.org（404 の場合だけ GitHub Releases）から取得する。安定版 StructuralView の最低依存版には v1+ 安定版が必要。互換性・混合版の検査は省略しない。

### 公開せずに試す

クリーンな作業ツリーのルートで次を実行する。Source Link のソースパスを公開時と同じ形式にそろえるため、ビルド前に CI の設定を有効にする。製品別に検査した候補は予行専用で、配布に使わない。

```sh
work=$(mktemp -d)
export CI=true ContinuousIntegrationBuild=true
python3 -B eng/integrate.py --feed "$work/feed"
python3 -B eng/mixed_trial.py --feed "$work/feed"
python3 -B eng/release_route.py rehearse --commit "$(git rev-parse HEAD)" --feed "$work/feed"
```

#### 版別の品質リンクを模擬配布で照合する

新たに固定リンクを試すときだけ、隔離した作業ツリーで梱包前に日英の README と Release ノートを用意する。英語のリンク先は `https://immutive.github.io/Immutive/reports/#<ID>-<版>`、日本語は `https://immutive.github.io/Immutive/ja/reports/#<ID>-<版>`。本文に `[表示名](URL)` 形式で、各 README に自身の ID を1回、ノートの `## English` と `## 日本語` にそれぞれ製品の全 ID を1回ずつ記す。複数パッケージを含む StructuralView のノートでは、各節で6件のリンクにそれぞれの ID を表示名として使う。

以下は Invariants の例。`version` に対象版、`commit` にその完全な SHA、`bundle` に同じフィードから `eng/release_route.py prepare --destination github-release` で作った候補ディレクトリ、`digest` にそのとき記録した release.json の SHA-256 を指定する。一覧は一時ディレクトリにだけ生成する。

```sh
site=$(mktemp -d)
PYTHONPATH=portal python3 -B -c '
import sys
from pathlib import Path
from quality_archive import write_archive
write_archive(Path(sys.argv[1]), {"Invariants": {sys.argv[2]: sys.argv[3]}})
' "$site" "$version" "$commit"
python3 -B eng/report_links.py --product invariants --version "$version" --commit "$commit" \
  --bundle "$bundle" --digest "$digest" --site "$site" --notes "releases/invariants/v$version.md"
```

配布目録を再生成してもリンク先の誤りは残り得る。検査は候補の照合後、実際の nupkg 内の日英 README とノートから、一覧の該当行と同じタグの `<ID>.json` へのリンクまでを確認する。公開先への通信や送信は行わない。過去の配布物や通常の候補にこの検査は課さず、模擬一覧は配信しない。

## 公開の実行

対象の製品・版ごとに、次のどちらか一方を実行する。

- **手動実行**　GitHub Actions で「Product tag release」の「Run workflow」を開き、ブランチに `main` を選ぶ。`tag` に製品タグの完全な名前（例 `immutability/v1.0.0-alpha.1`）、`commit` に確認した main 先端の完全な SHA を入力して実行する（`workflow_dispatch`）。両方必須。タグは事前に作成しない。
- **タグの push**　確認した main 先端に新規の製品タグを作成し、そのタグだけを push する。手動実行は不要。

## リリース CI で確認すること

- 手動実行で指定したコミットまたは push されたタグが指すコミットを main 先端と照合し、製品・版・採番履歴を確認する。
- 配布ファイルは統合フィードに一度だけ作る。Source Link、隔離した利用側での復元と実行、[最小依存版と混合版](routing.md)を検査する。Immutability は配布する nupkg で SDK 10.0.405 と 11.0.101 の診断を確認する。RollingStatistics は Linux と Windows で、同じ nupkg を [製品検査](../products/RollingStatistics/eng/ci.py) の `--release-packages` に渡し、独立した利用側で確認する。StateMachines も両 OS で同じ nupkg を [製品検査](../products/StateMachines/eng/ci.py) の `--release-packages` に渡す。索引保存は Linux のみ。製品検査用の独立ビルドや混合版試験用のパッケージを配布しない。
- 指定製品の配布ファイルだけを取り出す。`release.json` に製品、版、タグ、コミット、配布先、各 nupkg と[品質 JSON](../assurance/README.ja.md) の SHA-256 を記録する。公開時に再 pack しない。
- 同じファイルを Linux と Windows で照合し、対象製品の検査をこの実行で行う。Invariants では両 OS で StructuralView も検査する。過去の実行 ID の指定や成功履歴の検索は不要。
- 手動実行では、必須検査がすべて成功した後、公開直前に main 先端が指定した SHA と一致することを再確認し、指定したタグを新規作成する。先端が変わっていれば作成しない。手動実行の再試行時にタグが既にある場合は、同じコミットと同じ実行の Release 本文を照合する。タグだけが残った場合は停止して調査する。どちらの方法でもタグの参照先を照合し、既存タグを移動しない。
- 一時的な下書きに `release.json` と各パッケージの `.nupkg`、`<ID>.json` を添付する。合計は StructuralView が13点、他製品は3点。添付を再取得し、全件が検査済みのファイルと一致したら同じ下書きを自動公開する。手動の ZIP 受け渡しや下書きの公開操作は不要。
- 公開後もタグと添付を再確認する。照合に成功したら [Pages](pages-route.ja.md) に `product-release-verified` を通知する。Pages は main で公開版一覧を再取得し、日英の版別ドキュメントを生成、検査して配信する。下書き、パッケージ本体、検証中の品質候補はサイトに載せない。

### 品質報告の一覧に公開記録を追加する

公開後、[対応表](../portal/release_runs.json)に追記する前に次を照合する。通常の一覧生成は[公開版のタグとコミット](../portal/releases_index.py)に対応表を照合し、Actions のログや添付を再取得しない。未登録・コミット不一致の版には補足リンクを出さない。

1. 公開済み Release のタグが指す完全なコミット、`release.json` の製品・版・コミット、各添付のファイル名と実際の SHA-256 を照合する。当時の `assurance/README.md` と `assurance/README.ja.md` に候補報告の再現手順があることも確認する。
2. 日英の Release ノートの実行 URL から、同じリポジトリとコミットの `release-route.yml` と `publish` ジョブが成功したことを確認する。同一コミットで別製品を公開できるため、当該ジョブの `RELEASE_TAG`、`DIGEST`（`release.json` の SHA-256）、`release-<実行 ID>-<試行番号>` を実物と照合する。現在は main で手動実行した初回の試行だけを扱う。ログの保存期限前に証跡を確認し、再試行や対応を特定できない版は保留する。
3. 照合したタグ、コミット、目録の SHA-256、実行 ID、試行番号を記録し、根拠を PR に残す。対応表の UTF-8・LF での SHA-256 を[生成器](../portal/quality_archive.py)の `RUNS_SHA256` に反映する。これは誤編集の検出用で、実物との照合は別途必要となる。`python3 -B -m unittest discover -s portal` で検査する。既存の配布物や記録は書き換えない。

## 失敗時と他の配布先

検査失敗、証拠の欠測、想定外の下書き、添付の過不足・不一致があれば、追加の送信を止める。実行 URL、タグの参照先、Release の公開状態、添付とハッシュを照合する。タグ作成後は、元のワークフロー実行から失敗したジョブを再試行する。別の実行で作ったタグや下書きを引き継がない。既存のタグや原本を削除・上書きしない。公開後の不具合は新しい版で訂正する。Pages だけが失敗した場合は[サイトの復旧手順](pages-route.ja.md)を使う。

- **NuGet.org** は引き続き送信を保留する。製品・版・検証済みハッシュ・送信先を別途承認する。所有権、既発行版、Trusted Publishing の設定を確認し、GitHub Release の配布ファイルを再取得して照合する。送信後に署名、内容と実アプリの復元を確認するまで導入先として案内しない。
- **非公開 RC** は GitHub Packages 向けの保持候補をオフラインで検証する。採番履歴の安定版を上回る 1.x 以降の `X.Y.Z-rc.N` に限り、対象、権限、容量、直近10世代の保持、依存下限と検査対応を確認する。Invariants の混合版試験は安定版形式に限る。必要な試験が RC に対応するまで配布を保留する。公開タグを使わず、公開版への転用や公開 Actions 成果物での共有をしない。

## 採番と依存の変更

初回安定版までは [共通方針](../policy/development.md)を適用する。安定版以降は製品内で最大の影響に合わせ、互換修正は PATCH、互換機能追加は MINOR、保証する API・動作・診断・対応環境の破壊的変更は MAJOR とし、移行手順を示す。採番だけの変更を次回の採番理由にしない。文書や CI だけの変更では自動配布しない。

同梱の生成器と Analyzer は親と同じ版にする。共有ソースは全コンパイル先を検査する。依存下限と製品の開発版は別に管理する。Validation が新しい Invariants API を必要とする場合、Invariants の承認・公開後に下限を更新し、StructuralView も独立に検査・承認する。下限と上位の保証対象を復元し、生成、再ビルド、既存バイナリの動作を確認する。候補同士の動作は公開済み版との互換性実績に含めない。

## RC 保持の予行

リポジトリのルートから `python3 -B eng/rehearse_retention.py` を実行する。4製品9 ID の合成入力で、各製品9・10・11・12世代の[保持候補](../eng/rc_retention.py)だけを計算する。通信、登録、削除は行わない。対象の拡大や非公開 RC の登録を許可するものではない。

保持数は製品単位で直近10世代。StructuralView は6件が揃った時刻で1世代とする。正規 RC だけを対象にし、構成不足、判断できない同時刻、一覧の変動、保持する Validation が参照する Invariants の欠落では停止する。入力一覧の完全性、非公開設定・所有者・関連先、容量・予算、依存の逆引き、原本の再取得とハッシュ照合は候補計算だけでは確認できない。

[旧登録・照合実装](https://github.com/Immutive/.github/blob/598f8925520b1ab4b8652cfa4cc03a8edffb79e9/tools/rc_delivery.py)、[旧レジストリ接続](https://github.com/Immutive/.github/blob/598f8925520b1ab4b8652cfa4cc03a8edffb79e9/tools/rc_registry.py)、[旧運用条件](https://github.com/Immutive/.github/blob/598f8925520b1ab4b8652cfa4cc03a8edffb79e9/docs/releases.md)、[採否の記録](https://github.com/Immutive/.github/issues/17)は再現用。旧ワークフローを起動しない。書込み経路の再開には対象製品・版・環境と権限の確認、個別承認が必要。

登録手順は [rc_delivery.py](../eng/rc_delivery.py)、プロトコルの検査は [rc_registry.py](../eng/rc_registry.py) に移管した。旧許可先を変更せず、HTTP とプロセス実行を無効化している。実レジストリへ接続するワークフローはない。再現は `python3 -B -m unittest discover -s eng -p 'test_rc_*.py'` で行う。運用を始める場合は送信先、権限、非公開設定、依存解決と容量を改めて確認する。
