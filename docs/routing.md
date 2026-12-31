# 製品ごとの CI とリリース候補

[製品定義](../eng/products.json)で検証とリリースの単位を管理する。共通側は製品選択、依存境界と候補の照合を担当する。テスト、互換性、パッケージ固有の内容や品質基準は各製品が管理する。CI が複数製品を検証しても、候補は製品ごとに個別に作る。

| 製品キー | 主な入力（products 配下） | 通常のPRで検証する製品 | 候補のパッケージ数 | モノレポ用のタグ接頭辞 |
|---|---|---|---:|---|
| structuralview | StructuralView/src/StructuralView と各拡張 | StructuralView | 6 | structuralview/v |
| invariants | Invariants、StructuralView/src/Immutive.Invariants と同 Generator | Invariants | 1 | invariants/v |
| valuecollections | ValueCollections | ValueCollections | 1 | valuecollections/v |
| immutability | Immutability とルートの checks/Immutability | Immutability | 1 | immutability/v |
| rollingstatistics | RollingStatistics | RollingStatistics | 1 | rollingstatistics/v |
| purity | Purity | Purity | 1 | purity/v |
| optimize | Optimize | Optimize | 開発版1件 | なし |
| semanticcollections | SemanticCollections | SemanticCollections | なし（ソースのみ） | なし |
| interning | Interning | Interning | なし（ソースのみ） | なし |
| memoization | Memoization | Memoization | なし（ソースのみ） | なし |
| statemachines | StateMachines | StateMachines | 1 | statemachines/v |

[SemanticCollections](../products/SemanticCollections/eng/ci.py)、[Memoization](../products/Memoization/eng/ci.py)、[Interning](../products/Interning/eng/ci.py) はプロジェクト参照で利用例と契約を検査する。パッケージを作成せず、タグと公開経路を持たない。SemanticCollections では契約だけを参照する利用例もビルドし、Immutive.Collections.Abstractions と Immutive.SemanticCollections を個別の DLL として検査する。

[Optimize](../products/Optimize/eng/ci.py) は開発版のみ。`tagPrefix` は `null` で、製品検査で作ったパッケージを単独で検証する。

[StateMachines](../products/StateMachines/eng/ci.py) は初回候補 `1.0.0-rc.1` のみ GitHub Release が対象。統合フィードで Invariants と組み合わせて予約の例を実行する。製品本体にパッケージ依存はない。SQLite 保存試験は Linux で実行する。

統合検査はタグ接頭辞を定義した7製品の12パッケージを対象とする。[Purity](../products/Purity/eng/ci.py) の公開対象は初回安定版 `1.0.0` に限る。[RollingStatistics](../products/RollingStatistics/README.ja.md) は初回の `1.0.0-alpha.1` だけを GitHub Release の対象とし、既存4製品の Pages と非公開 RC の予行には加えない。

StructuralView.Validation が Invariants を参照する。開発時の ProjectReference とパッケージ検証時の PackageReference の両方を許可する。Validation が取り込む `RuleMessage.cs`、Invariants.Generator が取り込む `DisplayResourcePattern.cs`、両製品の共通設定と共通テストは両製品で検証する。Invariants に変更があっても StructuralView の版は自動更新しない。

## 実行の単位

| 起点 | 何を実行するか |
|---|---|
| 共通の開発方針・手順 | `policy/development.md` と `.agents/skills/immutive-development/SKILL.md` は共通テスト、正本・参照、依存境界、PR の影響記録を検査する。この2ファイルは製品ビルドやサイト生成の対象を増やさない。他の変更と main の未配信分は通常どおり判定する |
| オフライン照合 | [対象一覧](../eng/route.py)の保存済み証拠の検算、模擬配布のリンク照合とそのテストの追加・更新は、PR と main の共通検査で扱う。削除・移動、実配布で使う処理の変更は全体で検査する。製品・サイトとの混在や main の未配信分は別に判定する |
| 製品の PR | Linux と Windows で変更した製品の `python eng/ci.py`。パッケージのある製品は NuGet を Linux で検査。Immutability、RollingStatistics、Purity、Optimize、StateMachines は両 OS で自身のパッケージを利用して検査する |
| サイトの変更 | [配信用サイト](pages-route.ja.md)の変更対象と共通の索引を検査。共通デザインの変更、初回、信頼できる前回の出力がない場合は全体を生成する |
| main | 更新が必要なサイトを公開する。製品の全ビルドを繰り返さない |
| リリースノート、StateMachines の Invariants 併用例かその検査の変更を含む PR | 読み取り専用で統合フィード、混合版、品質記録と配布の予行を検査する。パッケージをアップロードしない |
| リリース前 | [製品別の公開条件](release-route.md)と12パッケージの組み合わせを確認する |
| 週次 | 全製品の通常検査、パッケージ統合、依存下限・異版、利用側、性能、品質候補、復元を検査する。配布しない |

各製品のフォルダーで `python eng/ci.py` を実行する。Invariants は[独立した開発ディレクトリ](../products/Invariants/README.ja.md)へ展開できる。パッケージの検査を含める場合は、ルートで製品キーを指定する。

```sh
PRODUCT=valuecollections python3 eng/product_ci.py
PRODUCT=rollingstatistics python3 eng/product_ci.py
PRODUCT=purity python3 eng/product_ci.py
PRODUCT=optimize python3 eng/product_ci.py
PRODUCT=statemachines python3 eng/product_ci.py
```

