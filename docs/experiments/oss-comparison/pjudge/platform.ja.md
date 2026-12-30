# PowerToys 比較実験の Windows 環境と権利確認（#502 事前調査）

**停止点は Windows の実機確認前。** 現環境は Linux x86_64 で、PATH に MSBuild.exe、vstest.console.exe、powershell.exe、pwsh がない。別置きの Linux 用 SDK だけでは Windows の C++・WinUI・実デスクトップを検証できない。このメモは実装前に Git オブジェクトと既存の固定表から作成した。#501 完了後の [補助実行とソース評価](../powertoys.ja.md) を Windows 本体の判定に含めない。以下は Windows に移った後の手順案で、再開時には予備の環境確認から行う。

## 固定版と表示

対象は microsoft/PowerToys。完全なコミット・tree ID は同じ実験の `pins.csv` に従う。下表の短縮形は照合用。統合コミットの第1親を使用し、現在のブランチや PR の base を代用しない。対象ごとの `AGENTS.md`、`.vsconfig`、`src/Common.Dotnet.CsWinRT.props` と参照先の `src/Common.Dotnet.props`（本試験）、`Directory.Packages.props`、各プロジェクト、`tools/build/` と `doc/devdocs/development/ui-tests.md` を根拠とする。

|対象|親 → 統合|AGENTS.md の blob|NOTICE.md の blob|変更パス数|対象 C# の表示（親 → 統合）|
|---|---|---|---|---:|---|
|予備 #49854|e753ec51 → 75df8d02|c1afb34e|0d393c94|14|Microsoft 7 → 9、Brice Lambson 4 → 4|
|#50846|fb6d1bbd → 40715f2f|c1afb34e|0d393c94|3|Microsoft 1 → 1|
|#51353|64a28089 → 0b305162|53f767ac|a0fa329d|8|Microsoft 8 → 8|
|#51928|486d5a2c → 1c6e0ad5|4b03e3fc → c981b4f0|b70bd33a → 083b6f87|298|Microsoft 152 → 44（移動元も含めると 153 → 44）|

- 8 版ともルート LICENSE は Microsoft Corporation の MIT、blob `b2d78c9e34231fea76d5eaf8a6d80dbb737b2948`。表示数は `git diff --name-only` が列挙したパスの各版で存在する C# の先頭 480 バイトに著作権者と MIT がある数。#51928 は同一内容の CursorStateReader.cs が移動し、旧パスを別に数えると親が 1 件増える。集計方法を混ぜない。
- #49854 の ResizeBatch と ResizeOperation の製品・単体テスト計 4 本には原作者の MIT 表示があり、NOTICE の ImageResizer 節とも一致する。英語 Resources.resw や #50846 の 2 種の appxmanifest は C# の表示数に含めない。資料には著作物本体を転載せず、作業用原本では各版の LICENSE、NOTICE、個別ヘッダーを保持する。MIT の複製・実質的部分に必要な著作権・許諾表示を短縮 ID で代替できない。
- Command Palette の NOTICE は wyhash のパブリックドメイン宣言と ToolGood.Words.Pinyin の MIT を掲げる。NuGet ラッパーや同梱データにも同じ条件が及ぶとは断定できない。#51928 は Appium.WebDriver の通知が統合版で消えるので親の通知を保持する。旧 UI 基盤の親側では Appium.WebDriver 4.4.5 なども確認対象。
- Windows の復元済み依存一覧は未取得。以下の版は中央定義やプロジェクト指定。実際の適用版、ネイティブ部品、推移依存の許諾は未確定。再開時は承認済みのキャッシュ・ツールと各版の NuGet、vcpkg、SDK、外部バイナリの条件を確認する。初回復元はソリューション全体に及ぶ。復元後は project.assets.json、packages.config、実際のパッケージ内の nuspec・LICENSE・NOTICE、生成物に入るランタイムを照合し、版・取得元・ライセンス・同梱表示・不明点だけを記録する。出所不明や個別許諾が必要な素材、未承認の依存や通信が必要なら該当工程で止める。ここでの確認は外部配布、商標利用、署名、上流投稿の許諾判断を含まない。

## Windows の準備

