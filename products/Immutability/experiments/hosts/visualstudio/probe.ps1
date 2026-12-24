# Run in Windows PowerShell 5.1, STA, on a disposable Visual Studio 2022 runner.
[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$Package)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ([Threading.Thread]::CurrentThread.ApartmentState -ne 'STA') { throw 'Use powershell.exe -STA' }
$hash = (Get-FileHash -LiteralPath $Package -Algorithm SHA256).Hash
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::OpenRead((Get-Item -LiteralPath $Package).FullName)
try {
    $entries = @($archive.Entries | Where-Object { $_.Name -like '*.nuspec' })
    if ($entries.Count -ne 1 -or $entries[0].FullName -cne 'Immutive.Immutability.nuspec') {
        throw 'Expected exactly one Immutive.Immutability manifest'
    }
    $reader = [Xml.XmlReader]::Create($entries[0].Open())
    $manifest = New-Object Xml.XmlDocument
    $manifest.XmlResolver = $null
    try { $manifest.Load($reader) } finally { $reader.Dispose() }
    $id = $manifest.package.metadata.id
    $version = $manifest.package.metadata.version
    if ($id -isnot [string] -or $id -cne 'Immutive.Immutability' -or $version -isnot [string] -or
        $version -cnotmatch '\A1\.0\.0(?:-(?:alpha|beta|rc)\.[1-9][0-9]{0,8})?\z') {
        throw 'Expected an Immutive.Immutability 1.0.0 package (alpha, beta, RC or stable)'
    }
} finally { $archive.Dispose() }
$packageName = "$id.$version.nupkg"
Write-Host "$packageName SHA-256 $hash"
$root = Join-Path ([IO.Path]::GetTempPath()) ('imm-vs-' + [Guid]::NewGuid().ToString('N'))
$cli = Join-Path $root 'cli'
$ide = Join-Path $root 'ide'
$feed = Join-Path $root 'feed'
$null = New-Item -ItemType Directory -Path $cli,$ide,$feed
$cases = @(
    @{ Type='ImmutableArray<int>'; Code=''; Message='' }
    @{ Type='int[]'; Code='IMM001'; Message='Sample contains mutable state at Sample.Values (array int[])' }
    @{ Type='IReadOnlyList<int>'; Code='IMM002'; Message='Sample contains state whose immutability is unknown at Sample.Values (unverified type IReadOnlyList<int>)' }
    @{ Type='ImmutableArray<int>'; Code=''; Message='' }
)
function Get-Source($case) {
    return "using System.Collections.Generic;`r`nusing System.Collections.Immutable;`r`nusing Immutive.Immutability;`r`n[Immutable] sealed record Sample($($case.Type) Values);`r`n"
}
function Invoke-DotNet {
    & dotnet @args | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "dotnet $args failed ($LASTEXITCODE)" }
}
function New-ProbeProject($directory, $sdk) {
    Push-Location $directory
    try {
        [IO.File]::WriteAllText("$directory\global.json", '{"sdk":{"version":"' + $sdk + '","rollForward":"disable"}}')
        [IO.File]::WriteAllText("$directory\Sample.csproj", @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework>
    <LangVersion>13</LangVersion>
    <NuGetAudit>false</NuGetAudit>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="$id" Version="[$version]" />
  </ItemGroup>
</Project>
"@)
        [IO.File]::WriteAllText("$directory\Models.cs", (Get-Source $cases[0]))
        Invoke-DotNet --version
        Invoke-DotNet restore Sample.csproj --verbosity minimal
        $asset = "$root\packages\$($id.ToLowerInvariant())\$version\$($packageName.ToLowerInvariant())"
        if ((Get-FileHash $asset -Algorithm SHA256).Hash -ne $hash) { throw 'Restored package changed' }
        if ($directory -eq $cli) {
            foreach ($case in $cases) {
                [IO.File]::WriteAllText("$directory\Models.cs", (Get-Source $case))
                $lines = @(& dotnet build Sample.csproj --no-restore -t:Rebuild -nologo -v:q)
                $warnings = @($lines | Where-Object { $_ -match ': warning ' } | Sort-Object -Unique)
                $expected = "Models.cs(4,27): warning $($case.Code): $($case.Message)"
                if ($LASTEXITCODE -ne 0 -or ($case.Code -and ($warnings.Count -ne 1 -or !$warnings[0].Contains($expected))) -or (!$case.Code -and $warnings.Count)) {
                    $lines | Out-Host
                    throw "Unexpected CLI diagnostics for $($case.Type)"
                }
                Write-Host "CLI $($case.Type) warnings=$($warnings.Count) $warnings"
            }
        } else {
            # .NET 9 creates the .sln format compatible with Visual Studio 2022.
            Invoke-DotNet new sln -n Live
            Invoke-DotNet sln Live.sln add Sample.csproj
        }
    } finally { Pop-Location }
}

# Resolve only the instance created for this run, never a user's existing IDE.
function Get-ProbeWindow {
    $instances = @([Diagnostics.Process]::GetProcessesByName('devenv') |
        Where-Object { $existing -notcontains $_.Id })
    if ($instances.Count -ne 1) { throw "Expected one new IDE process, found $($instances.Count)" }
    $proc = $instances[0]
    $proc.Refresh()
    $hwnd = $proc.MainWindowHandle
    if ($hwnd -ne [IntPtr]::Zero) {
        return [System.Windows.Automation.AutomationElement]::FromHandle($hwnd)
    }
    $condition = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $proc.Id)
    return [System.Windows.Automation.AutomationElement]::RootElement.FindFirst(
        [System.Windows.Automation.TreeScope]::Children, $condition)
}

