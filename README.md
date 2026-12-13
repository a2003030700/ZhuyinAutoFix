<p align="center">
  <img src="app_icon.png" alt="ZhuyinAutoFix Icon" width="112" />
</p>

<h1 align="center">注音防亂碼小幫手（ZhuyinAutoFix）</h1>

<p align="center">
  專為 Windows 10 / 11 繁體中文（大千標準注音）打造的極輕量常駐防呆工具：<br />
  忘記切輸入法、系統自動跳離<strong>華碩智慧輸入法</strong>、誤觸 <code>Shift</code> 或 <code>CapsLock</code> 打出注音亂碼時，<br />
  自動即時還原成繁體中文、保留輸入法預組虛線，並精準切回「<strong>華碩智慧輸入法（注音英文混合模式）</strong>」或「<strong>微軟注音</strong>」。
</p>

---

## 🚀 一鍵安裝（推薦）

在 Windows 打開 **PowerShell**（無須系統管理員權限），貼上以下指令按 Enter 即可自動下載最新版本、驗證自測、建立捷徑、設定開機自啟並立即啟動：

```powershell
irm https://raw.githubusercontent.com/a2003030700/ZhuyinAutoFix/main/install.ps1 | iex
```

若日後想完全移除（清除程式、捷徑、開機自啟與登錄檔設定，零殘留）：

```powershell
irm https://raw.githubusercontent.com/a2003030700/ZhuyinAutoFix/main/uninstall.ps1 | iex
```

### 綠色免安裝版（單檔隨開即用）
1. 前往 [Releases 頁面](https://github.com/a2003030700/ZhuyinAutoFix/releases/latest) 下載單檔 **`ZhuyinAutoFix.exe`**（約 585 KB，免安裝、零相依）。
2. 直接雙擊執行即可常駐於右下角系統匣；可依需求勾選「Windows 開機自動啟動」。
3. 若需要在系統管理員權限的視窗（如系統管理員終端機）中也能作用，請以系統管理員身分執行。

---

## ✨ 主要特色

1. **完美支援「華碩智慧輸入法（注音英文混合模式）」與「微軟注音」**
   - **華碩智慧輸入法貼身防呆（本機有安裝時自動預設）**：無論系統偷偷跳回美式英文（`en-US`）、跳回微軟注音，或是誤觸 `Shift` 切進華碩純英文模式，偵測到亂碼後都會透過 Windows TSF + 系統匣輸入指示器即時驗證，精準拉回**華碩注音/英文混合模式**，並重播注音保留選字虛線。
   - **自動相容無華碩環境**：若執行電腦未安裝華碩智慧輸入法，會自動無縫退回**微軟注音**；也可在介面自由選擇目標輸入法（設定自動持久化記憶）。
   - **支援誤按 CapsLock 大寫亂碼自動救援**：即使在英數模式誤開 `CapsLock` 打出 `W96J0 284EK 284`、`SU3CL3`，也能自動關閉 `CapsLock` 並還原為中文，同時不干擾 Windows 11 中文模式＋CapsLock 正常中打，也不誤判全大寫英文縮寫（`API`、`TODO`、`HTTP`、`AI UI`）。
   - **高速連打緩衝**：切換與重播期間繼續輸入的按鍵會自動排隊補送，不掉字。

2. **多層防誤觸發保護（打英文、寫程式、打網址、玩遊戲都不打擾）**
   - **詞庫與音韻雙驗證**：內建 **1,487 個合法注音音節 + 34,232 筆台灣繁體詞彙**；純英文字母一聲（空白鍵）必須命中高頻真實中文詞組才觸發，且內建英文句子慣性保護（如 `I wanna go to school`、`ai ui ux`、`co do` 皆不誤判）。
   - **網址／Email／路徑封鎖**：手動輸入或貼上網址（`https://youtu.be/g4u4m3`、`bit.ly/...`、`user@gmail.com`）、按下網址列快捷鍵（`Ctrl+L` / `Alt+D` / `F6`）或 `Ctrl+V` 貼上皆不誤轉。
   - **純數字、科名詞與程式碼過濾**：OTP 驗證碼、電話、日期、小數、分數（`8404`、`9404`、`1/4`、`2.3`）、Excel 格號（`a8`、`h8`）、科技詞（`mp3`、`mp4`、`x86`）與程式碼分號（`1; 2;`、`a; b;`）一律排除。
   - **系統環境感知與喚醒零延遲**：自動避開密碼輸入框、獨占全螢幕遊戲（D3D Fullscreen）、長按連發鍵（如 WASD 移動）與超過 2.5 秒的停頓；監聽睡眠喚醒與螢幕解鎖自動重掛 Hook，喚醒即用零延遲。
   - **Shift 獨立判定與 Backspace 錯字恢復**：單點 Shift 才重置緩衝；按住 `Shift` 打大寫開頭英文或 `: @ _ ?` 符號時維持無效詞鎖定；打錯字按 `Backspace` 刪掉後可無縫恢復判定。

3. **快捷鍵與防再犯還原**
   - `Ctrl + Alt + Z`：反白選取已打完的一整段亂碼，一鍵整段轉換成繁體中文（自動略過網址與純數字）。
   - `Ctrl + Alt + U`：若發生誤轉，30 秒內一鍵還原成原始英數文字、切回英數模式，並自動把該詞加入本次白名單與 5 秒冷卻保護期。

4. **GitHub Releases 一鍵更新**
   - 內建自動檢查更新（每日一次）與視窗／系統匣「**檢查並一鍵更新**」按鈕。
   - 下載新版後會先進行 **PE 檔頭驗證＋執行新版 `--self-test` 全項自測**，確認無誤才自動備份舊版、覆蓋並重啟；若發生異常會自動回滾舊版。

---

## 🛠️ 從原始碼自行編譯

Windows 10 / 11 內建 .NET Framework 4.x，無需安裝 Visual Studio，直接執行：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

執行內建 **144 項**自動化正反測試：

```powershell
.\ZhuyinAutoFix.exe --self-test=report.txt
```

更多版本發布與自動更新說明請見 [docs/UPDATING.md](docs/UPDATING.md)。

---

## 📄 專案結構

- `ZhuyinEngine.cs`：大千注音串流偵測引擎、詞庫解碼（Viterbi DP）與多層防誤判規則
- `KeyboardHook.cs`：全域低階鍵盤／滑鼠 Hook、CapsLock 與 Shift 狀態追蹤、環境防護與虛線重播排程
- `Win32Ime.cs`：Windows TSF / IMM32 與系統匣 UIA 輸入指示器狀態偵測、切回華碩中英混合／微軟注音、自動關 CapsLock、密碼欄與全螢幕偵測
- `AutoUpdater.cs`：GitHub Releases 更新檢查、下載驗證、安全備份回滾與一鍵重啟腳本產生器
- `MainForm.cs`：WinForms 控制面板、目標輸入法選擇、系統匣常駐、即時預覽與實戰測試框
- `Program.cs`：程式進入點與 144 項 `--self-test` 回歸測試套件
- `install.ps1` / `uninstall.ps1`：PowerShell 一鍵安裝與零殘留移除腳本
- `build.ps1` / `release.ps1`：單檔編譯腳本與 GitHub Release 一鍵發布腳本
- `build_dict.py` / `zhuyin_dict.tsv.gz`：台灣繁體注音詞庫產生工具與壓縮詞庫資源
- `app_icon.ico` / `app_icon.png`：多解析度 Windows 軟體圖標
