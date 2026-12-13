<#
.SYNOPSIS
    注音防亂碼小幫手（ZhuyinAutoFix）一鍵乾淨移除腳本
.EXAMPLE
    irm https://raw.githubusercontent.com/a2003030700/ZhuyinAutoFix/main/uninstall.ps1 | iex
#>
$ErrorActionPreference = "Stop"

$InstallDir = Join-Path $env:LOCALAPPDATA "ZhuyinAutoFix"
$AppRegName = "ZhuyinAutoFix"
$ShortcutName = "注音防亂碼小幫手.lnk"
$RunKeyPath = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run"
$SettingsKeyPath = "HKCU:\Software\ZhuyinAutoFix"
$StartMenuShortcut = Join-Path ([Environment]::GetFolderPath("Programs")) $ShortcutName
$DesktopShortcut = Join-Path ([Environment]::GetFolderPath("Desktop")) $ShortcutName

Write-Host "=== 注音防亂碼小幫手 (ZhuyinAutoFix) 一鍵移除 ===" -ForegroundColor Yellow

Get-Process -Name "ZhuyinAutoFix" -ErrorAction SilentlyContinue | ForEach-Object {
    try {
        $_.CloseMainWindow() | Out-Null
        if (-not $_.WaitForExit(1500)) { $_.Kill() }
    } catch {
        Write-Warning "無法自動結束執行中的 ZhuyinAutoFix (PID $($_.Id))，請先從右下角系統匣手動結束後再執行一次。"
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

Write-Host "已完全移除注音防亂碼小幫手（程式、捷徑、開機自啟與設定均已清除）。" -ForegroundColor Green
