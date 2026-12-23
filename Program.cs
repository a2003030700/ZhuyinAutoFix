using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("注音防亂碼小幫手")]
[assembly: AssemblyDescription("注音防亂碼小幫手 (支援防誤判、CapsLock 自動修正與 GitHub 一鍵更新)")]
[assembly: AssemblyProduct("注音防亂碼小幫手")]
[assembly: AssemblyVersion(ZhuyinAutoFix.AutoUpdater.CurrentVersion + ".0")]
[assembly: AssemblyFileVersion(ZhuyinAutoFix.AutoUpdater.CurrentVersion + ".0")]

namespace ZhuyinAutoFix
{
    static class Program
    {
        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int dwProcessId);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        static int Main(string[] args)
        {
            // Support automated self-test mode
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--self-test" || args[i].StartsWith("--self-test="))
                {
                    string outPath = null;
                    int eq = args[i].IndexOf('=');
                    if (eq >= 0) outPath = args[i].Substring(eq + 1);
                    return RunSelfTest(outPath);
                }
            }

            bool createdNew;
            using (var mutex = new Mutex(true, @"Global\ZhuyinAutoFix_SingleInstance_v1", out createdNew))
            {
                if (!createdNew)
                {
                    MessageBox.Show("注音防亂碼小幫手已在背景執行中（請查看右下角系統匣圖示）。",
                        "注音防亂碼小幫手", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return 0;
                }

                try { SetProcessDPIAware(); } catch { }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                var engine = new ZhuyinEngine();
                var monitor = new GlobalInputMonitor(engine);
                monitor.Start();

                bool startMinimized = false;
                for (int i = 0; i < args.Length; i++)
                {
                    if (string.Equals(args[i], "--minimized", StringComparison.OrdinalIgnoreCase))
                        startMinimized = true;
                }

                using (var form = new MainForm(engine, monitor, startMinimized))
                {
                    if (startMinimized)
                    {
                        // Create handle without showing window; keep running in tray
                        IntPtr dummy = form.Handle;
                        Application.Run();
                    }
                    else
                    {
                        Application.Run(form);
                    }
                }
            }
            return 0;
        }

