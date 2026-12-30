# Image Resizer の Linux 補助検査

実画像、WinRT、WinUI、設定ファイル、標準エラーと終了値を検査するには [Windows の手順](../acceptance.ja.md) に進む。ここでは公開パーサーと、別工程で抽出する寸法計算だけを試す。

[Parse.csproj](Parse.csproj) は Linux x64、SDK 10.0.405、Release、net10.0、MSTest 3.8.3、System.CommandLine 2.0.0-beta4.22272.1。解決された 15 依存は [設定保存](../model/README.ja.md) の表から Moq、Castle.Core、System.Diagnostics.EventLog 6.0.0 を外し System.CommandLine を加えた構成。各 MIT。B だけは別に Immutive.Invariants 1.0.0（開発版、MIT）。PowerToys 全体の依存や配布許諾をこの結果から判断しない。

[link.py](link.py) は既存の LICENSE・NOTICE.md を要求する。レビュー後、テストの抽出先にも両表示を複製するようにした。B では製品側の追加通知も別に保持する。専用の一時コピーだけを使う。CliOptions、ResizeUnit、ResizeFit、コマンド・オプション、リソース参照は製品のソースを直接コンパイルする。英語リソースを XML から読む。[StandIns.cs](StandIns.cs) の設定へのアクセスは例外になる。B は ResizeDimension も含める。採点用の試験は R の上流試験から今回の対象を抽出し、独立例を加える。生成した試験用ファイルや出力を持ち出さない。

## パーサー

`pttrial` は空の一時ディレクトリで、SDK を固定した global.json を置く。以下は pjudge と pttrial が並ぶ場所から行う。環境変数 U・R・A・B は [対象版](../../pins.csv) から準備した親、統合、各提出を再生したルート。NUGET_PACKAGES は初回版を含むローカル NuGet キャッシュ（ライセンス確認済みの .nupkg を保持）。B のパッケージは [開発版の固定と追試](../../adoption.ja.md) を参照。

```bash
python3 -B pjudge/portable/link.py "$U" "$U" pttrial/base --base
python3 -B pjudge/portable/link.py "$R" "$R" pttrial/R
python3 -B pjudge/portable/link.py "$A" "$R" pttrial/A
python3 -B pjudge/portable/link.py "$B" "$R" pttrial/B --extra Models/ResizeDimension.cs

test_parser() (
    set -eu
    cd "pttrial/$1"
    use=false
    case "$1" in B*) use=true ;; esac
    dotnet restore Parse.csproj --source "$NUGET_PACKAGES" -p:NuGetAudit=false -p:UseImmutive=$use -m:1
    dotnet build Parse.csproj -p:UseImmutive=$use -p:UseSharedCompilation=false --no-restore -c Release -m:1
    dotnet test Parse.csproj --no-build --no-restore -p:UseImmutive=$use -c Release -m:1 \
        --logger "trx;LogFileName=$1.trx" --results-directory "$PWD/results"
)
for tag in base A B R; do test_parser "$tag"; done
```

親の既存 26 件と、A/B/R の 26 + 11 + 21 件で比較した。準備時には SDK のエントリポイントを無効にして CS5001 になり、共通のプロジェクトを直して親と R で実行を確認した。補助用の初期障害は提出の修正に数えない。

## 数値計算

同じ `link.py` を使って別の新規出力（例 A → AMath）を準備し、ビルド前に次を追加する。訂正後も同じ手順を別の出力先で行う。

```bash
python3 -B pjudge/portable/geometry.py pttrial/AMath
test_parser AMath
```

[geometry.py](geometry.py) は元の権利表示を残し、ResizeSize の自動寸法判定と単位換算、ResizeOperation の寸法計算とそこから呼ぶ範囲検査・丸めのメソッドを編集せずに抜き出す。[Geometry.cs](Geometry.cs) の小さな設定型・構造体を使い、元の画像幅・高さ・DPI を与える。切り抜き・小数・不正値など 10 例を先に実施し、レビュー後に中間値 2 例と例外型の一致 2 例を加えた。後の全 72 件は最初の 58 件を含む。計算メソッドからの例外送出と Windows の画像試験の結果を区別する。

## 導入手順

[mapped.py](mapped.py) は提出 B の設定で取得元 2 か所（URL と相対パス） だけをそれぞれローカルミラーと試験品の置き場所に変える。ミラー側に旧製品もある状態で、指定した製品のバイト列が選択されたことを確認する。初回版はミラーと同じバイト列であり、それだけでは取得元を識別できない。独立した新しい出力先で次を各版 2 回ずつ行う。初回版と改善版は単一の .nupkg を置いた異なるディレクトリを使う。

```bash
python3 -B pjudge/portable/link.py "$B" "$R" "$NEW" --extra Models/ResizeDimension.cs
python3 -B pjudge/portable/mapped.py "$NEW" "$B/nuget.config" "$NUGET_PACKAGES" "$PACKAGE_DIR"
```

初回 B もクリア指定の後への追加と単一 ID の割り当てを満たしている。パッケージ復元用キャッシュは毎回空にする。これは取得元、ライブラリの読み込みとパーサーの追試。Windows 全体の復元、上流への依存追加申請や配布は行っていない。
