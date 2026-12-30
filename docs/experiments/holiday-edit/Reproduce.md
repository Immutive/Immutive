# 休日編集の追試

[事前条件](Protocol.md) と [権利の確認](Rights.md) を先に参照。隔離した Linux x64 の作業ディレクトリを使い、生成物は持ち出さない。Xeon Platinum 8573C 仮想環境、Debian 13、tzdata 2026c、libicu76、CPU 上限4、メモリ16 GiB、.NET SDK 11.0.101 と 10.0.405、実行時 10.0.16、Python 3、Bash、git、unzip、taskset。固定 CPU は 2。別の CPU を使うときは probe/run.sh、probe/cross.sh 内と下の指定をそろえる。初回はパッケージの復元、VSTest はローカル通信が必要。

## 入力を分離する

この研究ブランチのルートから開始する。製品の2版は同一バージョン番号のため、最初のローカルパッケージだけを実験用の空キャッシュに入れる。改良版は後から DLL を差し替える。上流の作業ツリーは変更しない。

```bash
set -eu
lab="$PWD/docs/experiments/holiday-edit"
work=$(mktemp -d)
git fetch origin main
git worktree add --detach "$work/source" f29bc331be91b3ae9111fe5ab8b65f1356b0a7705e4d85396596041a31ab3fa9
git worktree add --detach "$work/candidate" b8894c020e45b872a589a719bd5046c86b89c7d7aaf74b2a0a435f7dc227c906
cd "$work"
export DOTNET_PROCESSOR_COUNT=2 DOTNET_CLI_USE_MSBUILD_SERVER=0 MSBUILDDISABLENODEREUSE=1
for pair in source/feed candidate/improved; do
  (cd "${pair%/*}/products/ValueCollections"
   dotnet pack src/Immutive.ValueCollections -c Release -o "$work/${pair#*/}" -m:1 -p:UseSharedCompilation=false)
done
(cd improved && unzip -q *.nupkg 'lib/net10.0/*')
export NUGET_PACKAGES="$work/cache"
cp -R "$lab/probe" probe
dotnet build probe -c Release --source "$work/feed"
git clone --no-checkout https://github.com/quartznet/quartznet.git up
git -C up checkout --detach f864a7d5c909a39d77e6baf1881c9685d33b6223
mkdir -p base/src selected
cp -a up/{global.json,license.txt,*.props,*.targets,*.snk,*.config,.editorconfig,Analyzers} base/
cp -a up/src/{Quartz,Quartz.Analyzers,Quartz.Serialization.Newtonsoft} base/src/
cp "$lab/Selected.csproj.in" selected/Selected.csproj
(cd base
 dotnet restore src/Quartz.Serialization.Newtonsoft -p:NuGetAudit=false -m:1
 dotnet build src/Quartz.Serialization.Newtonsoft -f net10.0 -c Release --no-restore -m:1 -p:UseSharedCompilation=false)
dotnet restore selected -p:NuGetAudit=false -m:1
dotnet build selected -c Release --no-restore -m:1 -p:BuildProjectReferences=false -p:UseSharedCompilation=false
dotnet test selected --no-build -c Release --logger 'trx;LogFileName=base.trx'
```

上流そのままの本体・Newtonsoft と対象テストをこの順で作る。計測時に上流の原本と依存の取得を混ぜない。テスト用プロジェクトは既存5組と補助2ファイルを直接参照し、VSTest で同じケースと結果を照合する。上流の配布用ビルドや全テスト実行とは範囲が異なる。時刻帯データによる Amman の除外数の違いを検出した場合は base.trx の結果を確認する。summarize.py は各追試の原本との一致を検査し、今回の記録からの環境差は別に表示する。

## 保存済みの各提出を検証する

```bash
keys='R0 A0 B0 C0 R1 A1 B1 C1 C3 B3 A3 R3 R2 A2 B2 C2 R2r A2r B2r X3'
python3 "$lab/quick.py" $keys Y3
python3 "$lab/integrate.py" $keys
python3 "$lab/measure.py" prepare
python3 "$lab/measure.py" replace P0 P1 P2 P3
python3 "$lab/upstream.py" $keys P0 P1 P2 P3
git -C up status --porcelain
python3 "$lab/cost.py" > cost.csv
```

- [quick.py](quick.py) は提出の都度行った早期検査を再現する。対象ソースだけを上流の内部メンバーが参照できるテストアセンブリに入れる。未補正の型置換 Y3 はここまで。
- [integrate.py](integrate.py) は原本から毎回対象ファイル・プロジェクトを復元し、日付の格納・操作だけを [提出](submissions) に接続する。R は元の実装を維持。A/B/C と対照は共通で、読み戻し、列挙、照会、複製、件数、集合比較を提出の操作へつなぐ。各段階の実装は自己検査の後に固定済み。上の順番は確定後の再ビルド順。S2 初回も保存し、訂正に r を付けた。X3 は別の作業コピーで並行ビルドし、結果の行を build.csv に追加した。
- 時間は復元を除く本体の Release 再ビルド1回。依存を先に構築し、再ビルドでは解析器の検査を省き、警告をエラー扱いにせず、生成ソースを出力した。S0 は共有コンパイラーの起動待ちがあり、以後と追試用スクリプトは共有を無効にした。生成量は出力パスにも依存する。別ビルドと CPU を共有した時間があり、差を依存追加による純増と解釈できない。
- [upstream.py](upstream.py) は元のテスト出力をコピーし、比較する Quartz.dll と必要な製品 DLL を置く。独立検査の Quartz.dll とバイト一致を検証し、TRX のテスト名と結果を原本と照合する。P は利用側を再コンパイルせず C の製品 DLL だけを置き換える。

## 性能と集計

```bash
bash "$lab/probe/run.sh"
for s in 0 3; do
  taskset -c 2 python3 "$lab/measure.py" "trial$s" R$s A$s B$s C$s
done
taskset -c 2 python3 "$lab/measure.py" control C3 X3 P3
taskset -c 2 python3 "$lab/measure.py" repeat C3 P3
python3 "$lab/summarize.py"
bash "$lab/probe/cross.sh"
```

[Bench.cs](Bench.cs) は各操作512回暖機し、成功・拒否をループ内でも照合。階層コンパイルを無効にしてプロセスを都度起動、群の先頭を巡ごとにずらす。個々の処理時間は Stopwatch、割当は当該スレッドの差分。`keep` は1件ずつ日付を移し過去版2,048個を同時に保持した状態で、強制 GC 後のヒープ量の差を取る。配列自体は測定前に確保。負荷の混じった製品単体の初回 [probe-busy.csv](results/probe-busy.csv) は保管し、他のビルドの終了後に同じ手順を再実行した。追試では1組の before / after を作成すればよい。実行ごとに新しい作業領域を使う。

## 実装試行の再現条件

[仕様](spec) を段階ごとに渡す。R は S1 から。各群の独立した [自己ビルド用プロジェクト](Trial.csproj.in) に、共通の空の partial クラスを用意する。R のみ原本の日付フィールドと基本操作を含める。C は `-p:UseProduct=true` と製品の日本語 README、パッケージの公開 XML を使用。事前 restore 後、自己確認は `dotnet build Trial.csproj -c Release --no-restore -m:1` に同じプロパティを設定。S3 は訂正済みの自群の提出と既知の要求だけを引継ぐ。各回の開始・提出の秒時刻と自己ビルド回数は [effort.csv](results/effort.csv) に残した。再実行で同じコードや同じ時間が得られる保証はない。