        private static int RunSelfTest(string outPath)
        {
            AttachConsole(-1);
            var sb = new StringBuilder();
            int passed = 0, failed = 0;

            Action<string, bool, string> check = (name, ok, detail) =>
            {
                if (ok)
                {
                    passed++;
                    sb.AppendLine("[PASS] " + name + " => " + detail);
                }
                else
                {
                    failed++;
                    sb.AppendLine("[FAIL] " + name + " => " + detail);
                }
            };

            var engine = new ZhuyinEngine();
            check("Dictionary loaded", engine.SingleCount >= 1300 && engine.PhraseCount >= 20000,
                string.Format("singles={0}, phrases={1}", engine.SingleCount, engine.PhraseCount));

            // 1. Full-string conversion tests (manual Ctrl+Alt+Z mode)
            var fullTests = new Tuple<string, string>[]
            {
                Tuple.Create("u 2842jo4u/ jp6xj04a83", "一大對英文亂碼"),
                Tuple.Create("u 2842jo u/ jp6xj04a83", "一大堆英文亂碼"),
                Tuple.Create("su3cl3", "你好"),
                Tuple.Create("gp6ak7", "什麼"),
                Tuple.Create("ji3283y42k7g6c.4", "我打字的時候"),
                Tuple.Create("ji3g45j/ jp6", "我是中文"),
                Tuple.Create("gj bj4z83", "輸入法"),
                Tuple.Create("fu, cj04", "切換"),
                Tuple.Create("j;4ru4", "忘記"),
                Tuple.Create("W96J0 284EK 284", "台灣大哥大"),
                Tuple.Create("SU3CL3", "你好"),
            };

            foreach (var tc in fullTests)
            {
                string zh, zy;
                bool ok = engine.TryConvertString(tc.Item1, out zh, out zy);
                // Note: user said exact homophone not required, so check ok && all Hanzi chars
                bool allChinese = ok && zh.Length > 0;
                for (int i = 0; i < zh.Length; i++)
                    if (zh[i] < 0x4E00 || zh[i] > 0x9FFF) allChinese = false;
                check("Convert '" + tc.Item1 + "'", allChinese,
                    string.Format("zy=[{0}] -> '{1}'", zy, zh));
            }

            // 2. Real-time streaming detection tests: Mode 0 (Instant Single-Syllable Mixed Mode - DEFAULT!)
            engine.MinTriggerChars = 0;
            var instantTriggerTests = new Tuple<string, string>[]
            {
                Tuple.Create("u.3", "有"),
                Tuple.Create("tj0 ", "穿"),
                Tuple.Create("h94", "蔡"),
                Tuple.Create("su3", "你"),
                Tuple.Create("cl3", "好"),
                Tuple.Create("ji3", "我"),
                Tuple.Create("fu06", "前"),
                Tuple.Create("hj/6", "從"),
                Tuple.Create("gp6", "什"),
                Tuple.Create("xj04", "亂"),
                Tuple.Create("a83", "碼"),
                Tuple.Create("2jo4", "對"),
                Tuple.Create("u 284", "一大"),
                Tuple.Create("u/ jp6", "英文"),
                Tuple.Create("hello u.3", "有"),
                Tuple.Create("gj tj ", "輸出"),
                Tuple.Create("2/32/3", "等等"),
                Tuple.Create("e; e; ", "剛剛"),
                Tuple.Create("c8 c8 ", "哈哈"),
                Tuple.Create("204g4", "但是"),
                Tuple.Create("u3ru/ ", "已經"),
                Tuple.Create("g4tj; ", "視窗"),
                Tuple.Create("(su3cl3", "你好"),
                Tuple.Create("!u.3", "有"),
                Tuple.Create("\"ji3", "我"),
            };

            foreach (var tc in instantTriggerTests)
            {
                engine.Reset();
                DetectionResult triggered = null;
                foreach (char c in tc.Item1)
                {
                    var r = engine.FeedChar(c);
                    if (r != null && r.ShouldTrigger) { triggered = r; break; }
                }
                bool ok = triggered != null && triggered.ChineseText.Length > 0;
                check("Instant Mode TRIGGER '" + tc.Item1 + "'", ok,
                    triggered != null
                        ? string.Format("raw='{0}' -> '{1}' ({2})", triggered.RawText, triggered.ChineseText, triggered.ZhuyinDisplay)
                        : "DID NOT TRIGGER");
            }

            // 2b. Mode 6 (6-char threshold including spaces)
            engine.MinTriggerChars = 6;
            var sixCharTests = new Tuple<string, string, string>[]
            {
                Tuple.Create("u 2842", "一大", "2"),
                Tuple.Create("fu06ru", "前", "ru"),
                Tuple.Create("hj/6c9", "從", "c9"),
                Tuple.Create("su3cl3", "你好", ""),
            };
            foreach (var tc in sixCharTests)
            {
                engine.Reset();
                DetectionResult triggered = null;
                foreach (char c in tc.Item1)
                {
                    var r = engine.FeedChar(c);
                    if (r != null && r.ShouldTrigger) { triggered = r; break; }
                }
                bool ok = triggered != null && triggered.PendingPartialRaw == tc.Item3 && triggered.RawText.Length == 6;
                check("6-Char Mode TRIGGER '" + tc.Item1 + "'", ok,
                    triggered != null
                        ? string.Format("raw='{0}' -> '{1}' + replay='{2}'", triggered.RawText, triggered.ChineseText, triggered.PendingPartialRaw)
                        : "DID NOT TRIGGER");
            }

            // 2c. Typo/no-space suffix recovery test (e.g. user's real LINE input "u22842jo4")
            engine.MinTriggerChars = 0;
            engine.Reset();
            DetectionResult typoRes = null;
            foreach (char c in "u22842jo4")
            {
                var r = engine.FeedChar(c);
                if (r != null && r.ShouldTrigger) { typoRes = r; break; }
            }
            check("Typo suffix recovery 'u22842jo4'", typoRes != null && typoRes.RawText == "2842jo4",
                typoRes != null ? string.Format("recovered '{0}' -> '{1}'", typoRes.RawText, typoRes.ChineseText) : "NULL");

            // 2c2. Typo prefix + 1st-tone syllable + short digit/symbol syllable (e.g. "bugu2jo 8 " -> 堆啊, "bugu2jo48 " -> 對啊)
            var prefixTailTests = new Tuple<string, string>[]
            {
                Tuple.Create("bugu2jo 8 ", "2jo 8 "),
                Tuple.Create("bugu2jo -4", "2jo -4"),
                Tuple.Create("bugu2jo48 ", "2jo48 "),
                Tuple.Create("bugu1j42jo ", "1j42jo "),
            };
            foreach (var tc in prefixTailTests)
            {
                engine.Reset();
                DetectionResult pr = null;
                foreach (char c in tc.Item1)
                {
                    var r = engine.FeedChar(c);
                    if (r != null && r.ShouldTrigger) { pr = r; break; }
                }
                check("Prefix-tail recovery '" + tc.Item1 + "'", pr != null && pr.RawText == tc.Item2,
                    pr != null ? string.Format("recovered '{0}' -> '{1}'", pr.RawText, pr.ChineseText) : "NULL");
            }

            // 2d. CapsLock accidental uppercase Zhuyin MUST trigger (strong mixed), while ALL-CAPS English MUST NOT!
            engine.MinTriggerChars = 0;
            var capsTriggerTests = new string[] { "W96J0 284EK 284", "WO6J0 284EK 284", "SU3CL3", "U.3", "TJ0 " };
            foreach (var cap in capsTriggerTests)
            {
                engine.Reset();
                DetectionResult capRes = null;
                foreach (char c in cap)
                {
                    var r = engine.FeedChar(c, true);
                    if (r != null && r.ShouldTrigger) { capRes = r; break; }
                }
                check("CapsLock TRIGGER '" + cap + "'", capRes != null && capRes.ChineseText.Length > 0,
                    capRes != null ? string.Format("raw='{0}' -> '{1}'", capRes.RawText, capRes.ChineseText) : "DID NOT TRIGGER");
            }

            var capsMustNotTrigger = new string[] { "API HTTP ", "AI UI UX ", "TODO FIX ", "GJ TJ ", "I WANNA GO TO SCHOOL " };
            foreach (var cap in capsMustNotTrigger)
            {
                engine.Reset();
                DetectionResult capRes = null;
                foreach (char c in cap)
                {
                    var r = engine.FeedChar(c, true);
                    if (r != null && r.ShouldTrigger) { capRes = r; break; }
                }
                check("CapsLock NO-TRIGGER '" + cap.Trim() + "'", capRes == null,
                    capRes == null ? "correctly ignored" : string.Format("FALSE POSITIVE: '{0}' -> '{1}'", capRes.RawText, capRes.ChineseText));
            }

            // 3. Real-time streaming negative tests in Instant Mode (MUST NOT trigger on English / numbers / chem / URLs / code!)
            var streamMustNotTrigger = new string[]
            {
                "284 ",
                "8404 ",
                "9404 ",
                "5404 ",
                "104504 ",
                "204503 ",
                "504503 ",
                "18494 ",
                "28404 ",
                "1/4 ",
                "2/3 ",
                "2.3 ",
                "5.4 ",
                "1; 2; ",
                "a; b; ",
                "c; d; ",
                "a. b. c. ",
                "var x = 1; ",
                "x86 ",
                "mp3 ",
                "mp4 ",
                "do mp4 ",
                "up mp4 ",
                "a mp3 ",
                "in x86 ",
                "foo / x86 ",
                "- do ",
                "- up ",
                "a1 b2 c3 d4 e5 f6 g7 h8 ",
                "s1 s2 s3 s4 s5 s6 s7 s8 ",
                "a8 b8 c8 d8 e8 f8 g8 h8 ",
                "1a 2b 3c 4d 5e 6f 7g 8h ",
                "so4 ",
                "h1 ",
                "h2 ",
                "h3 ",
                "g4 ",
                "v2 ",
                "h4ck ",
                "g4m3r ",
                "t4sk ",
                "y4h00 ",
                "I wanna go to school ",
                "Paul up ",
                "Test_u.3 ",
                "ID:su3 ",
                "ai ui ",
                "ai ui ux ",
                "co do ",
                "su do ",
                "jp au ",
                "ai jp ",
                "ji su ",
                "hello world ",
                "ethyl ",
                "apple orange banana ",
                "this is a test message ",
                "python function return value ",
                "https://github.com/user/repo ",
                "https://a.com?su3cl3 ",
                "https://youtu.be/g4u4m3 ",
                "youtu.be/g4u4m3 ",
                "bit.ly/su3cl3 ",
                "alice@su3cl3.com ",
                "user.su3cl3@gmail.com ",
                "user123@gmail.com ",
                "2026-12-11 16:30:00 ",
                "so do i ",
                "up to you ",
                "a b c d e ",
                "var x = 12345; ",
                "npm install --save react ",
                "c:/users/user/documents ",
                "ok go now ",
            };

            foreach (var input in streamMustNotTrigger)
            {
                engine.Reset();
                DetectionResult triggered = null;
                foreach (char c in input)
                {
                    var r = engine.FeedChar(c);
                    if (r != null && r.ShouldTrigger)
                    {
                        triggered = r;
                        break;
                    }
                }
                check("Stream NO-TRIGGER '" + input.Trim() + "'", triggered == null,
                    triggered == null ? "correctly ignored" : string.Format("FALSE POSITIVE: '{0}' -> '{1}'", triggered.RawText, triggered.ChineseText));
            }

            // 3b. Manual TryConvertString negative tests (URLs / emails / pure numbers / English MUST NOT convert)
            var manualMustNotConvert = new string[]
            {
                "https://www.google.com",
                "https://youtu.be/g4u4m3",
                "youtu.be/g4u4m3",
                "su3cl3@gmail.com",
                "I wanna go to school",
                "ai ui",
                "8404",
                "1/4",
                "2.3",
                "API TODO",
            };
            foreach (var input in manualMustNotConvert)
            {
                string zh, zy;
                bool ok = engine.TryConvertString(input, out zh, out zy);
                check("Manual NO-CONVERT '" + input + "'", !ok,
                    !ok ? "correctly ignored" : string.Format("FALSE POSITIVE: '{0}' -> '{1}'", input, zh));
            }

            // 4. Backspace synchronization test: type "su4" -> Backspace -> "3" => should become "su3" -> "你"!
            engine.MinTriggerChars = 0;
            engine.Reset();
            engine.FeedChar('s');
            engine.FeedChar('u');
            engine.FeedChar('f'); // wrong key, wait: 'f' invalidates; test 'u' -> BS -> 'u' -> '3'
            engine.Reset();
            engine.FeedChar('s');
            engine.FeedChar('j'); // typed ㄨ by mistake
            engine.OnBackspace(); // delete ㄨ
            engine.FeedChar('u'); // type ㄧ
            var bsRes = engine.FeedChar('3'); // ˇ -> 你!
            check("Backspace sync 'sj<BS>u3'", bsRes != null && bsRes.ChineseText == "你",
                bsRes != null ? string.Format("raw='{0}' -> '{1}'", bsRes.RawText, bsRes.ChineseText) : "NULL");

            // 4b. Backspace recovery after invalid typo key: "suf<BS>3" -> "你"!
            engine.Reset();
            engine.FeedChar('s');
            engine.FeedChar('u');
            engine.FeedChar('f'); // invalidates token
            engine.OnBackspace(); // erases typo 'f', should recover valid prefix 'su'!
            var bsRecoverRes = engine.FeedChar('3');
            check("Backspace typo recovery 'suf<BS>3'", bsRecoverRes != null && bsRecoverRes.ChineseText == "你",
                bsRecoverRes != null ? string.Format("raw='{0}' -> '{1}'", bsRecoverRes.RawText, bsRecoverRes.ChineseText) : "NULL");

            // 5. AutoUpdater version comparison & asset selection tests
            check("AutoUpdater IsNewer 1.1.0 > 1.0.0", AutoUpdater.IsNewer("v1.1.0", "1.0.0"), "true");
            check("AutoUpdater IsNewer 1.0.0 == 1.0.0", !AutoUpdater.IsNewer("v1.0.0", "1.0.0"), "false");
            check("AutoUpdater IsNewer 0.9.9 < 1.0.0", !AutoUpdater.IsNewer("0.9.9", "1.0.0"), "false");
            var fakeAssets = new System.Collections.ArrayList
            {
                new Dictionary<string, object> { { "name", "ZhuyinAutoFix-v1.1.0-win.zip" }, { "browser_download_url", "https://example.com/a.zip" } },
                new Dictionary<string, object> { { "name", "ZhuyinAutoFix.exe" }, { "browser_download_url", "https://example.com/ZhuyinAutoFix.exe" } }
            };
            var picked = AutoUpdater.ChooseBestAsset(fakeAssets);
            check("AutoUpdater ChooseBestAsset (ArrayList) prefers exe", picked != null && picked["name"].ToString() == "ZhuyinAutoFix.exe",
                picked != null ? picked["name"].ToString() : "NULL");

            // 6. TSF Target IME detection & tray indicator parsing checks (read-only)
            bool hasAsus = Win32Ime.IsAsusSmartInputInstalled();
            string asusLabel = Win32Ime.FormatTargetPreference(TargetImePreference.AsusSmartInput);
            string msLabel = Win32Ime.FormatTargetPreference(TargetImePreference.MicrosoftBopomofo);
            check("TargetImePreference formatting", !string.IsNullOrEmpty(asusLabel) && msLabel == "微軟注音",
                string.Format("hasAsus={0}, asusLabel='{1}', msLabel='{2}'", hasAsus, asusLabel, msLabel));

            bool tAsus1, tMix1, tEng1, tAsus2, tMix2, tEng2, tAsus3, tMix3, tEng3, tAsus4, tMix4, tEng4, tAsus5, tMix5, tEng5;
            string tLbl1, tLbl2, tLbl3, tLbl4, tLbl5;
            Win32Ime.ParseTrayIndicatorText(
                "系統匣輸入指示器 繁體中文 (台灣) 華碩智慧輸入法 要切換輸入方式",
                "系統匣輸入指示器 英文模式 滑鼠右鍵查看更多選項",
                out tAsus1, out tMix1, out tEng1, out tLbl1);
            Win32Ime.ParseTrayIndicatorText(
                "系統匣輸入指示器 繁體中文 (台灣) 華碩智慧輸入法 要切換輸入方式",
                "系統匣輸入指示器 注音/英文混合模式 滑鼠右鍵查看更多選項",
                out tAsus2, out tMix2, out tEng2, out tLbl2);
            Win32Ime.ParseTrayIndicatorText(
                "系統匣輸入指示器 繁體中文 (台灣) 華碩智慧輸入法 要切換輸入方式",
                "系統匣輸入指示器 Bopomofo/English hybrid mode Right click for more options",
                out tAsus3, out tMix3, out tEng3, out tLbl3);
            Win32Ime.ParseTrayIndicatorText(
                "系統匣輸入指示器 繁體中文 (台灣) 華碩智慧輸入法 要切換輸入方式",
                "系統匣輸入指示器 English mode Right click for more options",
                out tAsus4, out tMix4, out tEng4, out tLbl4);
            Win32Ime.ParseTrayIndicatorText(
                "系統匣輸入指示器 繁體中文 (台灣) 微軟注音 要切換輸入方式",
                "系統匣輸入指示器 英文模式 滑鼠右鍵查看更多選項",
                out tAsus5, out tMix5, out tEng5, out tLbl5);
            check("Tray indicator parser (ASUS & MS Bopomofo English vs Hybrid)",
                tAsus1 && tEng1 && !tMix1 &&
                tAsus2 && tMix2 && !tEng2 &&
                tAsus3 && tMix3 && !tEng3 &&
                tAsus4 && tEng4 && !tMix4 &&
                !tAsus5 && tEng5 && !tMix5 && tLbl5 == "微軟注音(英)",
                string.Format("zhEng='{0}', zhMix='{1}', enHybrid='{2}', enEng='{3}', msEng='{4}'", tLbl1, tLbl2, tLbl3, tLbl4, tLbl5));

            sb.AppendLine(string.Format("=== SUMMARY: {0} passed, {1} failed ===", passed, failed));

            string report = sb.ToString();
            if (!string.IsNullOrEmpty(outPath))
                File.WriteAllText(outPath, report, Encoding.UTF8);
            Console.Write(report);

            return failed == 0 ? 0 : 1;
        }
    }
}
