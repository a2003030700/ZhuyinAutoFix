using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace ZhuyinAutoFix
{
    public enum ImeState
    {
        Unknown,
        ChineseMode,
        EnglishMode
    }

    public enum ImeSwitchFallback
    {
        AutoDetect,
        RightShift,
        LeftShift,
        CtrlSpace,
        ApiOnly
    }

    public enum TargetImePreference
    {
        AsusSmartInput,
        MicrosoftBopomofo,
        CurrentZhTwIme
    }

    public static class Win32Ime
    {
        public static readonly UIntPtr MagicExtraInfo = (UIntPtr)0x5A485559UL; // "ZHUY"

        private const uint WM_IME_CONTROL = 0x0283;
        private const uint WM_INPUTLANGCHANGEREQUEST = 0x0050;
        private const int IMC_GETCONVERSIONMODE = 0x0001;
        private const int IMC_SETCONVERSIONMODE = 0x0002;
        private const int IMC_GETOPENSTATUS = 0x0005;
        private const int IMC_SETOPENSTATUS = 0x0006;

        private const int IME_CMODE_NATIVE = 0x0001;
        private const uint SMTO_ABORTIFHUNG = 0x0002;
        private const uint EM_GETPASSWORDCHAR = 0x00D2;
        private const int QUNS_BUSY = 2;
        private const int QUNS_RUNNING_D3D_FULL_SCREEN = 3;

        private const int INPUT_KEYBOARD = 1;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint KEYEVENTF_UNICODE = 0x0004;
        private const uint KEYEVENTF_SCANCODE = 0x0008;

        public const ushort VK_BACK = 0x08;
        public const ushort VK_SHIFT = 0x10;
        public const ushort VK_CONTROL = 0x11;
        public const ushort VK_MENU = 0x12;
        public const ushort VK_CAPITAL = 0x14;
        public const ushort VK_SPACE = 0x20;
        public const ushort VK_LSHIFT = 0xA0;
        public const ushort VK_RSHIFT = 0xA1;
        public const ushort VK_LCONTROL = 0xA2;
        public const ushort VK_RCONTROL = 0xA3;
        public const ushort VK_LMENU = 0xA4;
        public const ushort VK_RMENU = 0xA5;

        private static string _lastWorkingAutoMethod = null;
        private static bool? _asusInstalledCache = null;

        private const uint TF_PROFILETYPE_INPUTPROCESSOR = 1;
        private const uint TF_IPPMF_FORSESSION = 0x20000000;
        private const uint TF_IPPMF_DONTCARECURRENTINPUTLANGUAGE = 0x00000004;
        private const uint TF_IPP_FLAG_ENABLED = 0x00000002;

        private static readonly Guid GUID_TFCAT_TIP_KEYBOARD = new Guid("34745C63-B2F0-4784-8B67-5E12C8701A31");
        private static readonly Guid CLSID_ASUS_SMART_INPUT = new Guid("D9012138-88BF-46F4-B599-E69D8BA2FED6");
        private static readonly Guid PROFILE_ASUS_SMART_INPUT = new Guid("2939307A-285F-47F9-B909-8089DF8A7FDD");
        private static readonly Guid CLSID_MS_BOPOMOFO = new Guid("B115690A-EA02-48D5-A231-E3578D2FDF80");
        private static readonly Guid PROFILE_MS_BOPOMOFO = new Guid("B2F9C502-1742-11D4-9790-0080C882687E");

        [StructLayout(LayoutKind.Sequential)]
        private struct TF_INPUTPROCESSORPROFILE
        {
            public uint dwProfileType;
            public ushort langid;
            public Guid clsid;
            public Guid guidProfile;
            public Guid catid;
            public IntPtr hklSubstitute;
            public uint dwCaps;
            public IntPtr hkl;
            public uint dwFlags;
        }

        [ComImport, Guid("71C6E74D-0F28-11D8-A82A-00065B84435C"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IEnumTfInputProcessorProfiles
        {
            void Clone(out IEnumTfInputProcessorProfiles ppEnum);
            [PreserveSig]
            int Next(uint ulCount, [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] TF_INPUTPROCESSORPROFILE[] pProfile, out uint pcFetch);
            void Reset();
            void Skip(uint ulCount);
        }

        [ComImport, Guid("71C6E74C-0F28-11D8-A82A-00065B84435C"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ITfInputProcessorProfileMgr
        {
            [PreserveSig] int ActivateProfile(uint dwProfileType, ushort langid, ref Guid clsid, ref Guid guidProfile, IntPtr hkl, uint dwFlags);
            [PreserveSig] int DeactivateProfile(uint dwProfileType, ushort langid, ref Guid clsid, ref Guid guidProfile, IntPtr hkl, uint dwFlags);
            [PreserveSig] int GetProfile(uint dwProfileType, ushort langid, ref Guid clsid, ref Guid guidProfile, IntPtr hkl, out TF_INPUTPROCESSORPROFILE pProfile);
            [PreserveSig] int EnumProfiles(ushort langid, out IEnumTfInputProcessorProfiles ppEnum);
            [PreserveSig] int ReleaseInputProcessor(ref Guid rclsid, uint dwFlags);
            [PreserveSig] int RegisterProfile(ref Guid rclsid, ushort langid, ref Guid guidProfile, string pchDesc, uint cchDesc, string pchIconFile, uint cchFile, uint uIconIndex, IntPtr hklsubstitute, uint dwPreferredLayout, bool bEnabledByDefault, uint dwFlags);
            [PreserveSig] int UnregisterProfile(ref Guid rclsid, ushort langid, ref Guid guidProfile, uint dwFlags);
            [PreserveSig] int GetActiveProfile(ref Guid catid, out TF_INPUTPROCESSORPROFILE pProfile);
        }

        [DllImport("msctf.dll")]
        private static extern int TF_CreateInputProcessorProfiles(out IntPtr ppipr);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct GUITHREADINFO
        {
            public int cbSize;
            public uint flags;
            public IntPtr hwndActive;
            public IntPtr hwndFocus;
            public IntPtr hwndCapture;
            public IntPtr hwndMenuOwner;
            public IntPtr hwndMoveSize;
            public IntPtr hwndCaret;
            public RECT rcCaret;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public UIntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public UIntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HARDWAREINPUT
        {
            public uint uMsg;
            public ushort wParamL;
            public ushort wParamH;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct INPUTUNION
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
            [FieldOffset(0)] public HARDWAREINPUT hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public int type;
            public INPUTUNION u;
        }

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

        [DllImport("user32.dll")]
        private static extern bool GetGUIThreadInfo(uint idThread, ref GUITHREADINFO lpgui);

        [DllImport("user32.dll")]
        private static extern IntPtr GetKeyboardLayout(uint idThread);

        [DllImport("user32.dll")]
        private static extern int GetKeyboardLayoutList(int nBuff, [Out] IntPtr[] lpList);

        [DllImport("imm32.dll")]
        private static extern IntPtr ImmGetDefaultIMEWnd(IntPtr hWnd);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SendMessageTimeout(
            IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam,
            uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll")]
        public static extern short GetKeyState(int nVirtKey);

        [DllImport("user32.dll")]
        public static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        private static extern uint MapVirtualKey(uint uCode, uint uMapType);

        [DllImport("shell32.dll")]
        private static extern int SHQueryUserNotificationState(out int pquns);

        public static bool IsFullscreenAppActive()
        {
            try
            {
                int state;
                // ONLY treat true D3D exclusive fullscreen (3) as a fullscreen game.
                // Do NOT block on QUNS_BUSY (2), because Windows 11 returns QUNS_BUSY during
                // Modern Standby wake/unlock transitions, Focus Assist, or borderless windows!
                if (SHQueryUserNotificationState(out state) == 0)
                    return state == QUNS_RUNNING_D3D_FULL_SCREEN;
            }
            catch { }
            return false;
        }

        public static bool IsFocusedPasswordField()
        {
            try
            {
                IntPtr focus = GetFocusedControlHandle();
                if (focus == IntPtr.Zero) return false;
                IntPtr res;
                IntPtr ok = SendMessageTimeout(focus, EM_GETPASSWORDCHAR, IntPtr.Zero, IntPtr.Zero, SMTO_ABORTIFHUNG, 25, out res);
                return ok != IntPtr.Zero && res != IntPtr.Zero;
            }
            catch { return false; }
        }

        public static bool TurnOffCapsLockIfOn()
        {
            if (!IsCapsLockOn()) return false;
            ushort scan = (ushort)MapVirtualKey(VK_CAPITAL, 0);
            SendVkTapCleanHuman(VK_CAPITAL, scan);
            Thread.Sleep(25);
            return !IsCapsLockOn();
        }

        public static bool IsKeyDown(int vk)
        {
            return (GetAsyncKeyState(vk) & 0x8000) != 0;
        }

        public static bool IsCapsLockOn()
        {
            return (GetKeyState(VK_CAPITAL) & 0x0001) != 0;
        }

        public static IntPtr GetFocusedControlHandle()
        {
            IntPtr fg, focus, hkl;
            uint tid;
            if (!GetTargetWindowInfo(out fg, out focus, out tid, out hkl))
                return IntPtr.Zero;
            return focus;
        }

        private static bool GetTargetWindowInfo(out IntPtr fg, out IntPtr focus, out uint tid, out IntPtr hkl)
        {
            fg = GetForegroundWindow();
            focus = fg;
            tid = 0;
            hkl = IntPtr.Zero;
            if (fg == IntPtr.Zero) return false;

            uint pid;
            tid = GetWindowThreadProcessId(fg, out pid);
            if (tid == 0) return false;

            var gti = new GUITHREADINFO { cbSize = Marshal.SizeOf(typeof(GUITHREADINFO)) };
            if (GetGUIThreadInfo(tid, ref gti) && gti.hwndFocus != IntPtr.Zero)
                focus = gti.hwndFocus;

            hkl = GetKeyboardLayout(tid);
            return true;
        }

        private static bool QueryImeOpenAndConv(IntPtr fg, IntPtr focus, out bool open, out long conv, out bool ok)
        {
            open = false;
            conv = 0;
            ok = false;
            IntPtr imeWnd = ImmGetDefaultIMEWnd(focus);
            if (imeWnd == IntPtr.Zero) imeWnd = ImmGetDefaultIMEWnd(fg);
            if (imeWnd == IntPtr.Zero) return false;

            IntPtr openStatus, convMode;
            IntPtr r1 = SendMessageTimeout(imeWnd, WM_IME_CONTROL, (IntPtr)IMC_GETOPENSTATUS, IntPtr.Zero, SMTO_ABORTIFHUNG, 65, out openStatus);
            IntPtr r2 = SendMessageTimeout(imeWnd, WM_IME_CONTROL, (IntPtr)IMC_GETCONVERSIONMODE, IntPtr.Zero, SMTO_ABORTIFHUNG, 65, out convMode);
            if (r1 == IntPtr.Zero && r2 == IntPtr.Zero) return false;

            open = openStatus != IntPtr.Zero;
            conv = convMode.ToInt64();
            ok = true;
            return true;
        }

        public static void ClearTsfCache()
        {
            _asusInstalledCache = null;
        }

        private static T RunInSta<T>(Func<T> func, T fallback)
        {
            if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
            {
                try { return func(); } catch { return fallback; }
            }

            T result = fallback;
            var t = new Thread(() =>
            {
                try { result = func(); } catch { }
            });
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join(450);
            return result;
        }

        public static bool IsAsusSmartInputInstalled()
        {
            if (_asusInstalledCache.HasValue)
                return _asusInstalledCache.Value;

            bool found = RunInSta(() =>
            {
                IntPtr ptr = IntPtr.Zero;
                try
                {
                    if (TF_CreateInputProcessorProfiles(out ptr) == 0 && ptr != IntPtr.Zero)
                    {
                        var mgr = (ITfInputProcessorProfileMgr)Marshal.GetObjectForIUnknown(ptr);
                        IEnumTfInputProcessorProfiles en;
                        if (mgr.EnumProfiles(0x0404, out en) == 0 && en != null)
                        {
                            var buf = new TF_INPUTPROCESSORPROFILE[1];
                            uint fetched;
                            while (en.Next(1, buf, out fetched) == 0 && fetched == 1)
                            {
                                if (buf[0].clsid == CLSID_ASUS_SMART_INPUT && (buf[0].dwFlags & TF_IPP_FLAG_ENABLED) != 0)
                                    return true;
                            }
                        }
                    }
                }
                finally
                {
                    if (ptr != IntPtr.Zero) Marshal.Release(ptr);
                }

                try
                {
                    using (RegistryKey key = Registry.LocalMachine.OpenSubKey(
                        @"SOFTWARE\Microsoft\CTF\TIP\{D9012138-88BF-46F4-B599-E69D8BA2FED6}\LanguageProfile\0x00000404\{2939307A-285F-47F9-B909-8089DF8A7FDD}", false))
                    {
                        if (key != null)
                        {
                            object enVal = key.GetValue("Enable");
                            if (enVal == null || Convert.ToInt32(enVal) != 0)
                                return true;
                        }
                    }
                }
                catch { }
                return false;
            }, false);

            _asusInstalledCache = found;
            return found;
        }

        public static bool ActivateTsfProfile(Guid clsid, Guid profile, ushort langId)
        {
            return RunInSta(() =>
            {
                IntPtr ptr = IntPtr.Zero;
                try
                {
                    if (TF_CreateInputProcessorProfiles(out ptr) != 0 || ptr == IntPtr.Zero)
                        return false;
                    var mgr = (ITfInputProcessorProfileMgr)Marshal.GetObjectForIUnknown(ptr);
                    Guid c = clsid;
                    Guid p = profile;
                    int hr = mgr.ActivateProfile(
                        TF_PROFILETYPE_INPUTPROCESSOR,
                        langId,
                        ref c,
                        ref p,
                        IntPtr.Zero,
                        TF_IPPMF_FORSESSION | TF_IPPMF_DONTCARECURRENTINPUTLANGUAGE);
                    return hr == 0;
                }
                finally
                {
                    if (ptr != IntPtr.Zero) Marshal.Release(ptr);
                }
            }, false);
        }

        private static bool TrySetImeOpenAndNative(IntPtr fg, IntPtr focus, bool openStatus)
        {
            IntPtr imeWnd = ImmGetDefaultIMEWnd(focus);
            if (imeWnd == IntPtr.Zero) imeWnd = ImmGetDefaultIMEWnd(fg);
            if (imeWnd == IntPtr.Zero) return false;

            IntPtr tmp;
            IntPtr rOpen = SendMessageTimeout(imeWnd, WM_IME_CONTROL, (IntPtr)IMC_SETOPENSTATUS, (IntPtr)(openStatus ? 1 : 0), SMTO_ABORTIFHUNG, 65, out tmp);
            if (openStatus)
            {
                IntPtr convMode = IntPtr.Zero;
                SendMessageTimeout(imeWnd, WM_IME_CONTROL, (IntPtr)IMC_GETCONVERSIONMODE, IntPtr.Zero, SMTO_ABORTIFHUNG, 65, out convMode);
                long newConv = convMode.ToInt64() | IME_CMODE_NATIVE;
                SendMessageTimeout(imeWnd, WM_IME_CONTROL, (IntPtr)IMC_SETCONVERSIONMODE, (IntPtr)newConv, SMTO_ABORTIFHUNG, 65, out tmp);
            }
            return rOpen != IntPtr.Zero;
        }

        public static string FormatTargetPreference(TargetImePreference target)
        {
            switch (target)
            {
                case TargetImePreference.AsusSmartInput:
                    return IsAsusSmartInputInstalled() ? "華碩中英混合" : "微軟注音(未裝華碩)";
                case TargetImePreference.MicrosoftBopomofo:
                    return "微軟注音";
                default:
                    return "目前繁中IME";
            }
        }

        public static string GetImeDiagnosticSummary()
        {
            return GetImeDiagnosticSummary(TargetImePreference.CurrentZhTwIme);
        }

        public static string GetImeDiagnosticSummary(TargetImePreference target)
        {
            IntPtr fg, focus, hkl;
            uint tid;
            if (!GetTargetWindowInfo(out fg, out focus, out tid, out hkl))
                return "無作用中視窗";

            int langId = (int)(hkl.ToInt64() & 0xFFFF);
            bool open, ok;
            long conv;
            QueryImeOpenAndConv(fg, focus, out open, out conv, out ok);
            ImeState state = GetForegroundImeState();
            return string.Format("IME：{0} | Lang=0x{1:X4} | Open={2} | Conv=0x{3:X} | 目標={4}",
                state == ImeState.ChineseMode ? "中文/混合" : (state == ImeState.EnglishMode ? "英數模式" : "未知"),
                langId, open ? 1 : 0, conv, FormatTargetPreference(target));
        }

        public static ImeState GetForegroundImeState()
        {
            IntPtr fg, focus, hkl;
            uint tid;
            if (!GetTargetWindowInfo(out fg, out focus, out tid, out hkl))
                return ImeState.Unknown;

            int langId = (int)(hkl.ToInt64() & 0xFFFF);
            if (langId != 0x0404)
                return ImeState.EnglishMode;

            bool open, ok;
            long conv;
            if (!QueryImeOpenAndConv(fg, focus, out open, out conv, out ok) || !ok)
                return ImeState.Unknown;

            bool isNative = (conv & IME_CMODE_NATIVE) != 0;
            return (open && isNative) ? ImeState.ChineseMode : ImeState.EnglishMode;
        }

        private static string FormatMethodName(string method)
        {
            switch (method)
            {
                case "LSHIFT_SCAN": return "左Shift";
                case "RSHIFT_SCAN": return "右Shift";
                case "RSHIFT_VK": return "右Shift(VK)";
                case "VK_SHIFT_GEN": return "Shift";
                case "CTRL_SPACE": return "Ctrl+Space";
                case "API": return "Win32 API";
                case "HKL": return "語系切換";
                default: return method;
            }
        }

        /// <summary>
        /// Switches the active window back to Traditional Chinese (zh-TW) target IME.
        /// Supports directly activating ASUS Smart Input (Zhuyin+English mixed mode) or Microsoft Bopomofo via TSF.
        /// </summary>
        public static bool SwitchToChinese(ImeSwitchFallback mode, out string methodUsed)
        {
            return SwitchToChinese(mode, TargetImePreference.CurrentZhTwIme, out methodUsed);
        }

        public static bool SwitchToChinese(ImeSwitchFallback mode, TargetImePreference target, out string methodUsed)
        {
            methodUsed = "";

            IntPtr fg, focus, hkl;
            uint tid;
            if (!GetTargetWindowInfo(out fg, out focus, out tid, out hkl))
                return false;

            // Preferred path: ASUS Smart Input (注音英文混合模式 = ASUS TIP + Open=1 + Native)
            if (target == TargetImePreference.AsusSmartInput && IsAsusSmartInputInstalled())
            {
                return SwitchToAsusMixedMode(mode, out methodUsed);
            }

            // Explicit Microsoft Bopomofo target: activate MS Bopomofo TIP first via TSF
            if (target == TargetImePreference.MicrosoftBopomofo)
            {
                ReleaseModifiers();
                Thread.Sleep(20);
                ActivateTsfProfile(CLSID_MS_BOPOMOFO, PROFILE_MS_BOPOMOFO, 0x0404);
                Thread.Sleep(55);
                if (GetForegroundImeState() == ImeState.ChineseMode)
                {
                    methodUsed = "微軟注音";
                    return true;
                }
            }

            if (GetForegroundImeState() == ImeState.ChineseMode)
            {
                methodUsed = "已是中文";
                return true;
            }

            if (!GetTargetWindowInfo(out fg, out focus, out tid, out hkl))
                return false;

            int langId = (int)(hkl.ToInt64() & 0xFFFF);

            // 1) Non-zh-TW keyboard layout -> switch to zh-TW first
            if (langId != 0x0404)
            {
                IntPtr zhHkl = FindZhTwHkl();
                if (zhHkl != IntPtr.Zero)
                {
                    PostMessage(focus, WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, zhHkl);
                    if (focus != fg)
                        PostMessage(fg, WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, zhHkl);
                    Thread.Sleep(70);
                    if (GetForegroundImeState() == ImeState.ChineseMode)
                    {
                        methodUsed = FormatMethodName("HKL");
                        return true;
                    }
                }
            }

            if (mode == ImeSwitchFallback.ApiOnly)
            {
                bool okApi = TryLegacyImmSwitch(fg, focus);
                methodUsed = okApi ? FormatMethodName("API") : "";
                return okApi;
            }

            // Release any held modifiers cleanly
            ReleaseModifiers();
            Thread.Sleep(25);

            // Check if IME itself is closed (Open=0)
            bool open, ok;
            long conv;
            GetTargetWindowInfo(out fg, out focus, out tid, out hkl);
            QueryImeOpenAndConv(fg, focus, out open, out conv, out ok);
            if (ok && !open)
            {
                SendKeyChordHuman(VK_LCONTROL, VK_SPACE);
                if (WaitForChineseMode(140))
                {
                    methodUsed = FormatMethodName("CTRL_SPACE");
                    return true;
                }
            }

            // Build candidate methods in priority order
            var methods = new List<string>();
            if (mode == ImeSwitchFallback.RightShift)
            {
                methods.Add("RSHIFT_SCAN");
            }
            else if (mode == ImeSwitchFallback.LeftShift)
            {
                methods.Add("LSHIFT_SCAN");
            }
            else if (mode == ImeSwitchFallback.CtrlSpace)
            {
                methods.Add("CTRL_SPACE");
            }
            else // AutoDetect: try last proven method first, then probe all TSF toggle keys cleanly!
            {
                if (!string.IsNullOrEmpty(_lastWorkingAutoMethod))
                    methods.Add(_lastWorkingAutoMethod);

                // In Windows 11 IMETC, Left Shift Usage=0x0 / Right Shift Usage=0x1 can mean
                // either one is active depending on build/settings, so probe BOTH cleanly!
                AddUnique(methods, "RSHIFT_SCAN");
                AddUnique(methods, "LSHIFT_SCAN");
                AddUnique(methods, "RSHIFT_VK");
                AddUnique(methods, "VK_SHIFT_GEN");
                AddUnique(methods, "CTRL_SPACE");
            }

            for (int i = 0; i < methods.Count; i++)
            {
                string m = methods[i];
                ExecuteToggleMethod(m);

                if (WaitForChineseMode(150))
                {
                    if (mode == ImeSwitchFallback.AutoDetect)
                        _lastWorkingAutoMethod = m;
                    methodUsed = FormatMethodName(m);
                    return true;
                }
            }

            return false;
        }

        private static bool SwitchToAsusMixedMode(ImeSwitchFallback mode, out string methodUsed)
        {
            methodUsed = "";
            ReleaseModifiers();
            Thread.Sleep(20);

            // Step 1: Always activate ASUS Smart Input TIP via TSF session-wide API.
            // This recovers cleanly from EN-US (0x0409), Microsoft Bopomofo, or any other layout!
            ActivateTsfProfile(CLSID_ASUS_SMART_INPUT, PROFILE_ASUS_SMART_INPUT, 0x0404);
            Thread.Sleep(60);

            IntPtr fg, focus, hkl;
            uint tid;
            if (!GetTargetWindowInfo(out fg, out focus, out tid, out hkl))
                return false;

            // Step 2: If foreground layout is still not 0x0404, nudge via WM_INPUTLANGCHANGEREQUEST then re-activate ASUS TIP
            int langId = (int)(hkl.ToInt64() & 0xFFFF);
            if (langId != 0x0404)
            {
                IntPtr zhHkl = FindZhTwHkl();
                if (zhHkl != IntPtr.Zero)
                {
                    PostMessage(focus, WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, zhHkl);
                    if (focus != fg)
                        PostMessage(fg, WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, zhHkl);
                    Thread.Sleep(55);
                    ActivateTsfProfile(CLSID_ASUS_SMART_INPUT, PROFILE_ASUS_SMART_INPUT, 0x0404);
                    Thread.Sleep(55);
                }
            }

            // Step 3: Ensure ASUS Smart Input is in Zhuyin+English Mixed Mode (Open=1, Native=1).
            // If user accidentally tapped Shift into ASUS English mode (Open=0), IMC_SETOPENSTATUS=1 restores it immediately!
            if (GetForegroundImeState() == ImeState.ChineseMode)
            {
                methodUsed = "華碩中英混合";
                return true;
            }

            GetTargetWindowInfo(out fg, out focus, out tid, out hkl);
            TrySetImeOpenAndNative(fg, focus, true);
            if (WaitForChineseMode(130))
            {
                methodUsed = "華碩中英混合";
                return true;
            }

            if (mode == ImeSwitchFallback.ApiOnly)
                return false;

            // Fallback 1: Ctrl+Space (verified to toggle ASUS Smart Input Open=0 <-> Open=1)
            SendKeyChordHuman(VK_LCONTROL, VK_SPACE);
            if (WaitForChineseMode(150))
            {
                methodUsed = "華碩中英混合(Ctrl+Space)";
                return true;
            }

            // Fallback 2: Shift tap
            ExecuteToggleMethod(mode == ImeSwitchFallback.LeftShift ? "LSHIFT_SCAN" : "RSHIFT_SCAN");
            if (WaitForChineseMode(150))
            {
                methodUsed = "華碩中英混合(Shift)";
                return true;
            }

            return false;
        }

        private static void AddUnique(List<string> list, string item)
        {
            if (!list.Contains(item)) list.Add(item);
        }

        private static void ExecuteToggleMethod(string method)
        {
            switch (method)
            {
                case "LSHIFT_SCAN":
                    SendScanCodeTapHuman(0x2A); // Hardware Left Shift scancode
                    break;
                case "RSHIFT_SCAN":
                    SendScanCodeTapHuman(0x36); // Hardware Right Shift scancode
                    break;
                case "RSHIFT_VK":
                    SendVkTapCleanHuman(VK_RSHIFT, 0x36);
                    break;
                case "VK_SHIFT_GEN":
                    SendVkTapCleanHuman(VK_SHIFT, 0x2A);
                    break;
                case "CTRL_SPACE":
                    SendKeyChordHuman(VK_LCONTROL, VK_SPACE);
                    break;
            }
        }

        private static bool WaitForChineseMode(int maxMs)
        {
            int waited = 0;
            while (waited < maxMs)
            {
                Thread.Sleep(25);
                waited += 25;
                if (GetForegroundImeState() == ImeState.ChineseMode)
                    return true;
            }
            return false;
        }

        private static bool TryLegacyImmSwitch(IntPtr fg, IntPtr focus)
        {
            IntPtr imeWnd = ImmGetDefaultIMEWnd(focus);
            if (imeWnd == IntPtr.Zero) imeWnd = ImmGetDefaultIMEWnd(fg);
            if (imeWnd == IntPtr.Zero) return false;

            IntPtr convMode = IntPtr.Zero;
            IntPtr tmp;
            SendMessageTimeout(imeWnd, WM_IME_CONTROL, (IntPtr)IMC_GETCONVERSIONMODE, IntPtr.Zero, SMTO_ABORTIFHUNG, 50, out convMode);
            long newConv = convMode.ToInt64() | IME_CMODE_NATIVE;
            SendMessageTimeout(imeWnd, WM_IME_CONTROL, (IntPtr)IMC_SETOPENSTATUS, (IntPtr)1, SMTO_ABORTIFHUNG, 50, out tmp);
            SendMessageTimeout(imeWnd, WM_IME_CONTROL, (IntPtr)IMC_SETCONVERSIONMODE, (IntPtr)newConv, SMTO_ABORTIFHUNG, 50, out tmp);
            Thread.Sleep(40);
            return GetForegroundImeState() == ImeState.ChineseMode;
        }

        public static void SwitchToEnglish(ImeSwitchFallback mode)
        {
            SwitchToEnglish(mode, TargetImePreference.CurrentZhTwIme);
        }

        public static void SwitchToEnglish(ImeSwitchFallback mode, TargetImePreference target)
        {
            if (GetForegroundImeState() == ImeState.EnglishMode)
                return;

            ReleaseModifiers();
            Thread.Sleep(20);

            if (target == TargetImePreference.AsusSmartInput && IsAsusSmartInputInstalled())
            {
                IntPtr fg, focus, hkl;
                uint tid;
                if (GetTargetWindowInfo(out fg, out focus, out tid, out hkl))
                {
                    TrySetImeOpenAndNative(fg, focus, false);
                    Thread.Sleep(60);
                    if (GetForegroundImeState() == ImeState.EnglishMode)
                        return;
                }
                ExecuteToggleMethod("CTRL_SPACE");
                Thread.Sleep(60);
                return;
            }

            if (mode == ImeSwitchFallback.RightShift)
                ExecuteToggleMethod("RSHIFT_SCAN");
            else if (mode == ImeSwitchFallback.LeftShift)
                ExecuteToggleMethod("LSHIFT_SCAN");
            else if (mode == ImeSwitchFallback.CtrlSpace)
                ExecuteToggleMethod("CTRL_SPACE");
            else if (!string.IsNullOrEmpty(_lastWorkingAutoMethod))
                ExecuteToggleMethod(_lastWorkingAutoMethod);
            else
            {
                ExecuteToggleMethod("LSHIFT_SCAN");
                Thread.Sleep(80);
                if (GetForegroundImeState() == ImeState.ChineseMode)
                    ExecuteToggleMethod("RSHIFT_SCAN");
            }
            Thread.Sleep(60);
        }

        private static IntPtr FindZhTwHkl()
        {
            int count = GetKeyboardLayoutList(0, null);
            if (count <= 0) return IntPtr.Zero;
            IntPtr[] list = new IntPtr[count];
            GetKeyboardLayoutList(count, list);
            for (int i = 0; i < list.Length; i++)
            {
                if (((int)(list[i].ToInt64() & 0xFFFF)) == 0x0404)
                    return list[i];
            }
            return IntPtr.Zero;
        }

        public static void SendBackspaces(int count)
        {
            if (count <= 0) return;
            INPUT[] inputs = new INPUT[count * 2];
            ushort scan = (ushort)MapVirtualKey(VK_BACK, 0);
            for (int i = 0; i < count; i++)
            {
                inputs[i * 2] = CreateVkInput(VK_BACK, scan, false, MagicExtraInfo);
                inputs[i * 2 + 1] = CreateVkInput(VK_BACK, scan, true, MagicExtraInfo);
            }
            SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT)));
        }

        public static void SendUnicodeString(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            var list = new List<INPUT>(text.Length * 2);
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                list.Add(new INPUT
                {
                    type = INPUT_KEYBOARD,
                    u = new INPUTUNION
                    {
                        ki = new KEYBDINPUT
                        {
                            wVk = 0,
                            wScan = ch,
                            dwFlags = KEYEVENTF_UNICODE,
                            time = 0,
                            dwExtraInfo = MagicExtraInfo
                        }
                    }
                });
                list.Add(new INPUT
                {
                    type = INPUT_KEYBOARD,
                    u = new INPUTUNION
                    {
                        ki = new KEYBDINPUT
                        {
                            wVk = 0,
                            wScan = ch,
                            dwFlags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP,
                            time = 0,
                            dwExtraInfo = MagicExtraInfo
                        }
                    }
                });
            }
            SendInput((uint)list.Count, list.ToArray(), Marshal.SizeOf(typeof(INPUT)));
        }

        /// <summary>
        /// Sends a pure hardware-scancode key tap (identical to a physical keyboard press for TSF!).
        /// Left Shift = 0x2A, Right Shift = 0x36.
        /// </summary>
        public static void SendScanCodeTapHuman(ushort scanCode)
        {
            INPUT[] down = new INPUT[]
            {
                new INPUT
                {
                    type = INPUT_KEYBOARD,
                    u = new INPUTUNION
                    {
                        ki = new KEYBDINPUT
                        {
                            wVk = 0,
                            wScan = scanCode,
                            dwFlags = KEYEVENTF_SCANCODE,
                            time = 0,
                            dwExtraInfo = UIntPtr.Zero
                        }
                    }
                }
            };
            INPUT[] up = new INPUT[]
            {
                new INPUT
                {
                    type = INPUT_KEYBOARD,
                    u = new INPUTUNION
                    {
                        ki = new KEYBDINPUT
                        {
                            wVk = 0,
                            wScan = scanCode,
                            dwFlags = KEYEVENTF_SCANCODE | KEYEVENTF_KEYUP,
                            time = 0,
                            dwExtraInfo = UIntPtr.Zero
                        }
                    }
                }
            };
            SendInput(1, down, Marshal.SizeOf(typeof(INPUT)));
            Thread.Sleep(40);
            SendInput(1, up, Marshal.SizeOf(typeof(INPUT)));
        }

        private static void SendVkTapCleanHuman(ushort vk, ushort scan)
        {
            INPUT[] down = new INPUT[] { CreateVkInput(vk, scan, false, UIntPtr.Zero) };
            INPUT[] up = new INPUT[] { CreateVkInput(vk, scan, true, UIntPtr.Zero) };
            SendInput(1, down, Marshal.SizeOf(typeof(INPUT)));
            Thread.Sleep(40);
            SendInput(1, up, Marshal.SizeOf(typeof(INPUT)));
        }

        public static void SendVirtualKeyTap(ushort vk)
        {
            ushort scan = (ushort)MapVirtualKey(vk, 0);
            INPUT[] inputs = new INPUT[2];
            inputs[0] = CreateVkInput(vk, scan, false, MagicExtraInfo);
            inputs[1] = CreateVkInput(vk, scan, true, MagicExtraInfo);
            SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT)));
        }

        public static void SendKeyChord(ushort modVk, ushort keyVk)
        {
            ushort modScan = (ushort)MapVirtualKey(modVk, 0);
            ushort keyScan = (ushort)MapVirtualKey(keyVk, 0);
            INPUT[] inputs = new INPUT[4];
            inputs[0] = CreateVkInput(modVk, modScan, false, MagicExtraInfo);
            inputs[1] = CreateVkInput(keyVk, keyScan, false, MagicExtraInfo);
            inputs[2] = CreateVkInput(keyVk, keyScan, true, MagicExtraInfo);
            inputs[3] = CreateVkInput(modVk, modScan, true, MagicExtraInfo);
            SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT)));
        }

        public static void SendKeyChordHuman(ushort modVk, ushort keyVk)
        {
            ushort modScan = (ushort)MapVirtualKey(modVk, 0);
            ushort keyScan = (ushort)MapVirtualKey(keyVk, 0);
            SendInput(1, new INPUT[] { CreateVkInput(modVk, modScan, false, UIntPtr.Zero) }, Marshal.SizeOf(typeof(INPUT)));
            Thread.Sleep(15);
            SendInput(1, new INPUT[] { CreateVkInput(keyVk, keyScan, false, UIntPtr.Zero) }, Marshal.SizeOf(typeof(INPUT)));
            Thread.Sleep(35);
            SendInput(1, new INPUT[] { CreateVkInput(keyVk, keyScan, true, UIntPtr.Zero) }, Marshal.SizeOf(typeof(INPUT)));
            Thread.Sleep(15);
            SendInput(1, new INPUT[] { CreateVkInput(modVk, modScan, true, UIntPtr.Zero) }, Marshal.SizeOf(typeof(INPUT)));
        }

        public static void ReleaseModifiers()
        {
            ushort[] mods = { VK_LCONTROL, VK_RCONTROL, VK_LMENU, VK_RMENU, VK_LSHIFT, VK_RSHIFT };
            var list = new List<INPUT>();
            for (int i = 0; i < mods.Length; i++)
            {
                if (IsKeyDown(mods[i]))
                {
                    ushort scan = (ushort)MapVirtualKey(mods[i], 0);
                    list.Add(CreateVkInput(mods[i], scan, true, MagicExtraInfo));
                }
            }
            if (list.Count > 0)
                SendInput((uint)list.Count, list.ToArray(), Marshal.SizeOf(typeof(INPUT)));
        }

        public static void ReplayDaqianChars(string rawChars)
        {
            if (string.IsNullOrEmpty(rawChars)) return;
            for (int i = 0; i < rawChars.Length; i++)
            {
                ushort vk;
                if (TryMapDaqianCharToVk(rawChars[i], out vk))
                {
                    ushort scan = (ushort)MapVirtualKey(vk, 0);
                    SendInput(1, new INPUT[] { CreateVkInput(vk, scan, false, UIntPtr.Zero) }, Marshal.SizeOf(typeof(INPUT)));
                    Thread.Sleep(6);
                    SendInput(1, new INPUT[] { CreateVkInput(vk, scan, true, UIntPtr.Zero) }, Marshal.SizeOf(typeof(INPUT)));
                    Thread.Sleep(10);
                }
            }
        }

        public static void ReplayVirtualKeys(List<ushort> vks)
        {
            if (vks == null || vks.Count == 0) return;
            for (int i = 0; i < vks.Count; i++)
            {
                SendVirtualKeyTap(vks[i]);
                Thread.Sleep(8);
            }
        }

        public static bool TryMapDaqianCharToVk(char ch, out ushort vk)
        {
            if (ch >= '0' && ch <= '9') { vk = (ushort)ch; return true; }
            if (ch >= 'a' && ch <= 'z') { vk = (ushort)(ch - 32); return true; }
            if (ch >= 'A' && ch <= 'Z') { vk = (ushort)ch; return true; }
            switch (ch)
            {
                case ' ': vk = 0x20; return true;
                case ';': vk = 0xBA; return true;
                case ',': vk = 0xBC; return true;
                case '-': vk = 0xBD; return true;
                case '.': vk = 0xBE; return true;
                case '/': vk = 0xBF; return true;
                default: vk = 0; return false;
            }
        }

        private static INPUT CreateVkInput(ushort vk, ushort scan, bool keyUp, UIntPtr extra)
        {
            return new INPUT
            {
                type = INPUT_KEYBOARD,
                u = new INPUTUNION
                {
                    ki = new KEYBDINPUT
                    {
                        wVk = vk,
                        wScan = scan,
                        dwFlags = keyUp ? KEYEVENTF_KEYUP : 0u,
                        time = 0,
                        dwExtraInfo = extra
                    }
                }
            };
        }
    }
}
