$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$winDir = if ($env:WINDIR) { $env:WINDIR } else { "C:\Windows" }
$cscCandidates = @(
    (Join-Path $winDir "Microsoft.NET\Framework64\v4.0.30319\csc.exe"),
    (Join-Path $winDir "Microsoft.NET\Framework\v4.0.30319\csc.exe")
)
$csc = $cscCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $csc) {
    throw "未找到 .NET Framework 4.x csc.exe 编译器。"
}

$testSrc = Join-Path $repoRoot "tests\LoomC.Tests.cs"
if (-not (Test-Path $testSrc)) {
    Write-Host "No tests\LoomC.Tests.cs found; skipping C# tests."
    exit 0
}

$mcpSrcs = @(Get-ChildItem (Join-Path $repoRoot "src\console\mcp\*.cs") | Sort-Object Name | ForEach-Object { $_.FullName })
$agentLoopHelperSrc = Join-Path $repoRoot "src\console\plugins\AgentLoopHelper.cs"
if (Test-Path $agentLoopHelperSrc) { $mcpSrcs += $agentLoopHelperSrc }
$mdParserSrc = Join-Path $repoRoot "src\console\plugins\MarkdownParser.cs"
if (Test-Path $mdParserSrc) { $mcpSrcs += $mdParserSrc }
$webSearchSrc = Join-Path $repoRoot "src\console\plugins\WebSearchEngine.cs"
if (Test-Path $webSearchSrc) { $mcpSrcs += $webSearchSrc }
$checkpointSrc = Join-Path $repoRoot "src\console\plugins\FileCheckpointStore.cs"
if (Test-Path $checkpointSrc) { $mcpSrcs += $checkpointSrc }
$tmpExe = Join-Path $env:TEMP ("LoomC_Tests_" + [Guid]::NewGuid().ToString("N").Substring(0, 8) + ".exe")

try {
    $args = @(
        "/nologo",
        "/optimize+",
        "/codepage:65001",
        "/target:exe",
        "/platform:x64",
        "/out:$tmpExe",
        "/r:System.Net.Http.dll",
        "/r:System.Web.Extensions.dll"
    )
    $args += $mcpSrcs
    $args += $testSrc

    & $csc @args
    if ($LASTEXITCODE -ne 0) {
        throw "LoomC.Tests.cs 编译失败（退出码 $LASTEXITCODE）"
    }

    & $tmpExe
    if ($LASTEXITCODE -ne 0) {
        throw "LoomC.Tests.cs 测试失败（退出码 $LASTEXITCODE）"
    }
}
finally {
    if (Test-Path $tmpExe) { Remove-Item $tmpExe -Force -ErrorAction SilentlyContinue }
}
