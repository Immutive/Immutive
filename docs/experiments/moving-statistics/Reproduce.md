# 再現手順と境界

[結果](README.md) ・ [事前条件](Protocol.md) ・ [製品への反映](Products.md)

実装時間の再現と確定した提出物の追試は別である。ここでは後者を説明する。前者を再試行する場合は新しい実装担当に自群の既存版とその時点の spec だけを渡す。先の要求や保存済みの回答を見た担当は独立試行として数えない。

## 環境

Linux x86_64、Xeon Platinum 8573C、CPU 制限4、メモリ上限16 GiB、SDK 8.0.428、.NET 8.0.34、Python 3、Git、unzip、taskset。製品のローカル pack には別途 SDK 10.0.405。比較は net8.0 Release、C# 12、暗黙 using なし。数値ベンチは1論理 CPU に固定し、TieredCompilation を無効化。開発時は小さな [検査プロジェクト](Empty.csproj.in) も各担当に渡した。R だけは既存の拡張メソッド解決のため上流 DLL を参照。R の既存クラスを partial にして追加コードと同じ型にし、S3 では [追記文](submissions/R3/on-push.txt) を Push 冒頭に挿入した。A/B/C は [観測仕様](spec/0.md) から自作。検査は実際の Math.NET プロジェクトを複製して組み込んだ。

下記はこの研究ブランチのリポジトリルートから実行する Bash 例。製品の履歴も取得できる完全なチェックアウトを使う。SDK はそれぞれの global.json が解決できるようにする。別々のインストールでは pack の後に PATH と DOTNET_ROOT を切り替える。比較に使うディレクトリは毎回新しく作る。上流の clone は参照専用で、公開も push もしない。製品はローカルのビルドで、同じ版番号の配布済みバイナリと同一とは限らない。

```bash
set -eu
root=$PWD
lab=$root/docs/experiments/moving-statistics
work=$(mktemp -d)
export MATHNET=$work/up STUDY_FEED=$work/feed
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_PROCESSOR_COUNT=2
mkdir -p "$work"/{feed,work,log}
git clone --no-checkout https://github.com/mathnet/mathnet-numerics.git "$MATHNET"
git -C "$MATHNET" checkout --detach 84e9432bc1e8a6b2ae7acd32cda4175abeaeaed1

# C、P、Q を混ぜずに作る。公開や配布は行わない。
pack_study_version() {
    tag=$1
    sha=$2
    git -C "$root" worktree add --detach "$work/src-$tag" "$sha"
    dir=$work/pack-$tag
    mkdir -p "$dir"
    (cd "$work/src-$tag/products/ValueCollections"
     dotnet pack src/Immutive.ValueCollections/Immutive.ValueCollections.csproj -c Release -o "$dir" -p:UseSharedCompilation=false -m:1)
    unzip -q "$dir/Immutive.ValueCollections.1.1.1.nupkg" 'lib/netstandard2.0/*' -d "$dir"
}
pack_study_version C 1473e39136f15a61b30d97f39a2e3929ee5256d7e0e77029d206bf86ed2bcb9a
pack_study_version P d635fde062fc025ee087e07fc8a56de09c1e8081b2482b77b6e42f29bcd0de51
pack_study_version Q 8c57ca5193f8192a68bc12c85dc18b028332a3117cd6fc1a00938d44455f28f3
cp "$work/pack-C/"*.nupkg "$STUDY_FEED/"
export NUGET_PACKAGES=$work/consumer-cache
export STUDY_CACHE=https://api.nuget.org/v3/index.json
cd "$work/work"
cp "$MATHNET/global.json" .
dotnet --version
```

CI 用のリリースパッケージは作らない。ローカルで用いた P/Q の測定時は各候補のコードをコミット直前に pack している。上の SHA は対応するソース内容を固定する。Source Link、生成日時、コミット情報までバイト単位での一致は要求しない。初回の復元では上流依存を事前取得し、製品 ID はローカル物だけを使用する。外部に同じ版が存在する場合は、下記のように隔離したキャッシュへ先にローカル物を入れ、実際に選ばれた DLL を照合する。

```bash
# 新しいキャッシュで、同じ ID の復元元をこの実験にだけ限定する。
cp "$lab/nodes/Probe.csproj" Preload.csproj
cat > NuGet.Config <<EOF
<configuration>
  <packageSources>
    <clear/>
    <add key="study" value="$STUDY_FEED"/>
    <add key="public" value="$STUDY_CACHE"/>
  </packageSources>
  <packageSourceMapping>
    <packageSource key="study"><package pattern="Immutive.ValueCollections"/></packageSource>
    <packageSource key="public"><package pattern="*"/></packageSource>
  </packageSourceMapping>
</configuration>
EOF
dotnet restore Preload.csproj --configfile NuGet.Config
cmp "$work/pack-C/lib/netstandard2.0/Immutive.ValueCollections.dll" "$NUGET_PACKAGES/immutive.valuecollections/1.1.1/lib/netstandard2.0/Immutive.ValueCollections.dll"
```

