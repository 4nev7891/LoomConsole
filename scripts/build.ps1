param(
    [string]$OutDir = "",
    [string]$ExeName = "LoomC.exe",
    [switch]$SkipTests
)
$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($OutDir)) {
    $OutDir = Join-Path $repoRoot "dist\LoomC"
}
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

$winDir = if ($env:WINDIR) { $env:WINDIR } else { "C:\Windows" }
$cscCandidates = @(
    (Join-Path $winDir "Microsoft.NET\Framework64\v4.0.30319\csc.exe"),
    (Join-Path $winDir "Microsoft.NET\Framework\v4.0.30319\csc.exe")
)
$csc = $cscCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $csc) {
    throw "未找到 .NET Framework 4.x csc.exe 编译器，请确认已安装 .NET Framework 4.8。"
}

$srcMain = Join-Path $repoRoot "src\console\LoomC.cs"
$srcUiKit = Join-Path $repoRoot "src\console\UiKit.cs"
$srcPlugins = @(Get-ChildItem (Join-Path $repoRoot "src\console\plugins\*.cs") | Sort-Object Name | ForEach-Object { $_.FullName })
$srcMcp = @()
$mcpDir = Join-Path $repoRoot "src\console\mcp"
if (Test-Path $mcpDir) {
    $srcMcp = @(Get-ChildItem (Join-Path $mcpDir "*.cs") | Sort-Object Name | ForEach-Object { $_.FullName })
}
$ico = Join-Path $repoRoot "src\console\loomc.ico"
$mark = Join-Path $repoRoot "src\console\loomc_mark.png"
$outExe = Join-Path $OutDir $ExeName

$args = @(
    "/nologo",
    "/optimize+",
    "/codepage:65001",
    "/target:winexe",
    "/platform:x64",
    "/out:$outExe",
    "/r:System.Windows.Forms.dll",
    "/r:System.Drawing.dll",
    "/r:System.Net.Http.dll",
    "/r:System.Web.Extensions.dll",
    "/r:System.IO.Compression.dll",
    "/r:System.Xml.dll",
    "/r:System.Xml.Linq.dll"
)
if (Test-Path $ico) { $args += "/win32icon:$ico" }
if (Test-Path $mark) { $args += "/resource:$mark,LoomC.mark.png" }
$args += $srcMain
$args += $srcUiKit
$args += $srcPlugins
$args += $srcMcp

& $csc @args
if ($LASTEXITCODE -ne 0) { throw "csc.exe 编译失败（退出码 $LASTEXITCODE）" }
if (Test-Path $ico) { Copy-Item $ico (Join-Path $OutDir "loomc.ico") -Force }

$lenKb = [Math]::Round((Get-Item $outExe).Length / 1KB, 1)
Write-Host "Built: $outExe ($lenKb KB)"

if (-not $SkipTests) {
    $csTestScript = Join-Path $PSScriptRoot "test_csharp.ps1"
    if (Test-Path $csTestScript) {
        & $csTestScript
        if ($LASTEXITCODE -ne 0) { throw "C# 单元测试失败（退出码 $LASTEXITCODE）" }
    }
}
