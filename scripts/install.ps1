param(
    [switch]$NoShortcut,
    [switch]$NoLaunch
)
$ErrorActionPreference = "Stop"
$appDir = $PSScriptRoot
$exePath = Join-Path $appDir "LoomC.exe"
$workerScript = Join-Path $appDir "worker\backend_discovery.py"

Write-Host "=== LoomC 安装与初始化 ===" -ForegroundColor Cyan

$pyFound = $false; $pyExe = $null; $pyArgs = @()
if (Get-Command py -ErrorAction SilentlyContinue) {
    try {
        $ver = & py -3 --version 2>&1
        if ($LASTEXITCODE -eq 0 -and $ver -match 'Python\s+(\d+)\.(\d+)' -and ([int]$Matches[1] -gt 3 -or ([int]$Matches[1] -eq 3 -and [int]$Matches[2] -ge 10))) {
            $pyFound = $true; $pyExe = "py"; $pyArgs = @("-3", "-X", "utf8"); Write-Host "[OK] Python: $ver"
        }
    } catch {}
}
if (-not $pyFound) {
    $cand = Get-Command python -ErrorAction SilentlyContinue
    if ($cand -and ($cand.Source -notmatch "WindowsApps")) {
        $ver = & $cand.Source --version 2>&1
        if ($LASTEXITCODE -eq 0 -and $ver -match 'Python\s+(\d+)\.(\d+)' -and ([int]$Matches[1] -gt 3 -or ([int]$Matches[1] -eq 3 -and [int]$Matches[2] -ge 10))) {
            $pyFound = $true; $pyExe = $cand.Source; $pyArgs = @("-X", "utf8"); Write-Host "[OK] Python: $ver"
        }
    }
}
if (-not $pyFound) {
    Write-Host "[提示] 未检测到 Python 3.10+：" -ForegroundColor Yellow
    Write-Host "  · LoomC 直接对话、拖拽图片/Office 解析、联网与本机 9 个工具均原生可用（无需 Python）" -ForegroundColor Gray
    Write-Host "  · 若需「一句话调用 LoomC」MCP 多 Agent 协同，建议安装 Python 3.12+" -ForegroundColor Gray
    if (Get-Command winget -ErrorAction SilentlyContinue) {
        $ans = Read-Host "是否现在通过 winget 一键安装 Python 3.12？(Y/n，默认跳过直接启动)"
        if ($ans -eq "y" -or $ans -eq "Y") {
            Write-Host "正在安装 Python 3.12..." -ForegroundColor Cyan
            try {
                & winget install -e --id Python.Python.3.12 --accept-package-agreements --accept-source-agreements
                $ver = & py -3 --version 2>&1
                if ($LASTEXITCODE -eq 0) { $pyFound = $true; $pyExe = "py"; $pyArgs = @("-3", "-X", "utf8"); Write-Host "[OK] Python 安装完成: $ver" -ForegroundColor Green }
            } catch {
                Write-Host "[提示] 自动安装未完成，可手动前往 https://www.python.org/downloads/" -ForegroundColor Yellow
            }
        }
    } else {
        Write-Host "  · 下载地址：https://www.python.org/downloads/" -ForegroundColor Yellow
    }
}

if ($pyFound -and (Test-Path $workerScript)) {
    Write-Host "正在扫描本机 AI 推理引擎..."
    try { & $pyExe @pyArgs $workerScript bootstrap | Out-Host }
    catch { Write-Host "[提示] 自动扫描跳过：$($_.Exception.Message)" -ForegroundColor Yellow }
}

if (-not $NoShortcut -and (Test-Path $exePath)) {
    try {
        $desktop = [Environment]::GetFolderPath("Desktop")
        $lnkPath = Join-Path $desktop "LoomC.lnk"
        $wsh = New-Object -ComObject WScript.Shell
        $sc = $wsh.CreateShortcut($lnkPath)
        $sc.TargetPath = $exePath
        $sc.WorkingDirectory = $appDir
        $sc.Description = "LoomC — 轻量零显存本地 AI 编排控制台"
        $icoPath = Join-Path $appDir "loomc.ico"
        if (Test-Path $icoPath) { $sc.IconLocation = $icoPath }
        $sc.Save()
        Write-Host "[OK] 已创建桌面快捷方式：$lnkPath"
    } catch {
        Write-Host "[提示] 快捷方式创建跳过：$($_.Exception.Message)" -ForegroundColor Yellow
    }
}

if (-not $NoLaunch -and (Test-Path $exePath)) {
    Write-Host "正在启动 LoomC..."
    Start-Process -FilePath $exePath -WorkingDirectory $appDir
}
Write-Host "=== 初始化完成 ===" -ForegroundColor Green