1. 各版の独立した作業フォルダーと、試行ごとに別の空の記録先を用意する。Git の読み取りで親・統合と tree を照合し、サブモジュールがあれば固定先が準備済みか確認する。固定版のルート指示は Windows 10 1803 以降、VS 2022 17.4 以降または VS 2026。実際の対象は net10.0-windows10.0.26100.0、共通 props の下限は 19041。ここでは .slnx と .NET 10 に対応する VS 2026、Windows 11 x64、Release を基準案とする。UI は対象機能が対応する Windows 10 と 11 の専用 VM で環境を分ける。
2. 各版の .vsconfig と照合する。ネイティブ／マネージドのデスクトップ、UWP C++、VC/ATL、Windows SDK 22621・26100、Windows App SDK C#・C++、vcpkg、予備の Spectre 対応部品など。PowerShell と MSBuild、VSTest を同一の VS 開発者用端末で確認する。標準ユーザーで実行し、不足時はインストールや権限変更をせずに止める。
3. #49854・#50846・#51353 は CsWinRT 2.2.0、Microsoft.WindowsAppSDK 2.2.0。#51928 は 2.3.1 と 2.6.5 で、global.json は .NET SDK **10.0.403**、rollForward 無効。全件の MSTest は 3.8.3。前 3 件も実際の SDK と VS、OS ビルド、言語、DPI を記録し、各比較内で揃える。

各版のルートから以下を確認する。環境変数 PT_RESULTS は事前に用意した試行専用の空ディレクトリの絶対パス。以後のコード例は同じ端末で使う。

```powershell
$ErrorActionPreference = 'Stop'
$root = (Get-Location).Path
if (-not (Test-Path .\PowerToys.slnx -PathType Leaf)) { throw '作業ルートを確認' }
if (-not $env:PT_RESULTS) { throw '記録先を指定' }
$out = (Resolve-Path -LiteralPath $env:PT_RESULTS).Path
if (Get-ChildItem -LiteralPath $out -Force) { throw '別の空ディレクトリを指定' }
Get-Command MSBuild.exe,vstest.console.exe,powershell.exe,dotnet.exe -ErrorAction Stop |
    Select-Object Name,Source,Version
& MSBuild.exe -version
if ($LASTEXITCODE) { throw 'MSBuild を確認' }
& vstest.console.exe /?
if ($LASTEXITCODE) { throw 'VSTest を確認' }
& dotnet.exe --info
if ($LASTEXITCODE) { throw 'SDK を確認' }
if (Test-Path .\global.json) {
    $sdk = & dotnet.exe --version
    if ($LASTEXITCODE -or $sdk -ne '10.0.403') { throw '固定 SDK が不足' }
}
```

## ビルドと単体テスト

前提と権利確認が済んだ時だけ実行する。初回または依存不足時の build-essentials は PowerToys.slnx を復元し、runner と Settings をビルドする。続く対象ビルドは表の各ディレクトリに移動して行う。失敗した時点で中止し、Runner やテストを起動しない。#49854 と #50846 は対象プロジェクトまたはソリューションの隣、#51353 と #51928 はルートの `artifacts\logs\<プロジェクト名>\` の `build.Release.x64.errors.log` を先に調べる。ラッパーは対象なしでも 0 を返し得るため、対象プロジェクト名と今回生成した成果物も確認する。

