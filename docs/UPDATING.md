# GitHub Releases 與一鍵更新維護指南

## 1. 版本號位置

目前版本定義在 `AutoUpdater.cs`：

```csharp
public const string CurrentVersion = "1.0.0";
public const string DefaultRepo = "a2003030700/ZhuyinAutoFix";
```

`Program.cs` 的 `AssemblyVersion` 與 `AssemblyFileVersion` 會自動引用 `AutoUpdater.CurrentVersion`，因此發布新版本時只需更新 `AutoUpdater.cs` 的 `CurrentVersion`。

## 2. 一鍵建置並發布新版本到 GitHub

改好版本號後，執行：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\release.ps1 -Version "1.0.1" -Notes "修正項目說明"
```

腳本會自動完成：
1. 更新 `AutoUpdater.cs` 版本號並執行 `build.ps1` 重新編譯。
2. 執行 `ZhuyinAutoFix.exe --self-test`，全部通過才繼續。
3. 打包 `ZhuyinAutoFix-v<version>-win.zip`。
4. 推送 commit 與 git tag `v<version>`。
5. 透過 GitHub Releases API 建立 Release 並上傳 `ZhuyinAutoFix.exe` 與 `ZhuyinAutoFix-v<version>-win.zip`。

## 3. 使用者端一鍵更新流程

1. 程式每日自動檢查一次 `https://api.github.com/repos/a2003030700/ZhuyinAutoFix/releases/latest`，也可隨時點視窗右上或系統匣右鍵的 **「檢查並一鍵更新」**。
2. 發現新版本並確認更新後，下載最新版 `ZhuyinAutoFix.exe` 至暫存目錄。
3. 驗證 PE 檔頭（`MZ`）與檔案大小，並自動執行新版 `--self-test` 確認功能正常。
4. 啟動背景 PowerShell 更新腳本：等待目前程式結束 → 備份舊版為 `.bak` → 覆蓋新版（失敗時自動回滾舊版）→ 清理暫存檔 → 自動重新啟動新版。
5. 更新歷程會記錄在 `%LOCALAPPDATA%\ZhuyinAutoFix\update.log`。
