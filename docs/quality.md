# 品質報告の共通実装と製品への適用

[共通方針](../policy/development.md)と[品質計画 #39](https://github.com/Immutive/Immutive/issues/39) に従う。[移管前の試行](https://github.com/Immutive/.github/issues/8)は ValueCollections と Invariants の2パッケージが対象。以下はその検査を再現するための手順で、全パッケージで公開済みという意味ではない。

## どの報告を読むか

- モノレポの候補一覧は [assurance](../assurance/README.ja.md)、現行の公開版の添付と照合は [製品別の公開手順](release-route.md)を参照する。パッケージごとの追加報告の残件は #39 で管理する。
- 旧版の根拠は [ValueCollections 1.0.2](https://github.com/Immutive/ValueCollections/blob/main/docs/quality/1.0.2.md)、[Invariants の試行](https://github.com/Immutive/StructuralView/issues/278)、[移管前の報告仕様](https://github.com/Immutive/.github/blob/598f8925520b1ab4b8652cfa4cc03a8edffb79e9/docs/quality.md) を参照する。
- 開発候補と公開済みパッケージに同じ版番号が使われる場合があります。コミット、実行記録と配布元別ハッシュを確認してください。報告書の `candidate` は配布前の検査時点を示します。

### ValueCollections 1.x の保存済み試験結果を確認する

同じ版の別ビルドを取り違えないように、[オフライン照合](../eng/vc_evidence.py)に検査時の nupkg、Linux と Windows の元の ZIP、取得時に別途確認した実行情報を渡します。リポジトリのルートで実行します。

```sh
python3 -B eng/vc_evidence.py --source run.json --source-sha256 "$trusted_sha256" \
  --run "$run_id" --commit "$full_commit" --version "$version" \
  --package "Immutive.ValueCollections.$version.nupkg" --linux linux.zip --windows windows.zip
```

`run.json` は同じ GitHub Actions 実行について取得時に照合した次の情報を1オブジェクトにまとめます。ID・試行番号は整数です。

- `repo` は `Immutive/Immutive`。実行の `id`、`sha`（完全な head SHA）、`workflow`（`.github/workflows/vc-parity.yml` または `.github/workflows/release-route.yml`）、`event`（`workflow_dispatch`）、`attempt`（1）、`conclusion` を含めます。成果物一覧から生成した試行を識別できないため再実行は対象外です。
- `jobs` は `verify`、`framework / windows`、`compare` の3件の `id`、`name`、`attempt`、`conclusion` の配列です。release-route では各名前に `vc-consumers / ` が付きます。実行と3ジョブすべてに `success` が必要です。
- `artifacts` は `valuecollections-linux-evidence` と `windows-compatibility` の `id`、`name`、GitHub が示した `digest`（`sha256:` 付き）の配列です。各成果物の `expiry` は任意で、照合に使いません。中間成果物 `verified-linux-input` は省略できます。

`trusted_sha256` は取得時に独立に固定した run.json の SHA-256（小文字64桁）です。検査時に入力一式から計算し直した値では出所を確認できません。信頼できる記録がない場合は未確認のままにします。

成功時は同じ実物での Linux `full` と Windows `shared-input` を照合し、各 TRX の個別結果から数えた件数を `job_tests` に返します。ソース試験を含むため、配布物を直接実行した試験数には使えません。入力不足や不一致は非ゼロで終了します。公開の成否や性能は判定せず、既存の報告も変更しません。

#### Linux のソースカバレッジも検算する

上のコマンドの末尾に `--coverage` を付けます。指定しない場合は従来どおり試験件数だけを照合します。追加指定には `--no-lazy-fetch` を使える Git と、対象コミットのオブジェクトがローカルに必要です。作業中のソースには依存せず、対象コミットから読み取ったソース、テストプロジェクト、収集設定を使います。ここでは`net10.0` の試験、対象コミットの `global.json` と同じ SDK 版、手元と同じ[集計器](../products/ValueCollections/eng/coverage_summary.py)、回帰基準を指定しない測定だけを扱います。対象コミットのコードは実行しません。

Linux の TRX の添付先・時刻と Cobertura XML を対応付け、バイト列が同じ複製を一度だけ集計します。集計結果を `coverage-summary.json` のファイル別明細・測定条件と `verification.json` の記録に照合します。材料不足や不一致なら非ゼロで終了し、カバレッジは未確認です。同じ実行の元 ZIP と指定コミットが揃っているか確認してください。

成功時は `linux_source_coverage` に元 XML の SHA-256、測定条件、`components` を追加します。`runtime` と `analyzer` ごとに、手書き部分（`handwritten`）の行（`lines`）と分岐（`branches`）を `covered` / `total` で読めます。手書き部分で分母がゼロなら照合を止めます。生成部分（`generated`）の 0/0 は割合なし（`null`）です。Windows や nupkg 自体のカバレッジ、契約の正しさ、回帰の有無は判定できません。

## 報告する範囲

| 観点 | 残す根拠 |
|---|---|
| 保証する動作 | 製品契約とテストの対応、正常・境界・失敗例、スキップ、元データの保持。重要な違反例の検出やミューテーション検査の範囲も明示する。 |
| 実行した範囲 | ランタイム、生成器、Analyzer、生成されたコードを区別し、テスト群・設定・除外・対象環境と未実行の行・分岐を示す。重なる割合は合算しない。分母ゼロは調査し、未計測を100%としない。 |
| 導入と更新 | 実際に復元した配布物、依存・ライセンス・既知の問題、ソースとの対応、最小ホスト、宣言したOS・TFM・AOT、互換性の基準版と移行上の制約を明示する。 |
| 負担 | 同一の入力と結果を確かめ、実行時間、割当、利用側の容量とビルドへの影響を示す。利用時の増分と最適化前後の変化を区別する。 |
| 製品固有の制約 | 例えば所有権、検証失敗時の値、診断の誤検出・見逃し・判定不能、画面のキーボード操作や実機の目視範囲を記録する。 |

必須の失敗や欠測は記録を残して保留します。対象外、未確認、再測定、例外の承認は理由、影響、対象版、追跡先と再検討条件を示します。検証したパッケージを再作成せず引き継ぎ、配布元の署名等でハッシュが変わる場合は配布元別に記録します。公開後に取得したファイルは署名・内容・Source Link・利用例を別に確認します。

## 正本と検査

- [共通実装 v1](../assurance/v1/) は、移管した報告処理・スキーマ・検査とその出所を同じコミットから読み込む。検証時はルートで `python3 -B -m unittest discover -s assurance/v1` を実行する。移管時の版とその根拠を保ち、破壊的な変更には新しいスキーマ版を使う。
- 製品別の計測、判定基準、履歴は各製品の `eng/quality/` に残す。報告ロジックの変更では、両製品の入力を使った検査と他製品への影響を同じ PR で確認する。

## 候補の作り方

| 対象 | 実行する検査 | 今回の対象外 |
|---|---|---|
| [ValueCollections](https://github.com/Immutive/ValueCollections/issues/97) | Linux・Windows のテスト、カバレッジ原本と実パッケージを照合。1.x は安定版1.0.0と比較。整数4,096件の独立コピーの割当量と時間比を測定。 | 行・分岐は .NET 10 の手書き部分に限定。ほかの環境や操作の性能は推定しない。 |
| [Invariants](https://github.com/Immutive/StructuralView/issues/278) | 関連する PR、手動実行、開発版サイト生成、配布候補で検査。ランタイムを .NET 10・11 で測定。40型の生成量、利用側 DLL と IL、再ビルドと増分3条件を手書き版と比較。 | 0.x の旧版互換は対象外。ランタイムのカバレッジに生成器・Analyzer・生成先のコードは含めない。 |

製品のルートから次を実行します。input は製品の検証で取得した入力、nupkg は検査したファイル、id・version・commit は検証対象のメタデータです。PR の head と実際にチェックアウトしたマージ候補を区別します。

```sh
python3 -m unittest discover -s eng/quality
python3 eng/quality/report.py build "$input" "$nupkg" "$out" --id "$id" --version "$version" --commit "$commit"
python3 eng/quality/report.py verify "$input" "$nupkg" "$out" --id "$id" --version "$version" --commit "$commit"
```

[スキーマ v1](../assurance/v1/schema.json) は成功した候補専用です。製品アダプターが検査実績と原本を照合し、共通処理が必須項目、分母・単位、実パッケージのID・版・コミットとハッシュを検査します。verify は Markdown と JSON を再生成してバイト単位で比べます。元の入力まで同時に差し替えた場合の真正性や、未検査の契約の正しさを保証する仕組みではありません。検証が失敗した実行の結果は採用しません。

### 性能の読み方

- 下限は前提を明示できる場合に限ります。例えば N 個の int を新しい非圧縮配列に保持すると要素領域は 4N バイトです。オブジェクトや配列の管理領域は別です。下限ゼロの場合は比率を使いません。
- 同じ環境で対照と交互に計測し、絶対値、各組の時間比の中央値、範囲、試行数、実行順序を残します。順序で結論が変わる場合は優劣の判断を保留します。対照の時間は理論最速とは限りません。
- 生成ファイルの保存は通常設定の時間計測と分けます。生成ソース、利用側 DLL、DLL に含まれる IL を別々に数えます。再ビルド、無変更、対象編集、無関係な編集は区別し、測っていない場合も明記します。
- 集計、生成、照合、追加のテスト、成果物の保存を区別し、ランナーの合計時間と利用者の待ち時間を混同しません。変更を試す前に測定条件と判断基準を固定します。

## 版別の報告と性能履歴

開発候補の同一性はパッケージ名、版、コミットと nupkg の SHA-256 で確認します。同じ版番号でも別のビルドの結果は流用しません。公開済みのファイルと検証結果の対応は各製品の配布手順で確認します。生成処理に公開権限は不要です。

### 生成・再照合

製品の収集処理で上記の build を実行した後、同じ入力と実パッケージで検査します。v1 の実行 URL 検査は当時の製品別リポジトリを対象にしています。移管前の実行は当時の URL を維持し、モノレポの実行番号を旧リポジトリの URL に置き換えないでください。手元の試行は `local` を指定し、採用履歴には加えません。モノレポの URL の検証と版別の対応は #39 で追跡します。

```sh
for action in bundle verify-bundle
do
  python3 eng/quality/report.py "$action" "$input" "$nupkg" "$out" \
    --id "$id" --version "$version" --commit "$commit" \
    --policy "$policy" --history "$history" --run-url "$run" || exit 1
done
```

出力先の site には、単独で開ける index.html、quality・comparison の JSON と Markdown、source.json、policy.json、baseline.json、history.json、reproduce.md が入ります。元の測定値は v1 のままです。検証には保存した元の nupkg と同じコミットの処理を使います。HTML をそのまま信頼せず、入力と配布物から再生成して余分なファイルを含めて照合します。公開する入力は製品が選んだ集計結果に限定し、ログ、作業パス、個人情報を含めません。

### 比較条件と再測定

[ValueCollections](../products/ValueCollections/eng/quality/policy.json) と [Invariants](../products/StructuralView/eng/quality/policy.json) の初期設定では、割当量または生成量・利用側 DLL・IL の増加と、対照に対する時間比の15%超の増加を再測定の目安にします。15% は両製品の暫定値です。履歴が十分に集まった時点で、実行順序と環境差によるばらつき、再測定の頻度を確認します。時間だけでは公開を停止しません。

- 製品は policy.json で package、profile（入力・モデル・構成・計測手順・対照の識別子）、metrics、reproduce（再現手順）を宣言します。各指標の unit と review_percent は必須です。profile と OS・SDK・対象が一致する最後の採用記録と比較します。条件変更時は profile を更新します。
- 小さいほどよい指標について、今回の値が前回値 × (1 + review_percent / 100) を超えたら review とします。ゼロからの増加も検出します。値が同じ境界上なら ok。前回の測定がない場合は no-baseline、必須の今回値がない場合や単位が異なる場合は検査エラーです。
- review は同じ条件と実行順の入替えで再測定します。比較結果だけで原因や統計的な有意差は分かりません。事前に合意した max を超えた場合は fail としてジョブを失敗させます。上限を指定できるのは B・B/op・files に限ります。
- 追跡対象は製品がレビューして採用した履歴です。毎回の CI で出力する history.json を点検し、採用時のみ製品の基準ファイルに追記します。元の履歴を上書きしません。変更前の履歴を check_history の第3引数に渡すと、過去の行の削除・改変・並べ替えを拒否します。
- 履歴は schema が 1、entries が採用順の配列。各行は profile、run、当時の report を保持します。訂正時は新しい行に supersedes（元の実行 URL）と reason（理由）を付けます。元の記録は残し、同じ製品・版・条件の有効な直前の訂正対象だけを置き換えます。訂正後の比較元が妥当かは PR で確認します。