上の設定は追試用の一時ディレクトリだけに作る。初回復元後は NuGet.Config の指定を継続するか、復元済みキャッシュとローカルフィードを使用する。既存プロジェクトの NuGet.Config は編集しない。

## 実アプリへの組み込みと検査

```bash
for key in R0 A0 B0 C0 R1 A1 B1 C1 R2 A2 B2 C2 R3 A3 B3 C3 X0 X3
do
    python3 "$lab/replay.py" "$key" > "$work/log/$key.txt" 2>&1
    grep -E 'TOTAL |Test Count:|build_s' "$work/log/$key.txt"
done
for tag in P Q
do
    for stage in 0 1 2 3
    do
        python3 "$lab/recheck.py" "$tag$stage" "$work/pack-$tag/lib/netstandard2.0/Immutive.ValueCollections.dll"
    done
done
python3 "$lab/numeric/compare.py"
python3 "$lab/perf/host.py"
python3 "$lab/perf/final.py" extra R3 A3 B3 C3 X3 P3 Q3
```

- replay.py は上流側のプロジェクト、ルートのビルド設定、対象の NUnit テストだけを一時領域で使う。既存ヘッダーを保持し、上流に書き込まない。上流テストと独立検査は別プロセス。X0/X3 は C の提出で型名を標準の対応型に置換。X3 の物理ブロック構造と等価・ハッシュのコードは変更しない。
- R の実装変更は partial 化、追記文と自作コードだけで再構築できる。P と Q は C の実行ディレクトリを複製して製品 DLL のみを差し替える。検査に使うランタイムは全て net8.0。R0 起点と比較する数値追試は S0 と S3、追加の履歴追試は S3 に限定。
- 本体の時間は復元後の dotnet build。全群で RunAnalyzers=false として利用先のコンパイル条件を統一した。追加で C3 を RunAnalyzers=true、-t:Rebuild でビルドし、警告0・エラー0を確認。診断能力そのものを評価する試験は行っていない。製品単体のテストは通常の検査設定。上流の他ターゲット、パッケージ配布、他機能の全回帰、上流の開発チームによる保守負担は評価していない。

## 性能追試

次の例で論理 CPU 番号2が使えない場合は利用可能な1つに替える。最初の呼び出しで実行ファイルを用意する。異なるディレクトリを引数にして各プロセスを直列に動かす。S3 は R3 の公開面で共通ドライバーを1回だけビルドし、各提出の Tests.deps.json で個別の依存を解決する。性能比較中は他のビルドを止める。

```bash
MEASURE_BUILD_ONLY=1 python3 "$lab/perf/measure.py" R0 A0 B0 C0 X0 P0
export MEASURE_REUSE=1
taskset -c 2 python3 "$lab/perf/measure.py" R0 A0 B0 C0 > initial.csv
taskset -c 2 python3 "$lab/perf/final.py" measure R3 A3 B3 C3 > final.csv
taskset -c 2 python3 "$lab/perf/measure.py" C0 X0 P0 > control0.csv
taskset -c 2 python3 "$lab/perf/final.py" measure C3 X3 P3 > control3.csv
taskset -c 2 python3 "$lab/perf/final.py" measure C3 P3 Q3 > combined-perf.csv
python3 "$lab/changes.py"
```

Time はウォームアップ後の Stopwatch と GC.GetAllocatedBytesForCurrentThread。保持量は GC.GetTotalMemory(true) による保存前後の差。forkSaved と captureSaved のバイトは合計、他の割当は各操作当たり。主要4群は4巡で全群が先頭を1回ずつ担当。補助3条件は4巡で先頭が1回重複する。小さい差は順序・プロセスの揺らぎがある。再現時は上記の出力を保存済みの数値と別の場所で集計する。summary.py は同じ階層の results を読み、*-medians.csv を更新する。既存の記録の上書きを避けるため、別フォルダーに同スクリプトと results のコピーを置いてから集計する。

## 製品の個別測定

