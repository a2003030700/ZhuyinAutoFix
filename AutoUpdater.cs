using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace ZhuyinAutoFix
{
    public class UpdateInfo
    {
        public bool Available { get; set; }
        public string CurrentVersion { get; set; }
        public string LatestVersion { get; set; }
        public string ReleaseUrl { get; set; }
        public string Notes { get; set; }
        public string PublishedAt { get; set; }
        public string AssetUrl { get; set; }
        public string AssetName { get; set; }
        public long AssetSize { get; set; }
    }

    public static class AutoUpdater
    {
        public const string CurrentVersion = "1.1.1";
        public const string DefaultRepo = "a2003030700/ZhuyinAutoFix";

        private const string ApiUrlTemplate = "https://api.github.com/repos/{0}/releases/latest";
        private const string UserAgent = "ZhuyinAutoFix-Updater/" + CurrentVersion;
        private static readonly Regex RepoRegex = new Regex(@"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$", RegexOptions.Compiled);

        private static string StateDir
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "ZhuyinAutoFix");
            }
        }

        private static string StateFilePath
        {
            get { return Path.Combine(StateDir, "update_state.json"); }
        }

        private static string UpdateLogPath
        {
            get { return Path.Combine(StateDir, "update.log"); }
        }

        static AutoUpdater()
        {
            // .NET Framework 4.x requires explicit TLS 1.2 (3072) for GitHub API
            try
            {
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072 | SecurityProtocolType.Tls12;
            }
            catch { }
        }

        public static int[] ParseVersion(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return new int[] { 0 };
            var matches = Regex.Matches(value, @"\d+");
            if (matches.Count == 0)
                return new int[] { 0 };
            int count = Math.Min(4, matches.Count);
            int[] parts = new int[count];
            for (int i = 0; i < count; i++)
            {
                int v;
                int.TryParse(matches[i].Value, out v);
                parts[i] = v;
            }
            return parts;
        }

        public static bool IsNewer(string latest, string current)
        {
            int[] left = ParseVersion(latest);
            int[] right = ParseVersion(current);
            int width = Math.Max(left.Length, right.Length);
            for (int i = 0; i < width; i++)
            {
                int l = i < left.Length ? left[i] : 0;
                int r = i < right.Length ? right[i] : 0;
                if (l > r) return true;
                if (l < r) return false;
            }
            return false;
        }

        public static Dictionary<string, object> ChooseBestAsset(System.Collections.IEnumerable assets)
        {
            if (assets == null) return null;
            var list = new List<Dictionary<string, object>>();
            foreach (object item in assets)
            {
                var d = item as Dictionary<string, object>;
                if (d != null) list.Add(d);
            }
            if (list.Count == 0) return null;

            // 1) Prefer direct ZhuyinAutoFix*.exe asset (smallest & fastest)
            foreach (var a in list)
            {
                string name = GetString(a, "name").ToLowerInvariant();
                if (name.EndsWith(".exe") && name.Contains("zhuyinautofix"))
                    return a;
            }
            foreach (var a in list)
            {
                string name = GetString(a, "name").ToLowerInvariant();
                if (name.EndsWith(".exe"))
                    return a;
            }
            // 2) Fallback to .zip package containing ZhuyinAutoFix.exe
            string[] zipTokens = { "update", "win", "portable" };
            foreach (string token in zipTokens)
            {
                foreach (var a in list)
                {
                    string name = GetString(a, "name").ToLowerInvariant();
                    if (name.EndsWith(".zip") && name.Contains(token))
                        return a;
                }
            }
            foreach (var a in list)
            {
                string name = GetString(a, "name").ToLowerInvariant();
                if (name.EndsWith(".zip"))
                    return a;
            }
            return null;
        }

        public static UpdateInfo CheckForUpdate(string repo = DefaultRepo, int timeoutMs = 15000)
        {
            repo = (repo ?? "").Trim().Trim('/');
            if (!RepoRegex.IsMatch(repo))
                throw new InvalidOperationException("GitHub repo 格式需為 owner/repo");

            string url = string.Format(ApiUrlTemplate, repo);
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.UserAgent = UserAgent;
            req.Accept = "application/vnd.github+json";
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.Headers["Cache-Control"] = "no-cache";

            string json;
            try
            {
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var stream = resp.GetResponseStream())
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                {
                    json = reader.ReadToEnd();
                }
            }
            catch (WebException ex)
            {
                var httpResp = ex.Response as HttpWebResponse;
                if (httpResp != null)
                {
                    int code = (int)httpResp.StatusCode;
                    if (code == 404)
                        throw new InvalidOperationException("GitHub 倉庫尚未發布任何 Release。");
                    if (code == 403)
                        throw new InvalidOperationException("GitHub API 暫時達到速率限制，請稍後再試。");
                    throw new InvalidOperationException("GitHub 回應錯誤：HTTP " + code);
                }
                throw new InvalidOperationException("無法連線至 GitHub：" + ex.Message);
            }

            var serializer = new JavaScriptSerializer();
            var payload = serializer.Deserialize<Dictionary<string, object>>(json);
            if (payload == null)
                throw new InvalidOperationException("無法解析 GitHub Release 回應。");

            string tag = GetString(payload, "tag_name").Trim();
            string latest = tag.TrimStart('v', 'V');
            if (string.IsNullOrEmpty(latest))
                throw new InvalidOperationException("Release 缺少版本標籤（tag_name）。");

            var assetsObj = payload.ContainsKey("assets") ? payload["assets"] as System.Collections.IEnumerable : null;
            var bestAsset = ChooseBestAsset(assetsObj);

            string notes = GetString(payload, "body");
            if (notes.Length > 3500) notes = notes.Substring(0, 3500) + "\n...";

            long size = 0;
            if (bestAsset != null && bestAsset.ContainsKey("size") && bestAsset["size"] != null)
            {
                long.TryParse(bestAsset["size"].ToString(), out size);
            }

            return new UpdateInfo
            {
                Available = IsNewer(latest, CurrentVersion),
                CurrentVersion = CurrentVersion,
                LatestVersion = latest,
                ReleaseUrl = GetString(payload, "html_url"),
                Notes = notes,
                PublishedAt = GetString(payload, "published_at"),
                AssetUrl = bestAsset != null ? GetString(bestAsset, "browser_download_url") : null,
                AssetName = bestAsset != null ? GetString(bestAsset, "name") : null,
                AssetSize = size
            };
        }

        public static string GetSkippedVersion()
        {
            var state = LoadState();
            return GetString(state, "skipped");
        }

        public static void SetSkippedVersion(string version)
        {
            var state = LoadState();
            state["skipped"] = (version ?? "").Trim();
            SaveState(state);
        }

        public static bool ShouldRunDailyCheck()
        {
            var state = LoadState();
            string today = DateTime.Now.ToString("yyyy-MM-dd");
            return !string.Equals(GetString(state, "last_check"), today, StringComparison.Ordinal);
        }

        public static void MarkCheckedToday(string latestVersion)
        {
            var state = LoadState();
            state["last_check"] = DateTime.Now.ToString("yyyy-MM-dd");
            if (!string.IsNullOrEmpty(latestVersion))
                state["latest"] = latestVersion;
            SaveState(state);
        }

        /// <summary>
        /// Downloads the update asset, validates the downloaded executable, creates a safe
        /// PowerShell self-replacing script with backup & automatic rollback, and starts it.
        /// Returns true if the updater script was launched (caller should immediately exit).
        /// </summary>
        public static void DownloadAndLaunchUpdate(
            UpdateInfo info,
            string currentExePath,
            bool relaunchMinimized,
            Action<string> onStatus)
        {
            if (info == null || string.IsNullOrEmpty(info.AssetUrl))
                throw new InvalidOperationException("這個 Release 沒有可下載的更新檔（.exe 或 .zip）。");

            string safeVer = Regex.Replace(info.LatestVersion ?? "new", @"[^0-9A-Za-z._-]", "_");
            string stageDir = Path.Combine(Path.GetTempPath(), "ZhuyinAutoFix_Update_" + safeVer + "_" + Guid.NewGuid().ToString("N").Substring(0, 6));
            Directory.CreateDirectory(stageDir);

            string assetName = string.IsNullOrEmpty(info.AssetName) ? "ZhuyinAutoFix.exe" : Path.GetFileName(info.AssetName);
            string downloadPath = Path.Combine(stageDir, assetName);

            if (onStatus != null) onStatus("正在下載 " + assetName + " ...");

            // Download with streaming progress
            var req = (HttpWebRequest)WebRequest.Create(info.AssetUrl);
            req.Method = "GET";
            req.UserAgent = UserAgent;
            req.AllowAutoRedirect = true;
            req.Timeout = 30000;
            req.ReadWriteTimeout = 30000;

            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var stream = resp.GetResponseStream())
            using (var fs = File.Create(downloadPath))
            {
                long total = resp.ContentLength > 0 ? resp.ContentLength : info.AssetSize;
                byte[] buf = new byte[32768];
                long downloaded = 0;
                int lastPct = -1;
                int read;
                while ((read = stream.Read(buf, 0, buf.Length)) > 0)
                {
                    fs.Write(buf, 0, read);
                    downloaded += read;
                    if (total > 0 && onStatus != null)
                    {
                        int pct = (int)Math.Min(100, (downloaded * 100L) / total);
                        if (pct != lastPct && (pct % 10 == 0 || pct == 100))
                        {
                            lastPct = pct;
                            onStatus(string.Format("正在下載新版 v{0} ... {1}%", info.LatestVersion, pct));
                        }
                    }
                }
            }

            string candidateExe = downloadPath;

            // If zip asset, safely extract ZhuyinAutoFix.exe using PowerShell Expand-Archive
            if (assetName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                if (onStatus != null) onStatus("正在解壓縮更新檔...");
                string extractDir = Path.Combine(stageDir, "extracted");
                Directory.CreateDirectory(extractDir);
                RunPowerShellHidden(string.Format(
                    "Expand-Archive -LiteralPath '{0}' -DestinationPath '{1}' -Force",
                    EscapePsSingle(downloadPath), EscapePsSingle(extractDir)), 30000);

                string[] foundExes = Directory.GetFiles(extractDir, "ZhuyinAutoFix.exe", SearchOption.AllDirectories);
                if (foundExes.Length == 0)
                    throw new InvalidOperationException("更新壓縮檔內找不到 ZhuyinAutoFix.exe。");
                candidateExe = foundExes[0];
            }

            // Validate PE header ('MZ') and minimum file size
            if (onStatus != null) onStatus("正在驗證新版執行檔完整性...");
            var fi = new FileInfo(candidateExe);
            if (!fi.Exists || fi.Length < 100 * 1024)
                throw new InvalidOperationException("下載的檔案大小異常，已中止更新。");

            byte[] header = new byte[2];
            using (var fs = File.OpenRead(candidateExe))
            {
                if (fs.Read(header, 0, 2) != 2 || header[0] != (byte)'M' || header[1] != (byte)'Z')
                    throw new InvalidOperationException("下載的檔案不是有效的 Windows 執行檔，已中止更新。");
            }

            // Sanity self-test on the downloaded exe before touching the current installation!
            if (onStatus != null) onStatus("正在執行新版自測驗證...");
            string testOut = Path.Combine(stageDir, "selftest.txt");
            var testPsi = new ProcessStartInfo
            {
                FileName = candidateExe,
                Arguments = "--self-test=\"" + testOut + "\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            using (var testProc = Process.Start(testPsi))
            {
                if (testProc == null || !testProc.WaitForExit(15000) || testProc.ExitCode != 0)
                    throw new InvalidOperationException("新版執行檔自測未通過，已中止更新以保護原版本。");
            }

            // Generate safe PowerShell updater script with backup + automatic rollback + auto-relaunch
            if (onStatus != null) onStatus("驗證通過，準備套用更新並重新啟動...");
            Directory.CreateDirectory(StateDir);
            int curPid = Process.GetCurrentProcess().Id;
            string scriptPath = Path.Combine(stageDir, "apply_update.ps1");
            string scriptContent = BuildUpdaterPs1(curPid, currentExePath, candidateExe, stageDir, UpdateLogPath, relaunchMinimized);
            File.WriteAllText(scriptPath, scriptContent, new UTF8Encoding(true));

            var updPsi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + scriptPath + "\"",
                WorkingDirectory = Path.GetDirectoryName(currentExePath),
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            Process.Start(updPsi);
        }

        private static string BuildUpdaterPs1(
            int parentPid,
            string targetExe,
            string newExe,
            string stageDir,
            string logPath,
            bool relaunchMinimized)
        {
            string launchArgs = relaunchMinimized ? "-ArgumentList '--minimized'" : "";
            var sb = new StringBuilder();
            sb.AppendLine("$ErrorActionPreference = 'Stop'");
            sb.AppendLine("$ParentPid = " + parentPid);
            sb.AppendLine("$TargetExe = '" + EscapePsSingle(targetExe) + "'");
            sb.AppendLine("$NewExe    = '" + EscapePsSingle(newExe) + "'");
            sb.AppendLine("$StageDir  = '" + EscapePsSingle(stageDir) + "'");
            sb.AppendLine("$LogPath   = '" + EscapePsSingle(logPath) + "'");
            sb.AppendLine("$BackupExe = $TargetExe + '.bak'");
            sb.AppendLine("$AppDir    = Split-Path -Parent $TargetExe");
            sb.AppendLine(@"
function Write-UpdLog([string]$msg) {
    try {
        $ts = Get-Date -Format 'yyyy-MM-dd HH:mm:ss'
        Add-Content -LiteralPath $LogPath -Value ""[$ts] $msg"" -Encoding UTF8
    } catch {}
}

Write-UpdLog '=== 開始執行 ZhuyinAutoFix 一鍵更新 ==='
Write-UpdLog ""等待舊行程結束 (PID=$ParentPid)...""

for ($i = 0; $i -lt 30; $i++) {
    $p = Get-Process -Id $ParentPid -ErrorAction SilentlyContinue
    if (-not $p) { break }
    Start-Sleep -Milliseconds 300
}

$still = Get-Process -Id $ParentPid -ErrorAction SilentlyContinue
if ($still) {
    Write-UpdLog '舊行程未自動結束，強制關閉...'
    Stop-Process -Id $ParentPid -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 600
}

function Invoke-Retry([string]$label, [scriptblock]$action, [int]$tries = 12) {
    for ($t = 1; $t -le $tries; $t++) {
        try {
            & $action
            return
        } catch {
            Write-UpdLog ""$label 失敗（第 $t/$tries 次）：$($_.Exception.Message)""
            if ($t -eq $tries) { throw }
            Start-Sleep -Milliseconds 500
        }
    }
}

$updated = $false
try {
    if (Test-Path -LiteralPath $BackupExe) {
        Remove-Item -LiteralPath $BackupExe -Force -ErrorAction SilentlyContinue
    }
    if (Test-Path -LiteralPath $TargetExe) {
        Invoke-Retry '備份舊版 exe' { Move-Item -LiteralPath $TargetExe -Destination $BackupExe -Force }
    }
    Invoke-Retry '寫入新版 exe' { Copy-Item -LiteralPath $NewExe -Destination $TargetExe -Force }
    $updated = $true
    Write-UpdLog '覆蓋新版完成！'
} catch {
    Write-UpdLog ""更新失敗，開始回滾舊版：$($_.Exception.Message)""
    if (Test-Path -LiteralPath $BackupExe) {
        Move-Item -LiteralPath $BackupExe -Destination $TargetExe -Force -ErrorAction SilentlyContinue
    }
}

if ($updated -and (Test-Path -LiteralPath $BackupExe)) {
    Remove-Item -LiteralPath $BackupExe -Force -ErrorAction SilentlyContinue
}

if (Test-Path -LiteralPath $TargetExe) {
    Write-UpdLog ""重新啟動 $TargetExe""
    Start-Process -FilePath $TargetExe -WorkingDirectory $AppDir " + launchArgs + @"
}

Set-Location -LiteralPath $AppDir -ErrorAction SilentlyContinue
Start-Sleep -Seconds 2
if (Test-Path -LiteralPath $StageDir) {
    Remove-Item -LiteralPath $StageDir -Recurse -Force -ErrorAction SilentlyContinue
}
Write-UpdLog ""=== 更新腳本結束 (updated=$updated) ===""
");
            return sb.ToString();
        }

        private static void RunPowerShellHidden(string command, int timeoutMs)
        {
            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -Command \"" + command.Replace("\"", "\\\"") + "\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            using (var p = Process.Start(psi))
            {
                if (p == null || !p.WaitForExit(timeoutMs) || p.ExitCode != 0)
                    throw new InvalidOperationException("解壓縮更新檔失敗。");
            }
        }

        private static string EscapePsSingle(string s)
        {
            return (s ?? "").Replace("'", "''");
        }

        private static Dictionary<string, object> LoadState()
        {
            try
            {
                if (File.Exists(StateFilePath))
                {
                    string json = File.ReadAllText(StateFilePath, Encoding.UTF8);
                    var ser = new JavaScriptSerializer();
                    var d = ser.Deserialize<Dictionary<string, object>>(json);
                    if (d != null) return d;
                }
            }
            catch { }
            return new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        }

        private static void SaveState(Dictionary<string, object> state)
        {
            try
            {
                Directory.CreateDirectory(StateDir);
                var ser = new JavaScriptSerializer();
                File.WriteAllText(StateFilePath, ser.Serialize(state), Encoding.UTF8);
            }
            catch { }
        }

        private static string GetString(Dictionary<string, object> dict, string key)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null)
                return "";
            return dict[key].ToString();
        }
    }
}
