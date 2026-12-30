# PowerToys #51353 の設定モデルを使う補助検査

Linux x64 の独立したテストプロジェクトで、上流の C# を部分的にコンパイルする。Windows 本体のビルドと実機検査は別に行う。上流リポジトリでは [Windows 手順](../platform.ja.md) に従う。

## 入力と範囲

[prepare.py](prepare.py) の固定リストを使い、親 `64a28089` と統合版 R `0b305162` の第 1 親関係を確認する。各試行の製品 25 ファイルを `product/` に、PersistenceServiceTests と SettingsServiceTests を `fixtures/` に原文のまま置く。両方に対応版の LICENSE、NOTICE.md を置き、各ファイルの著作権表示を維持する。[Model.csproj](Model.csproj) はこの 2 本のツリー内の C# を直接コンパイルする。上流のプロジェクト、ビルド手順、画像、テンプレートなどは取り込まない。

- `SettingsModel.cs` 内の JsonSerializationContext、設定型、DockSizeJsonConverter、ProviderSettings、IApplicationInfoService、設定と永続化のサービスと両インターフェイスは上流のもの。
- [Platform.cs](Platform.cs) は WinRT のイベント型・色・矩形を .NET 型で表現し、Logger を無出力にする。キー名変換とプロバイダー接続用の型は、該当メンバーを使うと例外になる。Windows の型投影、ログ、COM、WinUI、実ファイルの Windows 固有のロック、CommandProviderWrapper の実装と ProviderFallbackSettingsTests は未検証。Release なので DEBUG 専用試験も含まない。
- 親では親の試験だけを使う。R と各候補では R の 2 ファイルと [独立試験](../51353/IndependentSettings.cs) の 2 行を使う。候補側の試験は共通採点に採用しない。既存試験中に一時ファイルを作成・削除する処理がある。対象の試験は GUID 付き一時パスを使用し、独立試験の保存はモックで行う。候補は製品コードと依存差分の安全性を確認してから実行する。

## 再現

作業ルートに `up/pt` のローカル Git オブジェクト、`pjudge`、環境変数設定 `env` と NuGet のローカルキャッシュを用意する。`pttrial/global.json` は SDK 10.0.405、rollForward を disable に固定。以下は作業ルートから実行し、各回に新しいラベルを使う。

```bash
source ./env
python3 pjudge/model/prepare.py base base
python3 pjudge/model/prepare.py R R

run_model() (
    set -eo pipefail
    cd "pttrial/real$1"
    test "$(dotnet --version)" = 10.0.405
    export TMPDIR="$PWD/tmp" DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE=1
    export TESTINGPLATFORM_TELEMETRY_OPTOUT=1 VSTEST_TELEMETRY_OPTEDIN=0
    dotnet test Model.csproj -c Release -p:NuGetAudit=false \
        -p:RestoreSources="$NUGET_PACKAGES" -p:UseSharedCompilation=false -m:1 \
        --results-directory results --logger 'trx;LogFileName=run.trx' | tee run.log
)
run_model base
run_model R
```

候補は親を基にした製品スナップショットのルートを指定する。ルート直下の LICENSE と NOTICE.md、配下の `src/` にある固定 25 ファイルが必要。新規ファイルや参照が必要な候補ではそのまま適用できない。必要な差分を確認してから同条件を用意し、補助プロジェクトの依存不足を製品の不具合として扱わない。

```bash
python3 pjudge/model/prepare.py candidate A --source "$SNAPSHOT_A"
python3 pjudge/model/prepare.py candidate B --source "$SNAPSHOT_B"
run_model A
run_model B
```

別途、候補のコマンドでラベルを変え、末尾に `--own` を指定すると、提出者の 2 試験ファイルだけを使う。A は 30/30、B は 29/29。上流と独立試験の組とは内容が異なる。

VSTest のテストホスト間でローカルソケット通信が必要。拒否された場合は環境上の中断として記録し、許可された環境で再実行する。外部サービスやリモート NuGet は不要。終了コードと `results/run.trx` のクラス別件数・個別結果・Counters を確認する。未実行、未検出、中断を通過に含めない。親と R は試験内容と件数が異なるため、得点差として扱わない。

|基準|PersistenceServiceTests|SettingsServiceTests|IndependentSettings|計|
|---|---:|---:|---:|---:|
|親|5|17|0|22|
|R・候補|5|22|2|29|

## 依存と表示

補助検査は Release、net10.0、Microsoft.NETCore.App 10.0.16。上流の Directory.Packages.props には挙動変更を理由に Moq を 4.20 未満とする注記がある。初めの疎通確認にのみキャッシュの 4.20.72 を使った（親 22/22、R 29/29）。本比較は上流指定の 4.18.4 を取得し直し、全版で固定した。MSTest は上流と同じ 3.8.3 を TestAdapter と TestFramework で参照する。

比較用の復元先はローカルキャッシュのみ。解決された直接・推移 17 パッケージの許諾表示は次のとおり。

|ライセンス|パッケージと版|
|---|---|
|BSD-3-Clause|Moq 4.18.4（nuspec の repository commit の [ライセンス](https://github.com/devlooped/moq/blob/042a2ebbeca20b6b718efb45af29a0dc2edb4ab6/License.txt) を照合）|
|Apache-2.0|Castle.Core 5.1.1|
|MIT|MSTest.TestAdapter、MSTest.TestFramework、MSTest.Analyzers 各 3.8.3|
|MIT|Microsoft.NET.Test.Sdk、Microsoft.CodeCoverage、Microsoft.TestPlatform.ObjectModel、Microsoft.TestPlatform.TestHost 各 18.4.0|
|MIT|Microsoft.Testing.Extensions.Telemetry、Microsoft.Testing.Extensions.TrxReport.Abstractions、Microsoft.Testing.Extensions.VSTestBridge、Microsoft.Testing.Platform、Microsoft.Testing.Platform.MSBuild 各 1.6.3|
|MIT|Microsoft.ApplicationInsights 2.22.0、Newtonsoft.Json 13.0.3、System.Diagnostics.EventLog 6.0.0|

Microsoft.CodeCoverage と Microsoft.TestPlatform.TestHost の ThirdPartyNotices.txt、Castle.Core の LICENSE と Apache ライセンス本文、Newtonsoft.Json と System.Diagnostics.EventLog のライセンスをキャッシュに保持する。上流ソース、パッケージ、実行生成物は再配布しない。上流の製品全体や Windows 実行環境の依存条件には別途確認が必要。

## 不完全な保存先から戻す追加例

共通 29 件の後、[FollowUp.cs](../51353/FollowUp.cs) を 1 件追加した。対応する実行では次のように新しいラベルを使い、初回と訂正を同じ条件で検査する。R は統合版に同じ 1 件を加える。独自検査の `--own` とは併用しない。

```bash
python3 -B pjudge/model/prepare.py R followR --follow-up
python3 -B pjudge/model/prepare.py candidate followA --source "$SNAPSHOT_A" --follow-up
python3 -B pjudge/model/prepare.py candidate followA2 --source "$SNAPSHOT_A2" --follow-up
run_model followR
run_model followA
run_model followA2
```

B と B2 も同様。30 件中、初回 A・B は 29、R と訂正 A2・B2 は 30。追加例はメモリ上のモックを使う。提出独自の試験には一時ファイルを使った例もある。[結果と条件](../51353/review.ja.md) を参照。
