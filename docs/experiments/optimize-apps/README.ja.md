[English](README.md)

# 実アプリで変更後の計算をどこまで省けるか

[研究 #464](https://github.com/Immutive/Immutive/issues/464) では旧試作の再現と、別に実装したパッケージを現行アプリへ追加した時の検査を分ける。基準は [main の検証版](https://github.com/Immutive/Immutive/tree/c708e0e6abc4820ae434fae2c8305ed5c0670f538edac3cfe6b9925513ba56f5)。Linux x64、SDK 10.0.405、ランタイム 10.0.16、Release。機能検査を並行実行したため、その際の経過時間は性能の比較に使わない。

## 旧試作を再現する

リポジトリのルートで以下を実行する。必要な各調査ブランチを取得しておく。このブランチでは、基準にした main の工場ソースを変更していない。検査後も各版を独立して追試できる。

```bash
set -eu
main=$(git rev-parse --show-toplevel)
work=$(mktemp -d)
echo "$work"
git worktree add --detach "$work/415" 1b3e2eef4ad22b930434aa8d651aa52780e80c631b684bd33861401b9370eac8
git worktree add --detach "$work/425" cd25801d08f6c4d22c0184259bbe86c905e0ca78a27a1691407129e573612f3c
git worktree add --detach "$work/440" e019cea906d612b67625a7aa69898f3ec46cad00966bbaa615ee40f9d2c65479
git worktree add --detach "$work/444" 6a65cb8273c4a5d71d3f36c99e0ffec214e7596eedb70fe3b89c20f0705d292b
for n in 415 425; do
  cd "$work/$n/docs/experiments/optimize-alpha"
  dotnet pack Runtime -c Release -o packages -p:EnableSourceControlManagerQueries=false -p:EnableSourceLink=false
  python3 -B tests/run.py packages
done
build_replay() {
  dotnet build "$@" -c Release -m:1 -p:EnableSourceControlManagerQueries=false -p:EnableSourceLink=false
}
cd "$work/440/docs/experiments/optimize-contracts"
for p in Math Product Delta Factory FactoryEditor; do
  build_replay "$p"
  dotnet "$p/bin/Release/net10.0/$p.dll" --check
done
cd "$work/444/docs/experiments/optimize-evidence"
build_replay Trials
build_replay Composition
app=Trials/bin/Release/net10.0/Trials.dll
dotnet "$app" --check
dotnet Composition/bin/Release/net10.0/Composition.dll
dotnet "$app" --edit speed=120 price=40 other=85 end=1080 price=bad speed=100 price=45 undo redo
dotnet "$app" --retained
build_replay Trials -p:Review=false -t:Rebuild
dotnet "$app" --expect-raw
# 試作の依存は保ち、工場のソースだけを入れ替える。
build_replay Trials -p:Ex="$main/examples/FactorySimulator" --no-restore --no-dependencies -t:Rebuild
dotnet "$app" --expect-raw
```

- [#415](https://github.com/Immutive/Immutive/tree/1b3e2eef4ad22b930434aa8d651aa52780e80c631b684bd33861401b9370eac8/docs/experiments/optimize-alpha/tests) のローカル α1 で5検査、[#425](https://github.com/Immutive/Immutive/tree/cd25801d08f6c4d22c0184259bbe86c905e0ca78a27a1691407129e573612f3c/docs/experiments/optimize-alpha/tests) の α2 で10検査に合格。同じ利用側 DLL のまま依存 DLL を替えたら元の処理に戻る。α2 の自動選択、強制、停止、差し替え、生成なしはすべて副作用 1,100 回。特定の測定結果は要求していない。外部業務アプリの NLedger と QuantConnect の記録は [前回](https://github.com/Immutive/Immutive/blob/cd25801d08f6c4d22c0184259bbe86c905e0ca78a27a1691407129e573612f3c/docs/experiments/optimize-alpha/RESULTS.ja.md) を参照。
- [#440](https://github.com/Immutive/Immutive/tree/e019cea906d612b67625a7aa69898f3ec46cad00966bbaa615ee40f9d2c65479/docs/experiments/optimize-contracts) で Math.NET 5.0.0 の LU と補間の再利用36回、構築18回、配列の検査付きでは再利用10回、構築14回。特異行列や NaN、結果ベクトル書換後も各要素のビットを照合。ValueSortedSet で6箇所・102,400比較、明細は2,048編集で差分1,955回・初回含む全走査94回。外部更新、無効な添字、途中のオーバーフローにも対応した。
- 工場では #440 の検証込み再利用178回、検証を省かない再利用176回、根拠なし0回。編集時は混合32操作のうち参照だけなら12回、厳密比較なら24回。これを [#444](https://github.com/Immutive/Immutive/tree/6a65cb8273c4a5d71d3f36c99e0ffec214e7596eedb70fe3b89c20f0705d292b/docs/experiments/optimize-evidence) で照合し、厳密比較と同じ24回を速度表の新旧比較0行で再現。手書きも24回。全件同じ式を実行する通常版は再利用0回。
- 5製品の情報を32通りに絞った工場の検査と、型・規則の組合せを実際に変えた32通り＋4対照に合格。後者で全件28、検査付き差分2、差分2。数量の集計で差分更新8回、同じ式で対象だけを設備番号に替えると24回。
- 工場の10経路548遷移で、小数表現・配列と行の同一性・別工場の割込み・失敗後の訂正を確認。単価が不正な間に速度を変えても日産59,400のまま、単価を45に直すと速度も効いて54,000になる。直前の編集だけでは再計算範囲を決められない。Undo・Redo で保留と復帰を再現した。
- 現在と履歴80版が保持する4,096行の速度表は通常・自動・部分複製で81配列、4,176行オブジェクト、参照スロット2,654,208 B。配列と変更済み行の共有を許すと1配列、4,096行、32,768 B。これは参照スロットのみの算出値。共有を許すと参照同一性の観測が変わる。

### 安全でも得にならない場合

[#440 の当時の比較](https://github.com/Immutive/Immutive/blob/e019cea906d612b67625a7aa69898f3ec46cad00966bbaa615ee40f9d2c65479/docs/experiments/optimize-contracts/README.ja.md) では 64×64 の係数を固定し右辺だけ変えた場合に通常184.30、自動7.54、手書き8.66 µs。係数を毎回変えると通常172.25、自動185.68 µs。LU 分解を再利用する知識は手書きで、型や引数の形を Roslyn が選ぶ。単一スレッド、managed 実装、次元と実際の provider の一致が必要。可変配列は呼出し中の不変を前提として全係数をビット照合する。読み取り専用の型だけでは別名の書込みを除けない。認識時の参照アセンブリ版の確認だけで実行時の差し替え全般を保証できないため、外部ライブラリの新しい版やバックエンドは改めて検証する。

[#444 の当時の比較](https://github.com/Immutive/Immutive/blob/6a65cb8273c4a5d71d3f36c99e0ffec214e7596eedb70fe3b89c20f0705d292b/docs/experiments/optimize-evidence/README.ja.md) でも使用中の速度を変更するだけなら通常62.66、自動73.36 µs。再利用できない操作で編集元の確認費用が残る。いずれも以前の試作の記録であり、今回再現した値は上記の検査結果と操作数。製品候補がこれらの呼出しを置換することを意味しない。

生成は旧工場の3ファイルが一致する場合に限られている。確認用ファイルを外した場合と、工場のソースだけを [#452 統合後](https://github.com/Immutive/Immutive/pull/452) に替えた場合の両方で、実際に `BUILD None unreviewed`、`PASS unreviewed source => original` となった。後者は同じ古いライブラリ・試作のままソースの変化で撤回できるかの検査。現行版では128台以上の工場で速度表を設備別に索引化し、検証と構築で共有している。旧版の計測値で現行版の利点を判断できない。

## 実アプリの追試

`apps.py` は固定した main から製品と事例を一時ディレクトリに展開する。指定したローカルパッケージだけを事例側の一時的な MSBuild 設定で追加し、NuGet が復元したハッシュを照合する。既存の C# とプロジェクトファイルは変えない。

```bash
cd docs/experiments/optimize-apps
python3 -B apps.py
python3 -B apps.py /path/to/Immutive.Optimize.0.2.0-beta.1.nupkg
```

各構成で初回の復元込みビルド時間、アプリ DLL と Optimize の生成ファイル数・バイト数、既存の検査結果が出る。順序は工場、設定、受注。各呼出し内で先に構築した依存を再利用する。別ビルドの同じ版がキャッシュにあれば、新しい `NUGET_PACKAGES` を指定する。今回は復元済みの依存を利用するために NuGet の監査を無効にした。配布の品質判定や脆弱性検査に代わるものではない。

固定したローカル nupkg は 0.2.0-beta.1（32,016 B、SHA-512 `8f7620cbb6d8b558ae6b4ce04e21224f2bc4a9a8c91cbe033ae2f611bc098b54f9bc25a9701266fefc321e2353ea09964a7554c2ec770191a7fa49e665f5389f`）。開発中の一時点の追試であり、同じ版名でも後続ビルドは別の成果物となる。

| 既存の検査 | 通常版と導入版で合格した数 | それぞれのアプリ DLL (B) | 通常 / 導入のビルド記録 (秒) |
|---|---:|---:|---:|
| FactorySimulator.Checks | 265＋203＋118 | 284,160 | 120.29 / 73.05 |
| ConfigurationEditor --check | 124 | 159,744 | 36.99 / 20.41 |
| BusinessDataManagement --check | 1,510 | 184,832 | 38.73 / 27.84 |

3例とも追加後の自動生成は0ファイル、0 B。表の DLL はアプリ本体であり、導入物に追加される Optimize ランタイムは含めていない。画面描画や操作の短縮を測っていない。ビルド時間は依存の共有と他の作業の影響が異なる各1回の値で、導入によってビルドが短縮したとは言えない。

### 製品の境界

| 例 | 読める根拠 | 追加の短縮を見送る理由 |
|---|---|---|
| FactorySimulator | `EditRows.PendingRows()` は下書きの行、`Changes()` は追加・削除・相対移動をそれぞれ原本に対して示す。 | `Editor.Set` の変換失敗は独自の `state.Invalid` にある。直近の有効入力とセッション原本の一致が必要。計算は decimal と複数表の関連を含む。 |
| ConfigurationEditor | `Comparison.Verify` の `input!.Queues.Sum(q => (long)q.Slots)` は整数から long への単純な射影。 | `ImmutableArray<QueueRule>` の QueueRule は参照型。検査の当該経路は最大32件で、既に受理時に合計も得ている。 |
| BusinessDataManagement | 予約数があり、明細を追加・削除すると在庫が変わる。 | カタログ本体は配列で検索・並び順・ページと小計を1回の走査で計算する。グループ小計の Sum は5要素の配列。 |

3例はすべて StructuralView・Invariants・ValueCollections・Immutability をプロジェクトから参照する。Purity の検査は別の5製品例に含めた。これらの実アプリで、入力モデルの置換や依存関係の二重定義をしてまで自動適用を増やす根拠は得られていない。実操作で更新後の再計算が支配的になり、編集元・受理された値・数値表現・順序の関係が分かれば再評価できる。

### 5製品とパッケージの結合例

パッケージを指定した実行では、続けて [出荷数量の検査](Five/Program.cs) を行う。StructuralView による箱数の入力エラー中に、箱あたりの個数を5から8へ変更する。箱数20は Invariants の上限100を超えるため拒否。3に訂正すると両方が有効になり、10個から24個に変わる。Undo で再び構築できず、Redo で同じ値が得られる。Immutability は出荷と日別負荷、Purity は上限を判定する式を検査する。

```csharp
var revised = initial.SetItem(42, new DailyLoad(fixedOrder.Boxes * fixedOrder.PerBox));
static int Total(ValueList<DailyLoad> days) => days.Sum(day => day.Units);
```

256日で2,560 → 2,574。続けて2行を変えると2,573。説明モードで全走査2回（初回と、連続編集で直接の更新元が失われた場合）、同じ入力の再利用1回、差分1回、2件の入力で通常経路1回を検査した。Optimize 由来の生成は1ファイル2,300 B、アプリ DLL 25,088 B。パッケージが使った根拠は、ValueList の型と版、単一更新の参照関係、安全な整数読み出し。残る4製品の保証を自動推論に取り込む部分は旧試作の成果に限られる。

### 独立レビューで見つけた導入時の反例

上記ビルドを参照する C# 14 のコンソールアプリで以下を別々に試した。どちらも `-p:ImmutiveOptimize=off` ではビルドできる。製品側で見送りと回帰検査が必要になる条件を [#463](https://github.com/Immutive/Immutive/issues/463) の担当に共有した。

1. `ImmutableList<Line>` を使い、`readonly record struct Line(int N);` と `rows.Min<Line, int>(row => row.N)` または `rows.Max<Line, int>(row => row.N)` を書く。明示した型引数2個に対し、生成された処理には型引数が1個しかなく CS9177。
2. 次の1行を A.cs と B.cs の両方に置く。`using System.Collections.Immutable; file static class Example { public static int Total() => ImmutableList.Create(1).Sum(x => x); }`。各型はファイルローカルだが呼出し位置を区別できず CS9233。片側だけにコメントを加えればビルドできる。

### 修正版の追試

[#468 統合後](https://github.com/Immutive/Immutive/tree/e8fac8d1d176239be5a54808ffcdef26114244f0ca1c83d7a82d3c198e4a07f7) の工場では、部分適用の対象を確定済みの版と下書きでそれぞれ探索する。上と同じディレクトリから、次の版を指定して実行する。`--ref` を省けば最初の追試版を使う。

```bash
ref=e8fac8d1d176239be5a54808ffcdef26114244f0ca1c83d7a82d3c198e4a07f7
python3 -B apps.py --ref "$ref" /path/to/Immutive.Optimize.0.2.0-beta.1.nupkg
python3 -B apps.py --ref "$ref"
```

修正版のローカル 0.2.0-beta.1（39,471 B、SHA-512 `a85f523a4d3ec8b8cfe424475704edeee45d00fb26baf63a17dae11b37d2fa364e91488e9f8593f004996e8daa99cdd336280f544d9325cf4a46d6c955101839`）で型引数を明示した呼出しと同じ内容の2ファイルを同時にビルドできた。説明モードの出力で各対象の見送りと別の Sum の生成を確認。実行時の8個の出力は生成停止時と一致した。

3アプリの通常版・修正版ともに計2,232件が合格し、アプリ DLL のサイズは工場287,232 B、設定159,744 B、受注184,832 B で一致した。工場277＋203＋118件（確定と下書きの2つの版を使う検査が12件増加）、設定124件、受注1,510件で、Optimize の生成は0ファイル。出荷例は全走査2回、再利用1回、差分1回、通常経路1回を維持した。生成は1ファイル2,745 B、アプリ DLL は25,600 B。

### 統合後の確認

[製品の初回統合後](https://github.com/Immutive/Immutive/tree/b8801fdad5cbcfb848454f551186fac9c62ecd90864b6202b657bdcd737bf7e7) は #469 の商品検索と #460 の解析器も含む。前節の `ref` をこの SHA にして通常と [#476 の検証版](https://github.com/Immutive/Immutive/commit/fdaf59dde527e1edfa5fb2488c9f544e168bd67d37f11a3216338be8c8791f5b) のパッケージ（SHA-256 `352970f50f27b59247eab83855075b896ac64c614a76762410897607f05bf8f1`）を照合した。工場598件・設定124件・受注1,525件が各構成で合格。合計2,247件。アプリ DLL は順に287,232 B、159,744 B、185,856 B で各構成とも同じ。受注の検査数は15件増えた。Optimize 由来の生成は各0件。出荷例は1ファイル2,745 B、DLL 25,600 B、走査2、再利用1、差分1、通常復帰1で変わらなかった。操作速度は別の [請求例](https://github.com/Immutive/Immutive/issues/478) で比較する。
