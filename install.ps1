<#
.SYNOPSIS
    注音防亂碼小幫手（ZhuyinAutoFix）一鍵安裝腳本（Windows 10 / 11，無須系統管理員權限）
.EXAMPLE
    irm https://raw.githubusercontent.com/a2003030700/ZhuyinAutoFix/main/install.ps1 | iex
#>
param(
    [string]$Repo = "a2003030700/ZhuyinAutoFix",
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA "ZhuyinAutoFix"),
    [switch]$NoStartup,
    [switch]$NoDesktopShortcut,
    [switch]$NoLaunch,
    [switch]$Uninstall
)

$ErrorActionPreference = "Stop"
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$AppRegName = "ZhuyinAutoFix"
$ShortcutName = "注音防亂碼小幫手.lnk"
$RunKeyPath = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run"
$SettingsKeyPath = "HKCU:\Software\ZhuyinAutoFix"
$StartMenuShortcut = Join-Path ([Environment]::GetFolderPath("Programs")) $ShortcutName
$DesktopShortcut = Join-Path ([Environment]::GetFolderPath("Desktop")) $ShortcutName
$TargetExe = Join-Path $InstallDir "ZhuyinAutoFix.exe"

if ($Uninstall) {
    Write-Host "正在移除注音防亂碼小幫手 (ZhuyinAutoFix)..." -ForegroundColor Yellow

    Get-Process -Name "ZhuyinAutoFix" -ErrorAction SilentlyContinue | ForEach-Object {
        try {
            $_.CloseMainWindow() | Out-Null
            if (-not $_.WaitForExit(1500)) { $_.Kill() }
        } catch {
            Write-Warning "無法自動結束執行中的 ZhuyinAutoFix (PID $($_.Id))，請先從右下角系統匣手動結束後再試一次。"
        }
    }
    Start-Sleep -Milliseconds 300

    Remove-ItemProperty -Path $RunKeyPath -Name $AppRegName -ErrorAction SilentlyContinue
    Remove-Item -Path $SettingsKeyPath -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $StartMenuShortcut -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $DesktopShortcut -Force -ErrorAction SilentlyContinue
    if (Test-Path -LiteralPath $InstallDir) {
        Remove-Item -LiteralPath $InstallDir -Recurse -Force -ErrorAction SilentlyContinue
    }

    Write-Host "已完全移除注音防亂碼小幫手（零殘留）。" -ForegroundColor Green
    return
}

Write-Host "=== 注音防亂碼小幫手 (ZhuyinAutoFix) 一鍵安裝 ===" -ForegroundColor Cyan

# 1. Fetch latest release metadata from GitHub
$apiUrl = "https://api.github.com/repos/$Repo/releases/latest"
Write-Host "[1/5] 正在查詢 GitHub 最新版本..."
$headers = @{
    Accept       = "application/vnd.github+json"
    "User-Agent" = "ZhuyinAutoFix-Installer/1.0"
}
$release = Invoke-RestMethod -Uri $apiUrl -Headers $headers -TimeoutSec 20
$tag = $release.tag_name
$asset = $release.assets | Where-Object { $_.name -ieq "ZhuyinAutoFix.exe" } | Select-Object -First 1
if (-not $asset) {
    $asset = $release.assets | Where-Object { $_.name -like "*.exe" } | Select-Object -First 1
}
if (-not $asset) {
    throw "在最新 Release ($tag) 中找不到可下載的 ZhuyinAutoFix.exe。"
}
Write-Host "      找到最新版本：$tag ($($asset.name), $([math]::Round($asset.size / 1KB, 1)) KB)"

# 2. Download to temp file & verify PE header + built-in --self-test
$tmpDir = Join-Path $env:TEMP ("ZhuyinAutoFix_Install_" + [Guid]::NewGuid().ToString("N").Substring(0, 8))
New-Item -ItemType Directory -Path $tmpDir -Force | Out-Null
$tmpExe = Join-Path $tmpDir "ZhuyinAutoFix.exe"
$tmpReport = Join-Path $tmpDir "selftest.txt"

