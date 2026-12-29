# Immutive と PDD の調査資料

[ブラウザー用の報告書](REPORT.html) はオフラインで読めます。第5節に手戻りと検証時間の試算があります。[Markdown 版](REPORT.md) は同じ本文です。Immutive 開発版やリリースの一部ではありません。

## 実行せずに確認する

Python 3 の標準ライブラリだけで `python3 summary.py` を実行できます。元の計測記録は以下に分けました。実装や仕様を故意に変えた比較例を含みます。

| 対象 | 入力と検査 | 実行記録 |
|---|---|---|
| main の通常テスト | products/Invariants/eng/ci.py | [両ランタイムの結果](evidence/invariants.log) |
| 生成 Factory、2パッケージ、変異、計測 | [C#](quantity/Program.cs)、[Z3 と実行制御](quantity/probe.py) | [集計前の数値と反例](evidence/quantity.json) |
| 変換器の誤りと契約変更 | [誤変換](quantity/translation.py)、[6変更](quantity/maintenance.py) | [変換結果](evidence/translation.txt)、[追加時間](evidence/maintenance.json) |
| 設定編集と回復 | [C#](paths/Probe.cs)、[実行制御](paths/probe.py) | [両版と既存117検査](paths/out.txt) |
| Immutability、Purity、ValueCollections | [利用コード](cross/Program.cs)、[診断照合](cross/check.py) | [4診断と実行結果](evidence/cross.txt) |
| 本文の Slots | [ビルドと実行](quantity/example.py) | [比較](evidence/example.txt) |
| PDD Kit と Pulse | [手順](pulse/experiment.ja.md) | [結果](pulse/results.json)、[単一ファイルの参照エラー](pulse/direct.txt) |
| Dafny | [手順](dafny/README.ja.md) | [各入力、初回の出力、3回分の時間](dafny/results.txt) |

`paths/out.txt` の C は Pool.Capacity、A と B は行キー41と7の Slots を表します。6,240 は Settings.Evaluate の絶対上限違反が失われる入力の数です。編集セッションでコールバックまで試したのは33＋32の例です。

## 追試用の環境

Debian 13 x64、Xeon Platinum 8573C、Git 2.56.1、.NET SDK 11.0.101 と 10.0.405、ランタイム 11.0.1 と 10.0.16、Python 3.12.14。Python 版 Z3 は 4.15.4.0。Pulse・Dafny は各手順に示す別の Z3 を使います。ツール、SDK、nupkg、製品一式は同梱していません。初回の取得には GitHub、NuGet、PyPI 等への接続が必要です。

調査時の Immutive は64桁の Git オブジェクト ID を使用しています。対応する Git と、以下の版の変更がないチェックアウトを使います。クローン先は例です。リポジトリのトラッキング対象ファイルは変更しません。通常の bin、obj の書き込みや一時ビルドは行います。Linux の Bash でこの資料のディレクトリから実行します。新しい作業領域を用い、記録に上書きしないようにします。

```bash
set -euo pipefail
lab="$PWD"
run="$(mktemp -d)"
repo="$run/Immutive"
rev=993fc1ae7cb51ac8238a57b1bd44b2684f59b5137b7e978b95384fa297d1ce14
git clone https://github.com/Immutive/Immutive.git "$repo"
git -C "$repo" checkout --detach "$rev"
test "$(git -C "$repo" rev-parse HEAD)" = "$rev"
python3 -m venv "$run/venv"
source "$run/venv/bin/activate"
python3 -m pip install z3-solver==4.15.4.0
export DOTNET_CLI_USE_MSBUILD_SERVER=0 DOTNET_PROCESSOR_COUNT=1
export MSBUILDDISABLENODEREUSE=1 UseSharedCompilation=false
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=true
dotnet --list-sdks
dotnet --list-runtimes
test "$(dotnet --version)" = 11.0.101
mkdir -p "$run/main" "$run/release"
(cd "$repo/products/Invariants" && python3 eng/ci.py)
(cd "$repo/products/StructuralView" && dotnet pack src/Immutive.Invariants -c Release -m:1 -o "$run/main")
package=Immutive.Invariants.1.0.0.nupkg
curl -fsSL "https://github.com/Immutive/Immutive/releases/download/invariants/v1.0.0/$package" -o "$run/release/$package"
echo "af53fd73c530ba2e5295454cf2cfee72e8179c63c3399ccd9127f3edb7703a0b  $run/release/$package" | sha256sum -c -
```

## 実行

CPU 3 を使用可能な1コアの番号に置き換えてください。調査では Quantity と6変更を CPU 3 に固定し、単体の計測用コンシューマーは階層コンパイルを無効にしました。モデルの抽出は SDK 同梱の Roslyn を参照します。パッケージを別のディレクトリへ復元するため、公開版とローカル版が同じ ID・版でも混同しません。ビルドパス等によりローカル生成物のハッシュは追試で変わり得ます。

```bash
cpu=3
taskset -c "$cpu" python3 quantity/probe.py "$repo" "$run" "$run/quantity.json"
taskset -c "$cpu" python3 quantity/maintenance.py "$repo" "$run/main" > "$run/maintenance.json"
python3 quantity/translation.py "$run/quantity.json"
python3 quantity/example.py "$run/main"
python3 paths/probe.py "$repo"
python3 cross/check.py "$repo"
git -C "$repo" status --short
```

- probe.py は既知6変異と同値対照を評価します。初回に得た9入力を固定した追加変異の比較は holdout に保存します。Z3 の解は一意とは限りません。エラー、未知の応答、予期しない入力形状は成功として扱いません。スクリプトはアサーションを有効にして実行します。
- 試験名 `with_solver` は人が選んだ変異に対応する式を含みます。既存テスト全体との優劣を表しません。テストの正解は README、既存契約と人が別に記述した期待値に基づきます。原典と同じ解釈を誤る余地は残ります。
- 6変更では境界テストと追加解析の実行順を交互に変え、1変更ごとに新しいコンシューマーをビルドします。検証対象は受否です。診断の変更を別の実行テストで調べます。
- paths の元アプリから Web ホストと埋め込み資産を外し、実際の編集ロジックと生成器を使用します。ビルド済みの依存を共有するため新旧のビルド時間を比較しません。cross では通常は情報レベルの PURE002 を実験プロジェクトの .editorconfig のみで警告にします。
- Pulse と Dafny は上表の各手順を別の作業領域で実行します。Kit の全体インストール、リポジトリへのワークフロー配置、公開操作は不要です。ツールの入手先・固定版・対象外の部分は各手順を参照してください。
- 初回の MSBuild サーバー利用時にビルドがタイムアウトしました。サーバーを使わない構成に替え、両ランタイムの契約テストと各試行を完了しました。タイムアウトや環境準備時間は個々の計測から除いています。

報告書の再生成には Pandoc 3.1.11.1 と `python3 render.py` を使いました。Immutive のソースの一部に適用される [ライセンス](Immutive-LICENSE.txt) を添付しました。記載されたバージョン・日付は、この調査で利用した環境と各プロジェクトの記録に基づきます。
