# Immutability 導入時のビルドと編集の負荷

[製品化 #16](https://github.com/Immutive/Immutive/issues/16) の P4 では、[公開 Alpha](https://github.com/Immutive/Immutive/releases/tag/immutability/v1.0.0-alpha.1) を使い、通常のビルドと未保存の編集を分けて測定した。2026-12-24 時点の結果では、診断ロジックを変更せずに Beta 候補へ進める。以下の許容値は開発上の暫定基準で、個別環境の性能保証ではない。

## 利用側のビルド

- [先行測定の192ビルド](https://github.com/Immutive/Immutive/issues/16#issuecomment-8027766047) では、1,000型と受注レビューのサンプルで、導入前後の時間比の中央値が操作別に0.957～1.033倍だった。個々の測定には順序差があり、最大1.216倍になる例もあった。先行測定は基準を決める際の参考にした。
- [Workflows の64ビルド](consumer/results.ja.md) では、異なる規模の既存プロジェクトを使い、導入前後の測定順を交互にした。再ビルド、変更なし、対象の変更、対象外の変更で、時間の増分は対照の10%と100 ms の大きい方、単一プロセスの最大 RSS の増分は5%と16 MiB の大きい方を基準にした。ばらつきを考慮しても4操作とも範囲内。診断対象を変更した場合の差の中央値は +42.27 ms、+0.59 MiB。54型の診断とアプリの出力も照合した。
- 属性の生成はどちらの規模でも1ファイル、1,022バイト。手書きで同じ属性を定義した対照と利用側 DLL のサイズが一致した。アプリの実行速度は計測していない。

## 未保存の編集

[VS Code での測定](../hosts/vscode/results.ja.md) では、ウォームアップ後の36編集で、編集から診断 API への反映までの95パーセンタイルが1型で96.49 ms、1,000型で113.01 ms だった。目安は2秒以内。画面の描画や初回起動は含まない。[Visual Studio](../hosts/visualstudio/results.ja.md) ではエラー一覧の内容を確認した。表示時間は測定していない。

### 変更が親の型に及ぶ場合

[Roslyn Workspaces の実験](../hosts/editor/Reanalysis.cs) では、1,000型のうち `Peak` のメンバーを変更する。別ファイルの50型が `ImmutableArray<Peak>` を持ち、残り949型は無関係。配列では IMM001 が51件、読み取り専用インターフェイスでは IMM002 が51件、修正後は0件となった。毎回、型名の位置・重大度・原因までの経路と理由を照合した。

対照は同じ属性の生成結果を固定し、解析器を外した。どちらも開いた文書の変更からプロジェクト全体の診断取得までを測定した。各 SDK で2周の準備後、先に測る群を交互に変えて3種類の変更を20周、計60ペア実行した。割り当て量は `GC.GetTotalAllocatedBytes(true)` のプロセス全体の増分で、保持量や RSS は示さない。

| SDK | 指標 | 対照の中央値 | 導入の中央値 | ペア差の中央値 | ペア差の p95 | 暫定上限（差の p95） |
|---|---|---:|---:|---:|---:|---:|
| 10.0.405 | 時間 ms | 181.45 | 217.52 | +40.95 | +121.06 | 250 |
| 11.0.101 | 時間 ms | 412.59 | 496.53 | +58.22 | +117.28 | 250 |
| 10.0.405 | 割り当て MiB | 33.20 | 37.71 | +4.53 | +5.08 | 32 |
| 11.0.101 | 割り当て MiB | 33.39 | 38.06 | +4.63 | +4.98 | 32 |

[各ペアの測定値](reanalysis.csv) の差は、同じ編集の導入値から対照値を引いた。p95 は昇順の57番目。IDE は解析対象や通知のタイミングが異なるため、上表の時間を VS Code の計測値に加算できない。大規模な実案件や複数プロジェクトにまたがる編集の応答性は未確認。

### 再実行

Linux x64 の `products/Immutability` から実行する。`package` は検査対象 nupkg の絶対パス。Alpha の SHA-256 は `e3053cdfd6fdd928181d2295a9531833272049390d23f4b7cd4270eacc0c5b1c`。SDK とパッケージの版は別々に記録する。比較時には同じ環境を使い、基準を超えた場合は順序差と個々の測定値を調べて再計測する。

```sh
set -eu
export DOTNET_PROCESSOR_COUNT=1 UseSharedCompilation=false MSBUILDDISABLENODEREUSE=1
for sdk in 10.0.405 11.0.101
do
  dir="$(mktemp -d)"
  cp experiments/hosts/editor/*.cs experiments/hosts/editor/Editor.csproj "$dir/"
  (cd "$dir" && dotnet new globaljson --sdk-version "$sdk" --roll-forward disable &&
    dotnet run -c Release -- "$package" --measure > output.log)
  python3 -B experiments/hosts/editor/summarize.py < "$dir/output.log"
done
```