try {
    Write-Host "[2/5] 正在下載並驗證執行檔完整性..."
    Invoke-WebRequest -Uri $asset.browser_download_url -OutFile $tmpExe -UseBasicParsing -Headers @{ "User-Agent" = "ZhuyinAutoFix-Installer/1.0" } -TimeoutSec 60

    $fi = Get-Item -LiteralPath $tmpExe
    if ($fi.Length -lt 100KB) {
        throw "下載檔案大小異常（$($fi.Length) bytes），已中止安裝。"
    }
    $head = [System.IO.File]::ReadAllBytes($tmpExe)[0..1]
    if ($head[0] -ne 0x4D -or $head[1] -ne 0x5A) {
        throw "下載檔案不是有效的 Windows 執行檔（PE 檔頭錯誤），已中止安裝。"
    }

    $testProc = Start-Process -FilePath $tmpExe -ArgumentList "--self-test=$tmpReport" -Wait -PassThru -WindowStyle Hidden
    if ($testProc.ExitCode -ne 0) {
        throw "內建自動化自測未通過（ExitCode=$($testProc.ExitCode)），已中止安裝。"
    }
    Write-Host "      檔案驗證與自動化自測全數通過！" -ForegroundColor Green

    # 3. Stop existing running instance (if any) & copy to install dir
    Write-Host "[3/5] 正在安裝至 $InstallDir ..."
    Get-Process -Name "ZhuyinAutoFix" -ErrorAction SilentlyContinue | ForEach-Object {
        try {
            $_.CloseMainWindow() | Out-Null
            if (-not $_.WaitForExit(1500)) { $_.Kill() }
        } catch {
            throw "偵測到舊版 ZhuyinAutoFix 正在以系統管理員身分執行，請先從右下角系統匣結束舊版後再執行一次安裝指令。"
        }
    }
    Start-Sleep -Milliseconds 300

    if (-not (Test-Path -LiteralPath $InstallDir)) {
        New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null
    }
    Copy-Item -LiteralPath $tmpExe -Destination $TargetExe -Force

    # 4. Create Start Menu & Desktop shortcuts + optional auto-startup
    Write-Host "[4/5] 正在建立捷徑與設定..."
    $wsh = New-Object -ComObject WScript.Shell
    $scStart = $wsh.CreateShortcut($StartMenuShortcut)
    $scStart.TargetPath = $TargetExe
    $scStart.WorkingDirectory = $InstallDir
    $scStart.IconLocation = "$TargetExe,0"
    $scStart.Description = "注音防亂碼小幫手 (ZhuyinAutoFix)"
    $scStart.Save()

    if (-not $NoDesktopShortcut) {
        $scDesk = $wsh.CreateShortcut($DesktopShortcut)
        $scDesk.TargetPath = $TargetExe
        $scDesk.WorkingDirectory = $InstallDir
        $scDesk.IconLocation = "$TargetExe,0"
        $scDesk.Description = "注音防亂碼小幫手 (ZhuyinAutoFix)"
        $scDesk.Save()
    }

    if (-not $NoStartup) {
        if (-not (Test-Path $RunKeyPath)) { New-Item -Path $RunKeyPath -Force | Out-Null }
        Set-ItemProperty -Path $RunKeyPath -Name $AppRegName -Value "`"$TargetExe`" --minimized"
    }

    # 5. Launch application
    if (-not $NoLaunch) {
        Write-Host "[5/5] 正在啟動注音防亂碼小幫手..."
        Start-Process -FilePath $TargetExe -WorkingDirectory $InstallDir
    } else {
        Write-Host "[5/5] 已略過自動啟動（-NoLaunch）。"
    }

    Write-Host ""
    Write-Host "安裝完成！版本：$tag" -ForegroundColor Green
    Write-Host "安裝路徑：$TargetExe"
    Write-Host "日後更新：直接在程式視窗或右下角系統匣點「檢查並一鍵更新」即可。"
    Write-Host "乾淨移除：irm https://raw.githubusercontent.com/$Repo/main/uninstall.ps1 | iex"
}
finally {
    if (Test-Path -LiteralPath $tmpDir) {
        Remove-Item -LiteralPath $tmpDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