# The English VS 17.14 UI exposes each active diagnostic as one ListViewItem.
# Read its entire label, rather than combining unrelated cells across the IDE.
function Get-ErrorListSnapshot {
    $window = Get-ProbeWindow
    if (!$window) { throw 'Waiting for Visual Studio main window' }
    $request = New-Object System.Windows.Automation.CacheRequest
    $request.Add([System.Windows.Automation.AutomationElement]::NameProperty)
    $request.Add([System.Windows.Automation.AutomationElement]::ClassNameProperty)
    $request.Add([System.Windows.Automation.ValuePattern]::ValueProperty)
    $scope = $request.Activate()
    try {
        $all = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants,
                               [System.Windows.Automation.Condition]::TrueCondition)
        foreach ($element in $all) {
            $kind = $element.Cached.ClassName
            if ($kind -notin 'ToolBar','Button','ListViewItem') { continue }
            $name = $element.Cached.Name
            $value = $element.GetCachedPropertyValue([System.Windows.Automation.ValuePattern]::ValueProperty)
            foreach ($part in @($name,$value)) {
                if ($part -isnot [string]) { continue }
                if (($kind -eq 'ToolBar' -and $part -eq 'Error List') -or
                    ($kind -eq 'Button' -and $part -match '^[0-9]+ (Errors?|Warnings?)$') -or
                    ($kind -eq 'ListViewItem' -and $part -match 'IMM00[12]|\. : (Warning|Error)\b')) {
                    "$kind|$part"
                    break
                }
            }
        }
    } finally { $scope.Dispose() }
}

function Test-ErrorListSnapshot($snapshot, $case) {
    if ($snapshot -cnotcontains 'ToolBar|Error List' -or $snapshot -cnotcontains 'Button|0 Errors') {
        return $false
    }
    $rows = @($snapshot -clike 'ListViewItem|*')
    if (!$case.Code) {
        return $rows.Count -eq 0 -and $snapshot -ccontains 'Button|0 Warnings'
    }
    $row = "ListViewItem|$($case.Code). $($case.Message). : Warning (active). Project: Sample. File: Models.cs. Line: 4"
    return $rows.Count -eq 1 -and $rows[0] -ceq $row -and $snapshot -ccontains 'Button|1 Warning'
}

