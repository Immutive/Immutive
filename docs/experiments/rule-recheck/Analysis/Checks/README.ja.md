# Purity の並行開発と照合（#536）

3アプリの Model.cs からファクトリを生成するレコードを抜き出し、生成器と同じ Roslyn の型・規則を調べる。入力の宣言、Immutability のマーカー生成器と解析、Invariants の属性宣言は [main の検証時点](https://github.com/Immutive/Immutive/commit/64276a82a23e257ec45c75ec9a0c5727345927941a12d3a062bdca8707c4a347) で固定した。比較側のコピーでは [PR #532 の検証時点](https://github.com/Immutive/Immutive/commit/7b4085b6d8bf61ef12ad0310bbf4e0bbe24f1b97c19f289e05de2c09a6ad3bff) の Purity 解析ソースだけを差し替える。

このフォルダーから実行する。Python 3.12、.NET 10 SDK、Git、上記2コミットのローカルオブジェクト、ビルド依存が必要。2組のソースを git archive で新しい作業先に展開する。

```sh
d=$(mktemp -d)
python3 -B run.py "$d/crosscheck"
```

各実行では、試作の Proof.Pure の判定が、Purity の Inspection を仮定なしで直接呼ぶ判定、手書きの期待値の両方と一致するか確認する。アプリの5規則と、追加の整数式、明示的な checked、変数による除算、時計参照が対象。Proof.Immutable についてはモデルの検証に加え、宣言なしと可変プロパティの拒否を確認する。生成される Range の判定は5規則に含めない。アプリ実行、全機能の互換性、実行時間はこの比較の対象外。

[実行結果](results.txt) は Linux x64、SDK 10.0.405。両版で通常設定の5件を許可し、checked では加減算を含む工場と受注の Fits が PURE002 となり3件を許可した。追加の長い整数式も通常設定のみ許可。時計は PURE001、明示的な checked と変数除算は PURE002。2つの型の反例も拒否し、この範囲では版による差はなかった。

## #537 の統合と #532 の解析変更後

[main](https://github.com/Immutive/Immutive/commit/2c6e9dc8a10ea2c8fa9ec0d5280f7ae10c6109d602e3a4fef97666ba32af5b6c) に ValueCollections の集合比較の改善が入り、[Purity の開発版](https://github.com/Immutive/Immutive/commit/279c3b6f3d8462f82fbdac0202ffc2d2576189675e8f2b9b428eee26c96157f7) では前回の検証以降に解析ソース9ファイルが変更された。3つの対象モデルと反例について[再照合](followup.txt) した。両版で判定は前回と同じだった。参照する両コミットを取得してから、このフォルダーで実行する。

```sh
d=$(mktemp -d)
base=2c6e9dc8a10ea2c8fa9ec0d5280f7ae10c6109d602e3a4fef97666ba32af5b6c
pr=279c3b6f3d8462f82fbdac0202ffc2d2576189675e8f2b9b428eee26c96157f7
python3 -Bu run.py "$d/probe" "$base" "$pr"
```

### 更新後の解析器を含むアプリの再検査

上の静的検査に続いて実験のルートへ戻り、#532 が #537 を含む main を取り込んだ 279c3b6f で確認する。対象版を上書きせず別のコピーを作る。

```sh
set -eu
cd ../..
git worktree add --detach "$d/src" "$pr"
export DOTNET_PROCESSOR_COUNT=3 DOTNET_CLI_USE_MSBUILD_SERVER=0
python3 -Bu build.py "$d/src" "$d/trial" trace --init > "$d/suite.log"
python3 -Bu build.py "$d/src" "$d/trial" trace --driver > "$d/edits.log"
python3 -B integrity.py "$d/src" "$d/trial"
python3 -B audit.py "$d/suite.log" "$d/edits.log" > "$d/audit.csv"
cmp "$d/audit.csv" Results/audit.csv
python3 -B Lab/run.py "$d/src" "$d/lab" > "$d/workflowlab.txt"
cmp "$d/workflowlab.txt" Lab/results.txt
```

既存の入力130ファイルが追試用コピーと一致。工場・設定・受注の既存2,382検査と追加14操作を全件、セッション内、併用で実行した。規則別の [audit.csv](../../Results/audit.csv) と残り3例の [Lab/results.txt](../../Lab/results.txt) は両方とも初回の記録にバイト単位で一致した。既存検査と追加操作のログもビルドの経過表示を除き [suites.txt](../../Results/suites.txt)、[traces.txt](../../Results/traces.txt) と一致した。ビルド時間、実行時間、メモリ、セッション連携を外す対照と高費用規則だけを選ぶ方式の再測定はしていない。
