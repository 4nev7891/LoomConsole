param(
    [switch]$NoShortcut,
    [switch]$NoLaunch
)
$ErrorActionPreference = "Stop"
$appDir = $PSScriptRoot
$exePath = Join-Path $appDir "LocalAIConsole.exe"
$workerScript = Join-Path $appDir "worker\backend_discovery.py"

Write-Host "=== LocalAI Console 安装与初始化 ===" -ForegroundColor Cyan

# 1. Check Python 3.10+ (required for MCP & auto-discovery; direct chat works without it)
$pyFound = $false
$pyExe = $null
$pyArgs = @()
if (Get-Command py -ErrorAction SilentlyContinue) {
    try {
        $ver = & py -3 --version 2>&1
        if ($LASTEXITCODE -eq 0) { $pyFound = $true; $pyExe = "py"; $pyArgs = @("-3", "-X", "utf8"); Write-Host "[OK] Python: $ver" }
    } catch {}
}
if (-not $pyFound) {
    $cand = Get-Command python -ErrorAction SilentlyContinue
    if ($cand -and ($cand.Source -notmatch "WindowsApps")) {
        $ver = & $cand.Source --version 2>&1
        if ($LASTEXITCODE -eq 0) { $pyFound = $true; $pyExe = $cand.Source; $pyArgs = @("-X", "utf8"); Write-Host "[OK] Python: $ver" }
    }
}
if (-not $pyFound) {
    Write-Host "[提示] 未检测到 Python 3.10+：直接聊天仍可使用；如需 MCP 多 Agent 接入与自动扫描，请安装 https://www.python.org/downloads/" -ForegroundColor Yellow
}

# 2. Auto-discover local AI engines (Ollama / LM Studio / Basalt / llama.cpp / vLLM)
if ($pyFound -and (Test-Path $workerScript)) {
    Write-Host "正在扫描本机 AI 推理引擎..."
    try {
        & $pyExe @pyArgs $workerScript bootstrap | Out-Host
    } catch {
        Write-Host "[提示] 自动扫描跳过：$($_.Exception.Message)" -ForegroundColor Yellow
    }
}

# 3. Create desktop shortcut
if (-not $NoShortcut -and (Test-Path $exePath)) {
    try {
        $desktop = [Environment]::GetFolderPath("Desktop")
        $lnkPath = Join-Path $desktop "LocalAI Console.lnk"
        $wsh = New-Object -ComObject WScript.Shell
        $sc = $wsh.CreateShortcut($lnkPath)
        $sc.TargetPath = $exePath
        $sc.WorkingDirectory = $appDir
        $sc.Description = "LocalAI Console — 轻量零显存本地 AI 编排控制台"
        $icoPath = Join-Path $appDir "console_mono.ico"
        if (Test-Path $icoPath) { $sc.IconLocation = $icoPath }
        $sc.Save()
        Write-Host "[OK] 已创建桌面快捷方式：$lnkPath"
    } catch {
        Write-Host "[提示] 快捷方式创建跳过：$($_.Exception.Message)" -ForegroundColor Yellow
    }
}

# 4. Launch console
if (-not $NoLaunch -and (Test-Path $exePath)) {
    Write-Host "正在启动 LocalAI Console..."
    Start-Process -FilePath $exePath -WorkingDirectory $appDir
}
Write-Host "=== 初始化完成 ===" -ForegroundColor Green