```bash
for d in nodes equality text-keys
do
    mkdir -p "$d"
    cp "$lab/$d/"* "$d/"
    dotnet build "$d" -c Release
done
export DOTNET_TieredCompilation=0
dll=Immutive.ValueCollections.dll
for d in nodes equality text-keys
do
    assembly=Keys
    tag=Q
    if [ "$d" = nodes ]; then assembly=Probe; tag=P; fi
    cp -R "$d/bin/Release/net8.0" "$d-after"
    cp "$work/pack-$tag/lib/netstandard2.0/$dll" "$d-after/"
    taskset -c 2 dotnet "$d/bin/Release/net8.0/$assembly.dll" > "$d-before.csv"
    taskset -c 2 dotnet "$d-after/$assembly.dll" > "$d-after.csv"
done
```

- nodes は各型1回ウォームアップ後に5回。保持量はノードの大きさと一致するとは限らない。equality の標準キーは自作の単一スレッド用比較対象。公開実装と同等のスレッドセーフなキャッシュまでは実装していない。
- 最終反復は equality は元→候補→元→候補、text-keys は元→候補→候補→元の順。各4巡を2回ずつ実行し、[比較コード](compare-keys.py) で8件の中央値を取った。初案と値型限定の試行も results に残し、最終案だけを採択した。初案は `typeof(T).IsValueType` の絞り込みなし、次案は絞り込みあり、いずれもハッシュ計算は GetHashCode の本体に記述した。最終版では非公開の計算処理を分離した。
- 製品の確認にはリポジトリ既存の eng/route.py --audit、製品の eng/validate.py --check、.NET 10 の対象テスト、PR での ValueCollections 全件テスト、ValueCollections の既存 Windows 互換性検査を使った。1.0.0 の公開 Release の3資産は eng/cutover.json の固定値と照合し、eng/vc_baseline.py の verify で元コミット・マニフェスト・パッケージを検査した。API からの取得が認証エラーとなったため公開 Release の直接リンクで取得。Microsoft.DotNet.ApiCompat.Tool 10.0.103 の package と --baseline-package、--enable-rule-cannot-change-parameter-name で比較した。

## 権利と配布境界

[Math.NET の固定コミット](https://github.com/mathnet/mathnet-numerics/tree/84e9432bc1e8a6b2ae7acd32cda4175abeaeaed1) の LICENSE.md は MIT。対象ソース・テストの表示は [事前確認](Protocol.md) の通り。上流本体・追加の従属ファイル・NUnit のテスト実体は Git でその都度取得し、研究ブランチには持ち込まない。画像、外部ファイルのテスト入力、MKL・ネイティブプロバイダーは使用しない。入力は自己生成。上流の変更・投稿や他者向けの配布は行っていない。

- NUnit と NUnitLite 3.13.3 の LICENSE.txt は MIT、Math.NET の既存ビルド用アナライザーは MIT。Microsoft.NETFramework.ReferenceAssemblies は既存ビルド宣言だけで、統計試験の実行先は .NET 8。各パッケージの権利表示を保った状態で検査した。
- ValueCollections は Apache-2.0、製品の LICENSE と NOTICE を確認。推移依存3件は nuspec 上 MIT。System.Memory は net8.0 実行時には別 DLL を追加しない。上流のコード、パッケージ、DLL、テストデータは配布しない。検証用の一時作業領域でのみ使用する。

## 追加試験の追試

上の検査を完了した一時作業ディレクトリで実行する。serial は復元済みのライブラリを直列に再ビルドする。cadence は検査済みの各実行ディレクトリをそのまま使う。いずれも結果の保存先を新規に用意し、過去の候補を残した作業ディレクトリは再利用しない。

```bash
cd "$work/work"
python3 "$lab/serial.py" > serial.csv
dll=Immutive.ValueCollections.dll
taskset -c 2 python3 "$lab/cadence/run.py" "$work/pack-Q/lib/netstandard2.0/$dll"

mkdir history
cp "$lab/history/"* history/
dotnet build history -c Release
for tag in C P Q
do
    cp -R history/bin/Release/net8.0 "history/$tag"
    cp "$work/pack-$tag/lib/netstandard2.0/$dll" "history/$tag/"
    DOTNET_TieredCompilation=0 taskset -c 2 dotnet "history/$tag/History.dll" "$tag" > "history-$tag.csv"
done
```

[窓の保存頻度](cadence/Scope.md) の初回は既存の Q3 ディレクトリが残り、値型限定の旧候補を測っていた。初回の製品 DLL の SHA-256 は `6dfeec7d114a96c78a5f810e930c7a84b51cfac3caf2897d47523e4a598e613c`。全条件を取り直した Q3 と [編集履歴](history/Scope.md) の Q は同じ最終候補 `11189acb56fc47a07ab46b8b67e930d261a624f11da7062622bc8dbc3f3249a1`。追試では今回生成した DLL と Q3 内のものを実行前にバイト比較する。第三者のローカルビルドが上記ハッシュと一致する必要はない。
