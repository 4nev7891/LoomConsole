param(
    [string]$Version = "1.0.0"
)
$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$distRoot = Join-Path $repoRoot "dist"
$zipPath = Join-Path $distRoot "LoomC-v$Version-win64.zip"
$stageDir = Join-Path $env:TEMP ("LoomC_Portable_" + [Guid]::NewGuid().ToString("N").Substring(0, 8))

New-Item -ItemType Directory -Force -Path $distRoot | Out-Null
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }

try {
    New-Item -ItemType Directory -Force -Path (Join-Path $stageDir "worker") | Out-Null
    New-Item -ItemType Directory -Force -Path (Join-Path $stageDir "docs") | Out-Null

    & (Join-Path $PSScriptRoot "build.ps1") -OutDir $stageDir -ExeName "LoomC.exe" -SkipTests

    Get-ChildItem (Join-Path $repoRoot "src\worker\*.py") | ForEach-Object {
        Copy-Item $_.FullName (Join-Path $stageDir "worker\$($_.Name)") -Force
    }

    Copy-Item (Join-Path $repoRoot "scripts\install.cmd") $stageDir -Force
    Copy-Item (Join-Path $repoRoot "scripts\install.ps1") $stageDir -Force
    Copy-Item (Join-Path $repoRoot "scripts\start.cmd") $stageDir -Force
    Copy-Item (Join-Path $repoRoot "README.md") $stageDir -Force
    Copy-Item (Join-Path $repoRoot "LICENSE") $stageDir -Force
    if (Test-Path (Join-Path $repoRoot "docs\AGENT_PROMPT.md")) {
        Copy-Item (Join-Path $repoRoot "docs\AGENT_PROMPT.md") (Join-Path $stageDir "docs\AGENT_PROMPT.md") -Force
    }
    Set-Content -Path (Join-Path $stageDir "portable.flag") -Value "portable" -Encoding ASCII

    Compress-Archive -Path (Join-Path $stageDir "*") -DestinationPath $zipPath -CompressionLevel Optimal -Force

    $hash = (Get-FileHash $zipPath -Algorithm SHA256).Hash
    $sizeKb = [Math]::Round((Get-Item $zipPath).Length / 1KB, 1)
    Write-Host "Packaged: $zipPath ($sizeKb KB)"
    Write-Host "SHA256:   $hash"
}
finally {
    if (Test-Path $stageDir) { Remove-Item $stageDir -Recurse -Force -ErrorAction SilentlyContinue }
}

& (Join-Path $PSScriptRoot "build_installer.ps1") -Version $Version