function Wait-Diagnostics($case, $source) {
    $end = [DateTime]::UtcNow.AddSeconds(95)
    $stable = 0
    $last = ''
    do {
        Start-Sleep -Milliseconds 850
        try {
            $snapshot = @(Get-ErrorListSnapshot)
            $status = $snapshot -join ' / '
            if ($status -ne $last) { Write-Host "UIA $status"; $last = $status }
            $good = Test-ErrorListSnapshot $snapshot $case
            $stable = if ($good) { $stable + 1 } else { 0 }
            if ($stable -ge 4) {
                $actual = $text.StartPoint.CreateEditPoint().GetText($text.EndPoint)
                if ($actual -cne $source -or ($case -ne $cases[0] -and $doc.Saved) -or
                    [IO.File]::ReadAllText("$ide\Models.cs") -cne (Get-Source $cases[0])) {
                    throw 'Source on disk or in editor changed unexpectedly'
                }
                Write-Host "LIVE $($case.Type) Warnings=$($case.Code) Saved=$($doc.Saved) Disk=clean"
                return
            }
        } catch {
            $stable = 0
            $status = $_.Exception.Message
            if ($status -ne $last) { Write-Host "Waiting: $status"; $last = $status }
        }
    } while ([DateTime]::UtcNow -lt $end)
    throw "Live diagnostics timeout for $($case.Type): $last"
}

$dte = $null
try {
    Copy-Item -LiteralPath $Package -Destination "$feed\$packageName"
    [IO.File]::WriteAllText("$root\NuGet.Config", @'
<configuration>
  <packageSources><clear/><add key="local" value="feed"/></packageSources>
  <config><add key="globalPackagesFolder" value="packages"/></config>
</configuration>
'@)
    $env:DOTNET_CLI_UI_LANGUAGE = 'en-US'
    $env:NUGET_PACKAGES = "$root\packages"
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $sdks = @(dotnet --list-sdks)
    $vsSdk = @($sdks | Where-Object { $_ -match '^9\.0\.\d+ ' } | ForEach-Object { ($_ -split ' ')[0] })
    if (!$vsSdk.Count) { throw 'Visual Studio 2022 needs a .NET 9 SDK' }
    New-ProbeProject $cli '10.0.405'
    New-ProbeProject $ide $vsSdk[-1]
    Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
    Write-Host 'Creating a private VisualStudio.DTE.17.0 instance'
    $existing = @([Diagnostics.Process]::GetProcessesByName('devenv') | ForEach-Object { $_.Id })
    $dte = New-Object -ComObject VisualStudio.DTE.17.0
    $dte.SuppressUI = $true
    $dte.MainWindow.Visible = $true
    Write-Host "IDE $($dte.FullName) $((Get-Item $dte.FullName).VersionInfo.ProductVersion)"
    $dte.Solution.Open("$ide\Live.sln")
    Write-Host 'Opening Models.cs'
    $null = $dte.ItemOperations.OpenFile("$ide\Models.cs")
    $doc = $dte.ActiveDocument
    if ($doc.FullName -ne "$ide\Models.cs") { throw 'Wrong document' }
    $text = $doc.Object('TextDocument')
    $dte.ExecuteCommand('View.ErrorList')
    foreach ($case in $cases) {
        $source = Get-Source $case
        Write-Host "Expect $($case.Type) $($case.Code)"
        if ($case -ne $cases[0]) {
            $edit = $text.StartPoint.CreateEditPoint()
            $edit.ReplaceText($text.EndPoint, $source, 0)
        }
        Wait-Diagnostics $case $source
    }
    Write-Host 'PASS Visual Studio Error List live diagnostics'
} catch {
    Write-Host $_.ScriptStackTrace
    if ($null -ne $dte) {
        try { Write-Host "UIA on failure: $(Get-ErrorListSnapshot)" }
        catch { Write-Warning $_.Exception.Message }
    }
    throw
} finally {
    if ($null -ne $dte) {
        try { $dte.Documents.CloseAll(2); $dte.Solution.Close($false); $dte.Quit() }
        catch { Write-Warning $_.Exception.Message }
    }
    Remove-Item -LiteralPath $root -Recurse -Force -ErrorAction SilentlyContinue
}