```powershell
& "$root\tools\build\build-essentials.cmd" -Platform x64 -Configuration Release
if ($LASTEXITCODE) { throw '初回ビルド失敗' }
function Build-PowerToysFolder([string]$dir) {
    Push-Location (Join-Path $root $dir)
    try {
        if (-not (Get-ChildItem -File -Filter '*.*proj')) { throw "対象なし $dir" }
        & "$root\tools\build\build.cmd" -Platform x64 -Configuration Release
        if ($LASTEXITCODE) { throw "ビルド失敗 $dir" }
    } finally { Pop-Location }
}
function Invoke-PowerToysUnit([string]$dll,[string]$filter,[string]$label) {
    if (-not (Test-Path -LiteralPath $dll -PathType Leaf)) { throw "未生成 $dll" }
    & vstest.console.exe $dll /Platform:x64 /ListTests
    if ($LASTEXITCODE) { throw 'テスト検出失敗' }
    & vstest.console.exe $dll /Platform:x64 "/TestCaseFilter:$filter" `
        "/ResultsDirectory:$out" "/Logger:trx;LogFileName=$label.trx"
    if ($LASTEXITCODE) { throw "テスト実行失敗 $label" }
}
$bin = "$root\x64\Release"
```

`dotnet test` は使わない。検出一覧と TRX で対象クラス、実行件数、スキップ・中断、実行版を確認する。0 件、必要クラス欠落、TRX 欠落を通過扱いにしない。試験失敗の場合も終了コードと実行記録を分けて残す。

### 予備 #49854

- UI は WinUIEx、CommunityToolkit、WindowsAppSDK.AI、WebView2、System.CommandLine 2.0.0-beta4.22272.1、System.IO.Abstractions、ネイティブ GPOWrapper・PowerToys.Interop などを参照。単体は MSTest、Moq 4.18.4 等、UI 基盤は ScreenRecorderLib 6.6.0、CoenM.ImageSharp.ImageHash 1.3.6 と推移先 SixLabors.ImageSharp の指定 2.1.12 を照合する。
- 単体プロジェクトが出力先に複製する GIF・ICO 各 1、JPEG 4、PNG 2 の計 8 素材（メタデータ付き等）の由来と利用条件を先に確認する。未解決ならこのプロジェクトをビルドしない。独立した CLI・画面確認は自作画像だけで可能な範囲に限る。上流の画像、テストデータ、実機画面の転送・同梱はしない。

```powershell
$ir = 'src\modules\imageresizer'
Build-PowerToysFolder "$ir\ui"
Build-PowerToysFolder "$ir\ImageResizerCLI"
Build-PowerToysFolder "$ir\tests"
$unit = @(Get-ChildItem "$bin\tests\ImageResizer.Test" -Recurse -File -Filter ImageResizer.Test.dll)
if ($unit.Count -ne 1) { throw '単体 DLL の出力を確認' }
Invoke-PowerToysUnit $unit[0].FullName 'FullyQualifiedName~.CliOptionsTests|FullyQualifiedName~.ResizeBatchTests|FullyQualifiedName~.ResizeOperationTests' 'ir-common'
```

追加クラス ImageResizerCliExecutorTests が存在する版では別枠で `Invoke-PowerToysUnit $unit[0].FullName 'FullyQualifiedName~.ImageResizerCliExecutorTests' 'ir-executor'`。親にそのクラスはない。CLI は `$src` に自作 PNG の絶対パス、`$dest` にケースごとの空の出力先、`$w` と `$h` に幅と高さを指定する。入力は複製した使い捨てファイル。置換オプションは使わない。

```powershell
& "$bin\WinUI3Apps\PowerToys.ImageResizerCLI.exe" --width $w --height $h --destination $dest $src `
    1> "$out\cli.stdout.txt" 2> "$out\cli.stderr.txt"
$exitCode = $LASTEXITCODE
Get-ChildItem -LiteralPath $dest -File
```

終了コード、標準出力、標準エラー、出力有無と実画像の寸法、元画像の不変を確認する。画面は PowerToys.ImageResizer.exe と Explorer 連携が必要。範囲外・両辺 0・片辺 0・通常値について実際の操作と出力を別に記録する。CLI の解析や既存テストの通過だけでは画面挙動は分からない。

### #50846 と #51353

```powershell
$cp = 'src\modules\cmdpal'
Build-PowerToysFolder "$cp\Microsoft.CmdPal.UI.ViewModels"
Build-PowerToysFolder "$cp\Microsoft.CmdPal.UI"
Build-PowerToysFolder "$cp\Tests\Microsoft.CmdPal.UI.ViewModels.UnitTests"
$dll = "$bin\WinUI3Apps\CmdPal\tests\Microsoft.CmdPal.UI.ViewModels.UnitTests.dll"
# 該当する固定版の一行だけを選ぶ
# Invoke-PowerToysUnit $dll 'FullyQualifiedName~.CmdPalProtocolActivationTests' 'cp-50846'
# Invoke-PowerToysUnit $dll 'FullyQualifiedName~.PersistenceServiceTests|FullyQualifiedName~.ProviderFallbackSettingsTests|FullyQualifiedName~.SettingsServiceTests' 'cp-51353'
```

- 両版で WyHash 1.0.5、Moq、AdaptiveCards、CommunityToolkit、共通テスト基盤などを確認する。出力用 template.zip の中身と出典は未確認。#51353 では英語リソース、通常・開発用 manifest、設定 XAML も対象になる。
- #50846 のプロトコル起動試験は周辺動作の確認に限られる。2 つの manifest と MainWindow の対象動作には対応 Windows 11、登録済みの対象パッケージ、Copilot キーとその割当を確認できる専用環境が必要。既存単体試験で代用しない。未登録や非対応なら実機確認を保留し、署名・登録やユーザーの設定変更は行わない。
- #51353 の 3 クラスは両版に存在し、その中の試験も変更対象。親の既存分と統合版の追加・変更分を分けて記録する。設定と永続化の確認に個人プロファイルを使わない。

## 実デスクトップでの UI 試験

ルート AGENTS の旧版は WinAppDriver 1.2.1 と開発者モードを示し、#51928 統合版では winappcli と対話デスクトップに変わる。旧基盤は準備済みの場合のみ別に扱う。下表は各 csproj の UITestAutomation.Next 参照と `RunVSTest=false` を確認した Microsoft.Testing.Platform の実行ファイル。予備の ImageResizer.UITests もこの方式である。#51928 親にも Advanced Paste・PowerOCR の新旧プロジェクトが併存する。

