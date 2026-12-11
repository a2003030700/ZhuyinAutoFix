<p align="center">
  <img src="app_icon.png" alt="ZhuyinAutoFix Icon" width="112" />
</p>

<h1 align="center">注音防亂碼自動切換工具（ZhuyinAutoFix）</h1>

<p align="center">
  專為 Windows 繁體中文（大千／微軟標準注音）打造的極輕量常駐小工具：<br />
  忘記切中文輸入法，或誤觸 CapsLock 打出注音亂碼時，自動即時還原成繁體中文、保留微軟注音預組虛線，並切回中文模式。
</p>

---

## ✨ 主要特色

1. **即時防注音亂碼＋保留微軟注音虛線**
   - 在英數模式下誤打注音（例如 `su3`、`u.3`、`tj0 `、`u 284`、`u/ jp6`），自動刪除亂碼、切回微軟注音並重播按鍵，保留原生預組虛線讓你可以直接用方向鍵選同音字。
   - **支援誤按 CapsLock 大寫亂碼自動救援**：即使不小心開著 `CapsLock` 打出 `W96J0 284EK 284`、`SU3CL3`，也能自動偵測、**自動關閉 CapsLock** 並還原為中文，同時不會誤判全大寫英文縮寫（`API`、`TODO`、`HTTP`、`AI UI`）。
   - 支援高速連打緩衝：切換與重播期間繼續輸入的按鍵會自動排隊補送，不掉字。

2. **多層防誤觸發保護（打英文、寫程式、打網址、玩遊戲都不打擾）**
   - **詞庫與音韻雙驗證**：內建 **1,487 個合法注音音節 + 34,232 筆台灣繁體詞彙**；純英文字母一聲（空白鍵）必須命中高頻真實中文詞組才觸發，且內建英文句子慣性保護（如 `I wanna go to school`、`ai ui ux`、`co do` 皆不誤判）。
   - **網址／Email／路徑封鎖**：手動輸入或貼上網址（`https://youtu.be/g4u4m3`、`bit.ly/...`、`user@gmail.com`）、按下網址列快捷鍵（`Ctrl+L` / `Alt+D` / `F6`）或 `Ctrl+V` 貼上皆不誤轉。
   - **純數字與程式碼過濾**：OTP 驗證碼、電話、日期、小數、分數（`8404`、`9404`、`1/4`、`2.3`）與程式碼分號／列點（`1; 2;`、`a; b;`、`a. b. c.`、`x86`）一律排除。
   - **系統環境感知**：自動避開密碼輸入框、全螢幕遊戲（D3D Fullscreen）、長按連發鍵（如 WASD 移動）與超過 2.5 秒的停頓。
   - **Shift 獨立判定**：單點 Shift（切換輸入法）才重置緩衝；按住 `Shift` 打大寫開頭英文或 `: @ _ ?` 符號時維持無效詞鎖定，不漏判。

3. **快捷鍵與防再犯還原**
   - `Ctrl + Alt + Z`：反白選取已打完的一整段亂碼，一鍵整段轉換成繁體中文（自動略過網址與純數字）。
   - `Ctrl + Alt + U`：若發生誤轉，30 秒內一鍵還原成原始英數文字、切回英數模式，並自動把該詞加入本次白名單與 5 秒冷卻保護期。

4. **GitHub Releases 一鍵更新**
   - 內建自動檢查更新（每日一次）與視窗／系統匣「**檢查並一鍵更新**」按鈕。
   - 下載新版後會先進行 **PE 檔頭驗證＋執行新版 `--self-test` 全項自測**，確認無誤才自動備份舊版、覆蓋並重啟；若發生異常會自動回滾舊版。

---

## 🚀 下載與使用

1. 前往 [Releases 頁面](https://github.com/a2003030700/ZhuyinAutoFix/releases/latest) 下載單檔 **`ZhuyinAutoFix.exe`**（約 550 KB，免安裝、零相依）。
2. 直接雙擊執行即可常駐於右下角系統匣；可依需求勾選「Windows 開機自動啟動」。
3. 若需要在系統管理員權限的視窗（如系統管理員終端機）中也能作用，請以系統管理員身分執行。

---

## 🛠️ 從原始碼自行編譯

Windows 10 / 11 內建 .NET Framework 4.x，無需安裝 Visual Studio，直接執行：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

執行內建 120 項自動化正反測試：

```powershell
.\ZhuyinAutoFix.exe --self-test=report.txt
```

更多版本發布與自動更新說明請見 [docs/UPDATING.md](docs/UPDATING.md)。

---

## 📄 專案結構

- `ZhuyinEngine.cs`：大千注音串流偵測引擎、詞庫解碼（Viterbi DP）與多層防誤判規則
- `KeyboardHook.cs`：全域低階鍵盤／滑鼠 Hook、CapsLock 與 Shift 狀態追蹤、環境防護與虛線重播排程
- `Win32Ime.cs`：Windows TSF / IMM32 輸入法狀態偵測、切回中文、自動關 CapsLock、密碼欄與全螢幕偵測
- `AutoUpdater.cs`：GitHub Releases 更新檢查、下載驗證、安全備份回滾與一鍵重啟腳本產生器
- `MainForm.cs`：WinForms 控制面板、系統匣常駐、即時預覽與實戰測試框
- `Program.cs`：程式進入點與 120 項 `--self-test` 回歸測試套件
- `build.ps1` / `release.ps1`：單檔編譯腳本與 GitHub Release 一鍵發布腳本
- `build_dict.py` / `zhuyin_dict.tsv.gz`：台灣繁體注音詞庫產生工具與壓縮詞庫資源
- `app_icon.ico` / `app_icon.png`：多解析度 Windows 軟體圖標
