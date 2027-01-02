param(
    [string]$Version = "1.0.0",
    [string]$OutExe = ""
)
$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$distRoot = Join-Path $repoRoot "dist"
if ([string]::IsNullOrWhiteSpace($OutExe)) {
    $OutExe = Join-Path $distRoot "LoomCSetup-v$Version-win64.exe"
}

$winDir = if ($env:WINDIR) { $env:WINDIR } else { "C:\Windows" }
$cscCandidates = @(
    (Join-Path $winDir "Microsoft.NET\Framework64\v4.0.30319\csc.exe"),
    (Join-Path $winDir "Microsoft.NET\Framework\v4.0.30319\csc.exe")
)
$csc = $cscCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $csc) { throw "未找到 .NET Framework 4.x csc.exe 编译器。" }

$stage = Join-Path $env:TEMP ("LoomCSetup_Payload_" + [Guid]::NewGuid().ToString("N").Substring(0, 8))
$payloadZip = Join-Path $env:TEMP ("LoomC_payload_" + [Guid]::NewGuid().ToString("N").Substring(0, 8) + ".zip")
try {
    New-Item -ItemType Directory -Force -Path (Join-Path $stage "worker") | Out-Null
    New-Item -ItemType Directory -Force -Path (Join-Path $stage "docs") | Out-Null

    & (Join-Path $PSScriptRoot "build.ps1") -OutDir $stage -ExeName "LoomC.exe" -SkipTests
    Get-ChildItem (Join-Path $repoRoot "src\worker\*.py") | ForEach-Object {
        Copy-Item $_.FullName (Join-Path $stage "worker\$($_.Name)") -Force
    }
    Copy-Item (Join-Path $repoRoot "README.md") $stage -Force
    Copy-Item (Join-Path $repoRoot "LICENSE") $stage -Force
    if (Test-Path (Join-Path $repoRoot "docs\AGENT_PROMPT.md")) {
        Copy-Item (Join-Path $repoRoot "docs\AGENT_PROMPT.md") (Join-Path $stage "docs\AGENT_PROMPT.md") -Force
    }

    Compress-Archive -Path (Join-Path $stage "*") -DestinationPath $payloadZip -CompressionLevel Optimal -Force

    $src = Join-Path $repoRoot "src\installer\LoomCSetup.cs"
    $ico = Join-Path $repoRoot "src\console\loomc.ico"
    $mark = Join-Path $repoRoot "src\console\loomc_mark.png"
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $OutExe) | Out-Null

    $args = @(
        "/nologo",
        "/optimize+",
        "/codepage:65001",
        "/target:winexe",
        "/platform:x64",
        "/out:$OutExe",
        "/r:System.Windows.Forms.dll",
        "/r:System.Drawing.dll",
        "/r:System.Net.Http.dll",
        "/r:System.Web.Extensions.dll",
        "/r:System.IO.Compression.dll",
        "/resource:$payloadZip,LoomC.payload.zip"
    )
    if (Test-Path $ico) { $args += "/win32icon:$ico" }
    if (Test-Path $mark) { $args += "/resource:$mark,LoomC.mark.png" }
    $args += $src

    & $csc @args
    if ($LASTEXITCODE -ne 0) { throw "LoomCSetup 编译失败（退出码 $LASTEXITCODE）" }

    $lenKb = [Math]::Round((Get-Item $OutExe).Length / 1KB, 1)
    $hash = (Get-FileHash $OutExe -Algorithm SHA256).Hash
    Write-Host "Built Installer: $OutExe ($lenKb KB)"
    Write-Host "Installer SHA256: $hash"
}
finally {
    if (Test-Path $stage) { Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue }
    if (Test-Path $payloadZip) { Remove-Item $payloadZip -Force -ErrorAction SilentlyContinue }
}