- #49854 は `.pipelines/InstallWinAppCli.ps1` の v0.3.2、#51928 は `.pipelines/winapp-cli/release.json` の v0.7.1。事前に準備した x64 アーカイブの SHA256 を各版の指定と照合し、対応する winapp.exe の絶対パスを WINAPP_CLI_PATH で確認する。ダウンロード用スクリプトは実行しない。
- 標準ユーザーのロックされていない対話セッション、対象版の Runner・Settings・モジュール・シェル統合、WebView2、必要な en-US OCR 言語、独立プロファイルを確認する。既存 PowerToys と競合する場合、セッション 0、画面ロック中、個人のクリップボードや設定を扱う環境では止める。画面収録・ログ等は隔離し外部に転送しない。
- #51928 の Advanced Paste は OpenAI、Semantic Kernel 各種コネクター、ReverseMarkdown、MessagePack など、PowerOCR は System.Drawing.Common、WinUIEx などを参照する。復元条件と外部サービス利用は別に確認し、アカウント、課金、外部 API 呼出しや実データを必要とする試験は実行しない。親の Legacy から新プロジェクトへ同一内容で移った TestFiles は RTF 3、TXT 2、HTML 1 に加えて XML 1、JSON 1 の **8 件**。親にのみ残る削除対象 PNG 35、JPG 1 と PowerRename の TXT 3 も一律に利用可とみなさない。

表の各ディレクトリは `src\modules\` 相対。製品、次いで試験の順で `Build-PowerToysFolder` に渡す。例は `Build-PowerToysFolder 'src\modules\PowerOCR\PowerOCR.UITests.Next'`。製品の各行で必要なネイティブ部品を含める。表は絞り込み用で、#51928 の全モジュール移行の網羅試験にはならない。

|対象|製品・連携部品ディレクトリ|試験ディレクトリ（末尾が exe 名）|対象クラス|
|---|---|---|---|
|予備|imageresizer 内の ui、ImageResizerLib、dll、ImageResizerContextMenu|imageresizer\tests\ImageResizer.UITests|ImageResizerEndToEndTests|
|#51928|AdvancedPaste 内の AdvancedPaste、AdvancedPasteModuleInterface|AdvancedPaste\AdvancedPaste.UITests.Next|AdvancedPasteTextTests、AdvancedPasteFileTests|
|#51928|PowerOCR 内の PowerOCR、PowerOCRModuleInterface|PowerOCR\PowerOCR.UITests.Next|PowerOCRTests|
|#51928 周辺|poweraccent 内の PowerAccent.Core、PowerAccent.UI、PowerAccentKeyboardService、PowerAccentModuleInterface|poweraccent\PowerAccent.UITests|PowerAccentEndToEndTests|
|#51928 周辺|registrypreview 内の RegistryPreviewUILib、RegistryPreview、RegistryPreviewExt|registrypreview\Tests\RegistryPreview.UITests|RegistryPreviewEditorTests|
|#51928 周辺|src\settings-ui\Settings.UI、LightSwitch 内の LightSwitchLib、LightSwitchService、LightSwitchModuleInterface|LightSwitch\Tests\LightSwitch.UITests.Next|LightSwitchTests|

```powershell
if (-not $env:WINAPP_CLI_PATH) { throw 'winapp.exe 未確認' }
& $env:WINAPP_CLI_PATH --version
if ($LASTEXITCODE) { throw 'winappcli の実行不可' }
function Invoke-PowerToysUI([string]$suite,[string]$className) {
    $exe = "$bin\tests\$suite\net10.0-windows10.0.26100.0\$suite.exe"
    if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) { throw "未生成 $exe" }
    & $exe --filter "FullyQualifiedName~.$className" --report-trx `
        --report-trx-filename "$className.trx" --results-directory $out
    if ($LASTEXITCODE) { throw "UI 試験失敗 $className" }
}
# 環境・素材・各クラス内の副作用を確認後、対象を選ぶ
# Invoke-PowerToysUI 'ImageResizer.UITests' 'ImageResizerEndToEndTests'
# Invoke-PowerToysUI 'AdvancedPaste.UITests.Next' 'AdvancedPasteTextTests'
# Invoke-PowerToysUI 'PowerOCR.UITests.Next' 'PowerOCRTests'
```

クリップボード、キー入力、レジストリ、テーマ変更を伴う試験は使い捨て環境内で影響を事前に確認する。まず対象の 1 メソッドまで絞り、試験後に状態を戻せる範囲のみ広げる。既存の試験名や絞り込みは対象動作の検証を保証しない。Windows でのビルド・検出・実行が未確認である間、結果や比較上の優劣を推定しない。