## 検証対象の確認

Python 3.10 以上と Git を使い、リポジトリのルートで実行する。

```sh
python3 eng/route.py --all
python3 eng/route.py --base "$BASE_SHA" --head "$HEAD_SHA"
python3 eng/route.py --audit
python3 eng/route.py --replay
python3 eng/test_route.py
```

- `--base` と `--head` は比較するコミットの完全な SHA。PR の差分を調べる場合は分岐点と PR 先端、マージ結果を調べる場合は統合先とマージコミットを渡す。結果の `direct` は変更対象、`dependents` は依存関係から追加した製品、`products` は両方の和集合。PR は direct だけを使う。共通入力や相互利用のテストを変更した場合は両製品が direct に入る。サイトの生成・配信ワークフローだけを変更した場合、サイトのプレビューとブラウザー検査を行い、製品ビルドは省略する。
- 削除は元のパス、移動は新旧の両パスで製品を選ぶ。ルートの共通設定、分類できない製品名や旧パス、ファイル種別変更、空の差分、履歴の取得失敗は全製品を選ぶ。製品定義が不正な場合は処理を失敗させる。
- `--audit` は旧リポジトリから取り込んだ製品定義と、各製品の src 配下の csproj に明記した参照とリンクを照合する。現状は 18 プロジェクト、13 パッケージ、ProjectReference 12 件、他製品の内部ソースへの直接リンク0件、共有入力4件（9参照）。MSBuild が動的に追加する依存や実際の復元結果は製品ビルドと統合試験で確認する。
- `--replay` は[過去の変更一覧](../evidence/changes.json)の 40 PR、延べ 515 パスを製品配下へ読み替える。ValueCollections の 20 PR は同製品、StructuralView の20 PR のうち2件は同製品だけを、18件は Invariants も選ぶ。旧履歴にファイルの削除区分は含まれない。削除や移動、単独製品の変更は自己テストで補う。この標本から CI の時間短縮率は推計しない。

## StructuralView の製品検証

[製品 CI](../eng/product_ci.py) は事前検査と警告をエラーにする Release ビルドが成功してから、作成済みのテスト DLL を同時に最大3本実行する。各プロセスの作業場所と報告を分け、.NET 10 と 11 のそれぞれで全利用場面を照合する。Linux の Native AOT は週次とリリース前に `python eng/ci.py --aot` で別途検証する。製品単体の検証コマンドは引き続き直列で実行できる。

## 単一製品の候補を照合する

Immutability の通常の製品検査は両 OS で実際の製品の契約を両 SDK で照合し、1回の pack で作ったパッケージを利用側で検査する。リリース時はタグの CI が作った同一ファイルを両 OS で使用する。リポジトリ構成を再検討するときは `python3 eng/candidate.py` でモノレポと仮の分割リポジトリの比較を再現できる。

```sh
python3 eng/route.py --candidate immutability --version 1.0.0 \
  --head "$(git rev-parse HEAD)" --feed "$CANDIDATE_DIR"
```

候補専用の空ディレクトリに対象製品の nupkg だけを作成してから検査する。旧製品の試験ビルドでは `-p:RepositoryUrl=https://github.com/Immutive/Immutive` を指定する。全ファイルの名前、nuspec の ID・版・リポジトリ・コミット、主 DLL のパスと先頭バイト、Immutive 内の依存先と版を照合し、ファイルごとの SHA-256 を返す。StructuralView.Validation は [Invariants の最低依存版](../products/StructuralView/eng/products.json)と照合する。

`--tag valuecollections/v1.2.3` のように指定すると製品とバージョンの一致を追加検証する。正式版タグは v1 以降を想定し、StructuralView の正式版には v1 以降の Invariants を要求する。移管した版のタグは `valuecollections/v1.0.0` のように製品名で区別する。

このコマンドはローカル検査専用。実際のタグとコミットの対応、ソースとの一致、署名、利用側の動作、公開権限は別途確認する。タグ作成、Release 作成、レジストリへの送信は行わない。

## 最小依存版と併用試験

`eng/integrate.py` は Invariants 作成後に、検証専用のキャッシュで StructuralView.Validation を `VerifiedInvariantsVersion` に対して pack する。復元したファイルの SHA-256 を最低版の入力と照合する。[公開済みの最低版](../eng/floor.py)は同じ版番号でも GitHub Release のファイルを使用する。開発版の Invariants は12パッケージの統合検査用に別に残す。環境変数 `IMMUTIVE_INVARIANTS_MINIMUM_SHA256` が指定されている場合も確認値の一致を求める。[公開前・混合版の扱い](release-route.md#プレリリースの採番)も参照。

オフラインで試すには、検証済みの最低版を `--minimum-file`、確認済み SHA-256 を `--minimum-sha256` で指定する。未公開の版にはこの方法を使う。版別の確認値がある場合は手動の指定にも同じ値を要求する。

[混合版の利用試験](../eng/mixed_trial.py)では最低版・直接参照での上位版・再コンパイルなしでの上位版を net10.0 と net11.0 で検証する。最低版と現行版が同じ間は隔離した一時領域で同一ソースのパッチ版を作る。実装の異なる将来版の適合性はその都度検証する。
