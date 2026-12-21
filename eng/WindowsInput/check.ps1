param([Parameter(Mandatory)][string]$DesktopDir)
$ErrorActionPreference = 'Stop'
$path = (Resolve-Path $DesktopDir).Path
dotnet build $PSScriptRoot -c Release "-p:DesktopDir=$path" -warnaserror
if ($LASTEXITCODE) { throw "Windows input check build failed" }
# Start fresh processes so neither framework can reuse cached system settings.
# 各検査で新しいプロセスを使い、システム設定のキャッシュを引き継がない。
$failed = @()
foreach ($case in 'touch', 'invoke', 'contrast') {
    & "$PSScriptRoot/bin/Release/net10.0-windows/WindowsInput.exe" $case
    if ($LASTEXITCODE) { $failed += $case }
}
if ($failed) { throw "Windows input failed ($failed)" }
