# 開発候補の品質台帳

[English](README.md)

[組織の品質方針と展開計画](https://github.com/Immutive/Immutive/issues/39) の E0・E1・E4・E6 に関する試行。既存8パッケージと Immutability の開発候補を扱う。製品ごとの既存検査、公開済みレポート、配布承認の条件は維持する。

## 再現手順

リポジトリのルートで実行する。既に同じコミットの9個の nupkg があれば最初の pack は省略できる。比較対象には元のファイルを使う。再パックするとバイト列が変わる場合がある。

```sh
work=$(mktemp -d)
python3 eng/integrate.py --feed "$work/feed"
python3 assurance/report.py build --feed "$work/feed" --out "$work/quality" --commit "$(git rev-parse HEAD)"
python3 assurance/report.py verify --feed "$work/feed" --out "$work/quality" --commit "$(git rev-parse HEAD)"
python3 -m unittest discover -s assurance -v
```

作業ディレクトリの `quality/index.html` または `quality/index.json` を開きます。パッケージ別の `<ID>/<version>/candidate/<commit>/` に `index.html` と `report.json` を出力します。外部には公開しません。テストには模擬アーカイブを使います。

## 記録の読み方

- [配布単位](../eng/products.json) と [製品別の検査](../eng/route.py) に従い、製品ごとの版、ファイル集合、nuspec の ID・版・リポジトリ・コミット・内部依存、DLL の存在と先頭バイトを照合する。ライセンス表記、同梱 DLL、依存、バイト数、SHA-256 を記録する。DLL の存在だけで実行可能性や互換性は保証しない。
- [評価範囲](profiles.json) はパッケージごとの参照先、契約、未確認事項の順。テストや実機向けのサンプルの所在を示す。実行証拠を取り込んでいない契約、カバレッジ、性能、互換性、導入負担は `unverified`。同梱生成器・Analyzer の個別評価、UI 操作・実機試験、性能推移の自動集約は残る。配布前のため公開後の署名検査は `not-applicable`。
- [過去の記録](history.json) は別ビルドとして出所を固定。ValueCollections 1.0.2 の SHA-256 は GitHub Release 添付物を指す。NuGet.org の署名済みアーカイブには転用しない。Invariants と Immutability は候補の記録。同じ版番号でも新たなビルドの検査実績には加算しない。
- `verify` は指定されたフィードと同一コミットの定義から全ファイルを再生成し、欠落、追加、バイト単位の差異を検出する。信頼の起点はレビュー済みの定義と元のフィード。履歴のリンク先は外部依存のため都度再取得しない。実際の配布先との照合、署名確認、配布物からの導線の最終確認は公開承認後に実施する。

[パッケージの読取処理](inventory.py)は、報告の生成時、配布準備と受け渡し時、`candidate-v1` の単体読取時に同じ項目を確認します。容量は nupkg のバイト数、ライセンスは nuspec の式、同梱 DLL はパスの一覧です。依存関係には外部パッケージも含め、複数の対象フレームワークで同じ ID と版指定の組は1回だけ記録します。例えば依存先の版指定が `[1.0,2.0)` なら、報告で `1.0` に書き換えると照合に失敗します。実際に復元された版や、ライセンスへの適合までは確認しません。

配布準備・受け渡し・`candidate-v1` の単体読取では、[候補の照合処理](../eng/release_route.py)が3つの参照先を確認します。`report` は `<ID>/<版>/candidate/<完全なコミット ID>/index.html`、`json` は同じディレクトリの `report.json` を指すパスです。`reproduction` はこのリポジトリの同じコミットの `assurance/README.md` を指す URL です。`main` へのリンクは JSON のハッシュが一致しても拒否します。記録された参照先をオフラインで照合するため、配布用の `quality/<ID>.json` は HTML が手元になくても読めます。公開の有無やリンク先への到達は確認しません。

## 新しい候補の参照先を確認する

[読取処理](profiles.py)は、配布する各 ID にプロファイルが1件あり、参照先が製品内のディレクトリで、評価範囲と未確認事項が空でないことを確認します。配布準備と受け渡しの照合では、同じコミットの定義と候補の `reference_source`・`scope`・`pending` の一致を確認します。マニフェストとハッシュを作り直しても、別のパッケージの項目に差し替えると失敗します。

参照先を変えるときは、[検査例と ID の対応](../eng/test_release_route.py)を実際の利用箇所と照合し、`python3 -B -m unittest eng.test_release_route` を実行してください。同じ製品内の別のディレクトリへの取り違えはこの検査で検出します。WinForms と WPF は DesktopPlayground を共有し、Editing は EditingDomain を経由します。参照関係だけで試験の実行や合格を判断しません。

## 固定した入力を1件読む

E1 の試行読取器は、既存の両形式が `schema: 1` でも、パッケージ一覧の照合と記録済みの実測を区別します。入力種別を明示してください。パッケージの `stage: candidate` でも両者を区別できません。

旧候補は、記録された参照先の形式と指定コミットを照合し、当時の評価範囲と未確認事項をそのまま表示します。現在のディレクトリや定義との一致は求めません。

| 種別 | 入力 | 評価範囲 |
|---|---|---|
| `candidate-v1` | 現行のパッケージ別 `report.json`、または配布単位の `quality/<ID>.json` | 4製品の9 ID。パッケージ同一性、DLL、依存を照合し、契約・カバレッジ・性能・互換性・導入負担は `unverified` を維持。Immutability の診断記録があれば、その SDK・ケース行列を別途照合。 |
| `measured-source-v1` | [変更していない v1 実装](v1/README.md)が受け付ける元の実測 JSON | ValueCollections または Invariants のみ。必須検査・測定値は旧実装の製品別条件に従う。 |
| `measured-report-v1` | それに対応する生成済み `quality.json` | 同じ旧評価範囲に加え、生成された段階とパッケージ容量を照合。 |

リポジトリのルートで、`SOURCE` に保管済み JSON、`PACKAGE` に元の nupkg を指定します。`PACKAGE_ID`・`PACKAGE_VERSION`・`COMMIT`（完全ハッシュ）・`JSON_SHA256` は、独立して保管したレビュー済みの記録から設定します。照合済みの配布単位の `release.json` は `quality` に各 JSON のハッシュを保持しますが、この読取器はそのマニフェストの真正性を確認しません。今調べているファイルからハッシュを再計算して指定しても、過去の改変は検出できません。

```sh
python3 -B assurance/evidence.py candidate-v1 \
  --source "$SOURCE" --source-sha256 "$JSON_SHA256" --package "$PACKAGE" \
  --id "$PACKAGE_ID" --version "$PACKAGE_VERSION" --commit "$COMMIT"
python3 -B -m unittest discover -s assurance -v
python3 -B -m unittest discover -s assurance/v1 -v
python3 -B -m unittest discover -s eng
```

Windows では、既定の sandbox 一時パスにレポートを生成するとパス長制限に達する場合があります。PowerShell でテストを実行する前に、例えば次のように短い書込可能な一時ディレクトリを指定します。

```powershell
New-Item -ItemType Directory -Force artifacts/tmp | Out-Null
$env:TEMP = (Resolve-Path artifacts/tmp).Path
$env:TMP = $env:TEMP
$env:PYTHONUTF8 = '1'
```

コマンドは標準出力に JSON を表示します。旧入力では、種別を表の対応する名前に替え、その入力の固定値とパッケージを指定します。Python からは `assurance.evidence.read(kind, source_path, package_path, (id, version, commit), json_sha256)` を呼べます。パスは `pathlib.Path` です。形式の取り違え、対象の不一致、バイト列の改変、必須実測の欠落、対応しない結果の主張を拒否します。合成テストでは同じパッケージを3種別で読み、既存の入力・生成物のバイト列が変わらないことも検査します。

同じコマンドに `--format ja` または `--format en` を加えると、UTF-8 のプレーンテキスト表示に切り替わります。既定（または `--format json`）の JSON 出力は変わりません。両言語で候補台帳と旧実測を区別し、ID・版・コミット、明示的な対象外 `not-applicable` と未確認 `unverified` を表示します。空のカバレッジは「未測定」、件数があれば行・分岐の実行された件数/総件数を示します。測定値と単位、環境、制約、試験未再実行・公開未照合も併記します。入力中の文字列は引用し、制御文字はエスケープします。新たなレポートを保管する機能ではありません。

返される表示用データは、`input` の種別・スキーマ、`package` の同一性、`evaluations` の評価項目・結果・根拠（`id`・`result`・`evidence`）、`measurements` の元のカバレッジ件数・単位付き測定値・任意のパッケージ診断を分けます。`context` は環境と制約を保持します。候補の未測定値は空のままで合格に変換しません。旧実測値から新たなカバレッジ・性能判定を推測しません。`execution_replayed`・`publication_verified` は常に false で、総合合格はありません。バイト列と記録済み結果を照合し、検査の再実行、根拠リンクの取得、署名や配布単位全体の確認は行いません。パッケージの照合には、自動削除する一時コピーを使います。

これはメモリ内・標準出力での確認用データであり、新たな保管形式ではありません。旧 v1、配布済み成果物、公開承認の条件は変更しません。製品別の判定規則の分離、失敗・再測定・承認例外の新形式、結果収集、表示の拡張、公開後検証、履歴 URL の拡張は E1 の後続です。拒否した主張を新たな失敗実測として保管することもありません。既存入力の読取成功は、これらの機能の実現を意味しません。
