# 製品ごとの CI とリリース候補

[製品定義](../eng/products.json)で検証とリリースの単位を管理する。共通側は製品選択、依存境界と候補の照合を担当する。テスト、互換性、パッケージ固有の内容や品質基準は各製品が管理する。CI が複数製品を検証しても、候補は製品ごとに個別に作る。

| 製品キー | 主な入力（products 配下） | 検証対象 | 候補のパッケージ数 | モノレポ用のタグ接頭辞 |
|---|---|---|---:|---|
| structuralview | StructuralView/src/StructuralView と各拡張 | StructuralView | 6 | structuralview/v |
| invariants | StructuralView/src/Immutive.Invariants と同 Generator | Invariants と StructuralView | 1 | invariants/v |
| valuecollections | ValueCollections | ValueCollections | 1 | valuecollections/v |
| immutability | Immutability とルートの checks/Immutability | Immutability | 1 | immutability/v |

StructuralView.Validation が Invariants を参照する。開発時の ProjectReference とパッケージ検証時の PackageReference の両方を許可する。Validation が取り込む `RuleMessage.cs`、Invariants.Generator が取り込む `DisplayResourcePattern.cs`、両製品の共通設定、テスト、ドキュメントは両製品で検証する。Invariants に変更があっても StructuralView の版は自動更新しない。

## 検証対象の確認

Python 3.10 以上と Git を使い、リポジトリのルートで実行する。

```sh
python3 eng/route.py --all
python3 eng/route.py --base "$BASE_SHA" --head "$HEAD_SHA"
python3 eng/route.py --audit
python3 eng/route.py --replay
python3 eng/test_route.py
```

- `--base` と `--head` は比較するコミットの完全な SHA。PR の差分を調べる場合は分岐点と PR 先端、マージ結果を調べる場合は統合先とマージコミットを渡す。結果の `direct` は変更対象、`dependents` は依存関係から追加した製品、`products` は実行対象の和集合。
- ルートの共通設定、分類できない製品名や旧パス、削除、移動、ファイル種別変更、空の差分、履歴の取得失敗は全製品を選ぶ。製品定義が不正な場合は処理を失敗させる。
- `--audit` は旧リポジトリから取り込んだ製品定義と、各製品の src 配下の csproj に明記した参照とリンクを照合する。現状は 12 プロジェクト、9 パッケージ、ProjectReference 10 件、製品間のソースリンク 2 件。MSBuild が動的に追加する依存や実際の復元結果は製品ビルドと統合試験で確認する。
- `--replay` は[過去の変更一覧](../evidence/changes.json)の 40 PR、延べ 515 パスを製品配下へ読み替える。ValueCollections の 20 PR は同製品、StructuralView の 20 PR は共通入力を含むため同製品と Invariants を選択した。旧履歴にファイルの削除区分は含まれない。削除や移動、単独製品の変更は自己テストで補う。この標本から CI の時間短縮率は推計しない。

## StructuralView の製品検証

[製品 CI](../eng/product_ci.py) は事前検査と警告をエラーにする Release ビルドが成功してから、作成済みのテスト DLL を同時に最大3本実行する。各プロセスの作業場所と報告を分け、.NET 10 と 11 のそれぞれで全利用場面を照合する。Linux の Native AOT は両方の照合後に対象ごとに順番に発行・実行する。製品単体の検証コマンドは引き続き直列で実行できる。

## 単一製品の候補を照合する

Immutability の通常の製品検査は両 OS で実際の製品の契約を両 SDK で照合し、1回の pack で作ったパッケージを利用側で検査する。リリース時はタグの CI が作った同一ファイルを両 OS で使用する。リポジトリ構成を再検討するときは `python3 eng/candidate.py` でモノレポと仮の分割リポジトリの比較を再現できる。

```sh
python3 eng/route.py --candidate immutability --version 1.0.0-preview.1 \
  --head "$(git rev-parse HEAD)" --feed "$CANDIDATE_DIR"
```

候補専用の空ディレクトリに対象製品の nupkg だけを作成してから検査する。旧製品の試験ビルドでは `-p:RepositoryUrl=https://github.com/Immutive/Immutive` を指定する。全ファイルの名前、nuspec の ID・版・リポジトリ・コミット、主 DLL のパスと先頭バイト、Immutive 内の依存先と版を照合し、ファイルごとの SHA-256 を返す。StructuralView.Validation は [Invariants の最低依存版](../products/StructuralView/eng/products.json)と照合する。

`--tag valuecollections/v1.2.3` のように指定すると製品とバージョンの一致を追加検証する。正式版タグは v1 以降を想定し、StructuralView の正式版には v1 以降の Invariants を要求する。旧 ValueCollections の `v` タグは旧リポジトリの履歴として保持する。

このコマンドはローカル検査専用。実際のタグとコミットの対応、ソースとの一致、署名、利用側の動作、公開権限は別途確認する。タグ作成、Release 作成、レジストリへの送信は行わない。

## 最小依存版と併用試験

`eng/integrate.py` は Invariants 作成後に、検証専用のキャッシュで StructuralView.Validation を `VerifiedInvariantsVersion` に対して pack する。復元したファイルの SHA-256 を最低版の入力と照合する。当面は両方とも 0.4.0。版が分かれるときは、既存の検証済み最低版を `--minimum-file`、確認済み SHA-256 を `--minimum-sha256` で指定する。不一致や不足では停止する。ファイル指定がない場合は、版が分かれた時だけ `IMMUTIVE_INVARIANTS_MINIMUM_SHA256` を検証して NuGet.org の固定 URL から取得する。ハッシュの欠落・不一致、リダイレクトや過大な入力は停止する。未公開の版は明示した検証済みローカルファイルを使う。

[混合版の利用試験](../eng/mixed_trial.py)では最低版・直接参照での上位版・再コンパイルなしでの上位版を net10.0 と net11.0 で検証する。最低版と現行版が同じ間は隔離した一時領域で同一ソースのパッチ版を作る。実装の異なる将来版の適合性はその都度検証する。

製品ごとに選んだ契約テストに加え、パッケージに影響し得る変更では統合フィードと利用側を検査する。共通の運用資料だけを追加・修正する PR は統合ビルドを省略する。履歴取得失敗や削除では省略しない。main は毎回、[配信用サイト](pages-route.ja.md)を生成し、品質候補を含むプレビューと製品単位の復元も確認する。
