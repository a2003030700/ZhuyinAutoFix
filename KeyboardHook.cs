using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace ZhuyinAutoFix
{
    public class ConversionEventArgs : EventArgs
    {
        public string Mode { get; set; }        // "自動修正" / "選取轉換" / "已還原"
        public string RawText { get; set; }
        public string ZhuyinText { get; set; }
        public string ChineseText { get; set; }
        public bool ImeSwitched { get; set; }
        public string SwitchMethod { get; set; }
    }

    public class GlobalInputMonitor : IDisposable
    {
        private const int WH_KEYBOARD_LL = 13;
        private const int WH_MOUSE_LL = 14;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_KEYUP = 0x0101;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const int WM_LBUTTONDOWN = 0x0201;
        private const int WM_RBUTTONDOWN = 0x0204;
        private const uint LLKHF_INJECTED = 0x10;

        private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct KBDLLHOOKSTRUCT
        {
            public uint vkCode;
            public uint scanCode;
            public uint flags;
            public uint time;
            public UIntPtr dwExtraInfo;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string lpModuleName);

        private readonly ZhuyinEngine _engine;
        private readonly HookProc _kbProc;
        private readonly HookProc _mouseProc;
        private IntPtr _kbHook = IntPtr.Zero;
        private IntPtr _mouseHook = IntPtr.Zero;

        private IntPtr _lastForegroundHwnd = IntPtr.Zero;
        private IntPtr _lastFocusHwnd = IntPtr.Zero;
        private volatile bool _isReplacing = false;
        private volatile int _swallowedTriggerVk = 0;
        private readonly object _queueLock = new object();
        private readonly List<ushort> _queuedVks = new List<ushort>();

        // Anti-false-positive keyboard context state
        private bool _isShiftHeld = false;
        private bool _shiftPressedAlone = false;
        private DateTime _lastKeyTimeUtc = DateTime.MinValue;
        private ushort _lastRepeatVk = 0;
        private int _repeatCount = 0;
        private DateTime _lastRepeatTimeUtc = DateTime.MinValue;

        // Buffer keystrokes typed during the first ~100-400ms after opening/switching to a new window
        // (e.g., Chrome Omnibox / Antigravity launch) while Windows 11 tray UIA updates to the new window's IME state
        private readonly List<Tuple<char, bool>> _pendingTransitionChars = new List<Tuple<char, bool>>(16);
        private DateTime _transitionStartUtc = DateTime.MinValue;

        // Cached environment checks to keep WH_KEYBOARD_LL ultra-fast (updated asynchronously, NEVER SendMessageTimeout in hook!)
        private volatile bool _cachedIsPasswordField = false;
        private volatile bool _cachedIsFullscreenD3D = false;
        private DateTime _lastFullscreenCheckUtc = DateTime.MinValue;
        private int _envProbeInFlight = 0;

        // Last auto-replacement state for Undo (Ctrl+Alt+U)
        private string _lastRawText = null;
        private string _lastChineseText = null;
        private DateTime _lastReplaceTime = DateTime.MinValue;

        public bool Enabled { get; set; }
        public bool AutoSwitchIme { get; set; }
        public bool PreserveImeUnderline { get; set; }
        public ImeSwitchFallback SwitchFallback { get; set; }
        public TargetImePreference TargetIme { get; set; }
        public IntPtr ExcludedControlHandle { get; set; }

        public event EventHandler<ConversionEventArgs> ConversionOccurred;
        public event Action ManualConvertRequested;

        public GlobalInputMonitor(ZhuyinEngine engine)
        {
            _engine = engine;
            Enabled = true;
            AutoSwitchIme = true;
            PreserveImeUnderline = true;
            SwitchFallback = ImeSwitchFallback.AutoDetect;
            TargetIme = Win32Ime.IsAsusSmartInputInstalled()
                ? TargetImePreference.AsusSmartInput
                : TargetImePreference.CurrentZhTwIme;
            _kbProc = KeyboardHookCallback;
            _mouseProc = MouseHookCallback;
        }

        public void Start()
        {
            if (_kbHook != IntPtr.Zero) return;
            Win32Ime.StartTrayImeWatcher();
            using (Process curProc = Process.GetCurrentProcess())
            using (ProcessModule curMod = curProc.MainModule)
            {
                IntPtr hMod = GetModuleHandle(curMod.ModuleName);
                _kbHook = SetWindowsHookEx(WH_KEYBOARD_LL, _kbProc, hMod, 0);
                _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, hMod, 0);
            }
        }

        public void Stop()
        {
            if (_kbHook != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_kbHook);
                _kbHook = IntPtr.Zero;
            }
            if (_mouseHook != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_mouseHook);
                _mouseHook = IntPtr.Zero;
            }
        }

        /// <summary>
        /// Refreshes hooks and clears all cached/modifier states right after Windows wakes from Sleep/Modern Standby
        /// or unlocks from Lock Screen so typing works immediately with zero lag.
        /// Must be called on the UI thread that owns the message pump.
        /// </summary>
        public void RefreshAfterWake()
        {
            _isShiftHeld = false;
            _shiftPressedAlone = false;
            _isReplacing = false;
            _swallowedTriggerVk = 0;
            _lastForegroundHwnd = IntPtr.Zero;
            _lastFocusHwnd = IntPtr.Zero;
            _lastKeyTimeUtc = DateTime.MinValue;
            _lastRepeatVk = 0;
            _repeatCount = 0;
            _cachedIsPasswordField = false;
            _cachedIsFullscreenD3D = false;
            _lastFullscreenCheckUtc = DateTime.MinValue;
            _pendingTransitionChars.Clear();
            _transitionStartUtc = DateTime.MinValue;
            Win32Ime.ClearTsfCache();
            _engine.ClearSuppression();
            _engine.Reset();

            Stop();
            Start();
        }

        public void Dispose()
        {
            Stop();
        }

        private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && !_isReplacing)
            {
                int msg = wParam.ToInt32();
                if (msg == WM_LBUTTONDOWN || msg == WM_RBUTTONDOWN)
                {
                    _pendingTransitionChars.Clear();
                    _engine.Reset();
                    Win32Ime.RequestTrayRefreshAsync(25, false, 100);
                }
            }
            return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }

        private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode < 0)
                return CallNextHookEx(_kbHook, nCode, wParam, lParam);

            KBDLLHOOKSTRUCT info = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));

            // Always ignore our own injected keystrokes (and any injected keystrokes)
            if ((info.flags & LLKHF_INJECTED) != 0 || info.dwExtraInfo == Win32Ime.MagicExtraInfo)
                return CallNextHookEx(_kbHook, nCode, wParam, lParam);

            int msg = wParam.ToInt32();
            ushort vk = (ushort)info.vkCode;

            // Swallow the matching KEYUP of the swallowed triggering key so lifting the finger
            // NEVER leaks into Windows TSF during Shift DOWN -> Shift UP!
            if (msg == WM_KEYUP && _swallowedTriggerVk != 0 && vk == _swallowedTriggerVk)
            {
                _swallowedTriggerVk = 0;
                return (IntPtr)1;
            }

            // If we are currently mid-replacement, queue fast user keydowns and swallow their keyups
            // Also swallow new Shift keydowns during replay so user Shift + replayed Space NEVER triggers Shift+Space fullwidth mode!
            if (_isReplacing)
            {
                if (!IsModifierKey(vk))
                {
                    if (msg == WM_KEYDOWN)
                    {
                        lock (_queueLock)
                        {
                            if (_queuedVks.Count < 16)
                                _queuedVks.Add(vk);
                        }
                    }
                    return (IntPtr)1;
                }
                if (msg == WM_KEYDOWN && (vk == Win32Ime.VK_LSHIFT || vk == Win32Ime.VK_RSHIFT || vk == Win32Ime.VK_SHIFT))
                {
                    return (IntPtr)1;
                }
                return CallNextHookEx(_kbHook, nCode, wParam, lParam);
            }

            // On Shift release, ONLY reset buffer if Shift was tapped ALONE (IME toggle).
            // If Shift was held with another key (e.g. Shift+P, Shift+; ':', Shift+2 '@', Shift+- '_'),
            // DO NOT reset so _inInvalidToken and URL/email/capital-word guards stay intact!
            if (msg == WM_KEYUP && (vk == Win32Ime.VK_LSHIFT || vk == Win32Ime.VK_RSHIFT || vk == Win32Ime.VK_SHIFT))
            {
                if (_shiftPressedAlone)
                {
                    _engine.Reset();
                    Win32Ime.RequestTrayRefreshAsync(15, false, 80);
                    Win32Ime.RequestTrayRefreshAsync(170, false, 300);
                }
                _isShiftHeld = false;
                _shiftPressedAlone = false;
                return CallNextHookEx(_kbHook, nCode, wParam, lParam);
            }

            if (msg != WM_KEYDOWN && msg != WM_SYSKEYDOWN)
                return CallNextHookEx(_kbHook, nCode, wParam, lParam);

            // Track whether Shift was pressed alone vs combined with another key
            if (vk == Win32Ime.VK_LSHIFT || vk == Win32Ime.VK_RSHIFT || vk == Win32Ime.VK_SHIFT)
            {
                if (!_isShiftHeld)
                {
                    _isShiftHeld = true;
                    _shiftPressedAlone = true;
                }
                return CallNextHookEx(_kbHook, nCode, wParam, lParam);
            }
            else
            {
                _shiftPressedAlone = false;
            }

            // Check modifier states
            bool ctrlDown = Win32Ime.IsKeyDown(Win32Ime.VK_LCONTROL) || Win32Ime.IsKeyDown(Win32Ime.VK_RCONTROL);
            bool altDown = Win32Ime.IsKeyDown(Win32Ime.VK_LMENU) || Win32Ime.IsKeyDown(Win32Ime.VK_RMENU);
            bool winDown = Win32Ime.IsKeyDown(0x5B) || Win32Ime.IsKeyDown(0x5C);
            bool shiftDown = Win32Ime.IsKeyDown(Win32Ime.VK_LSHIFT) || Win32Ime.IsKeyDown(Win32Ime.VK_RSHIFT);

            // Hotkey: Ctrl+Alt+Z => Convert selected text manually
            if (ctrlDown && altDown && !winDown && vk == 0x5A) // 'Z'
            {
                _engine.Reset();
                var handler = ManualConvertRequested;
                if (handler != null) handler();
                return (IntPtr)1;
            }

            // Hotkey: Ctrl+Alt+U => Undo last auto-conversion
            if (ctrlDown && altDown && !winDown && vk == 0x55) // 'U'
            {
                _engine.Reset();
                TryUndoLastConversionAsync();
                return (IntPtr)1;
            }

            if (!Enabled)
                return CallNextHookEx(_kbHook, nCode, wParam, lParam);

            // Ignore standalone modifier keydowns
            if (IsModifierKey(vk))
                return CallNextHookEx(_kbHook, nCode, wParam, lParam);

            // Browser address bar shortcuts (Ctrl+L, Alt+D, F6): reset buffer cleanly,
            // but DO NOT block the entire address bar — users type Chinese search keywords in Chrome Omnibox too!
            // Actual URLs/domains/paths are already guarded by ZhuyinEngine.LooksLikeUrlOrPathOrCode.
            if ((ctrlDown && !altDown && !winDown && vk == 0x4C) ||   // Ctrl+L
                (altDown && !ctrlDown && !winDown && vk == 0x44) ||   // Alt+D
                (!ctrlDown && !altDown && !winDown && vk == 0x75))    // F6
            {
                _pendingTransitionChars.Clear();
                _engine.Reset();
                return CallNextHookEx(_kbHook, nCode, wParam, lParam);
            }

            // Clipboard paste shortcuts (Ctrl+V / Shift+Insert) -> reset + brief cooldown
            if ((ctrlDown && !altDown && !winDown && vk == 0x56) ||   // Ctrl+V
                (shiftDown && !ctrlDown && !altDown && vk == 0x2D))   // Shift+Insert
            {
                _pendingTransitionChars.Clear();
                _engine.SuppressForSeconds(0.35);
                return CallNextHookEx(_kbHook, nCode, wParam, lParam);
            }

            // Any Ctrl/Alt/Win shortcut resets typing buffer (and may switch IME via Win+Space / Ctrl+Space)
            if (ctrlDown || altDown || winDown)
            {
                _pendingTransitionChars.Clear();
                _engine.Reset();
                if (vk == Win32Ime.VK_SPACE || vk == Win32Ime.VK_LSHIFT || vk == Win32Ime.VK_RSHIFT)
                {
                    Win32Ime.MarkTrayTransitionPending();
                }
                return CallNextHookEx(_kbHook, nCode, wParam, lParam);
            }

            // ZERO-INTERFERENCE FAST PATH for Shift-held typing (e.g., holding Shift to type English in ASUS/MS IME):
            // Never call SendMessageTimeout, GetForegroundImeState, or any cross-thread Win32 query while Shift is held!
            // Pure in-memory buffer update keeps Shift-held typing 100% identical to Disabled state.
            if (shiftDown)
            {
                _pendingTransitionChars.Clear();
                if (IsResetKey(vk))
                {
                    _engine.Reset();
                }
                else if (vk == Win32Ime.VK_BACK)
                {
                    _engine.OnBackspace();
                }
                else
                {
                    char shifted = TryMapShiftedChar(vk);
                    _engine.FeedChar(shifted);
                }
                return CallNextHookEx(_kbHook, nCode, wParam, lParam);
            }

            // Reset if foreground window or focused control changed (NEVER call SendMessageTimeout inside WH_KEYBOARD_LL!)
            IntPtr fg = Win32Ime.GetForegroundWindow();
            IntPtr focus = Win32Ime.GetFocusedControlHandle();
            bool windowChanged = (fg != _lastForegroundHwnd);
            bool focusChanged = (windowChanged || focus != _lastFocusHwnd);
            if (focusChanged)
            {
                _lastForegroundHwnd = fg;
                _lastFocusHwnd = focus;
                _cachedIsPasswordField = false;
                _lastFullscreenCheckUtc = DateTime.MinValue;
                _pendingTransitionChars.Clear();
                _engine.Reset();
                if (windowChanged)
                {
                    _transitionStartUtc = DateTime.UtcNow;
                    Win32Ime.MarkTrayTransitionPending();
                }
                else
                {
                    Win32Ime.RequestTrayRefreshAsync(15, false, 95);
                }
                Win32Ime.RequestImmStateRefreshAsync(fg, focus);
                RefreshEnvCacheAsync(true);
            }

            // Skip auto-replacement inside excluded preview textbox
            if (ExcludedControlHandle != IntPtr.Zero && focus == ExcludedControlHandle)
            {
                _pendingTransitionChars.Clear();
                _engine.Reset();
                return CallNextHookEx(_kbHook, nCode, wParam, lParam);
            }

            // Reset on navigation / commit keys
            if (IsResetKey(vk))
            {
                _pendingTransitionChars.Clear();
                _engine.Reset();
                return CallNextHookEx(_kbHook, nCode, wParam, lParam);
            }

            // Cached fullscreen D3D game check (refreshed asynchronously every 1s) & cached password field check
            DateTime nowUtc = DateTime.UtcNow;
            if ((nowUtc - _lastFullscreenCheckUtc).TotalMilliseconds > 1000)
            {
                _lastFullscreenCheckUtc = nowUtc;
                RefreshEnvCacheAsync(false);
            }
            if (_cachedIsFullscreenD3D || _cachedIsPasswordField)
            {
                _engine.Reset();
                return CallNextHookEx(_kbHook, nCode, wParam, lParam);
            }

            // Inter-keystroke timeout (> 2.5s idle) resets buffer so unrelated words never merge
            if (_lastKeyTimeUtc != DateTime.MinValue && (nowUtc - _lastKeyTimeUtc).TotalMilliseconds > 2500)
            {
                _engine.Reset();
            }
            _lastKeyTimeUtc = nowUtc;

            // Key-repeat filter (e.g. holding WASD in games sends rapid identical keydowns)
            if (vk == _lastRepeatVk && (nowUtc - _lastRepeatTimeUtc).TotalMilliseconds < 400)
            {
                _repeatCount++;
                _lastRepeatTimeUtc = nowUtc;
                if (_repeatCount >= 3 && vk != Win32Ime.VK_BACK)
                {
                    _engine.Reset();
                    return CallNextHookEx(_kbHook, nCode, wParam, lParam);
                }
            }
            else
            {
                _lastRepeatVk = vk;
                _repeatCount = 1;
                _lastRepeatTimeUtc = nowUtc;
            }

            // Backspace keeps buffer synced
            if (vk == Win32Ime.VK_BACK)
            {
                if (_pendingTransitionChars.Count > 0)
                    _pendingTransitionChars.RemoveAt(_pendingTransitionChars.Count - 1);
                _engine.OnBackspace();
                return CallNextHookEx(_kbHook, nCode, wParam, lParam);
            }

            bool capsLockOn = Win32Ime.IsCapsLockOn();

            // Map virtual key directly to unshifted Daqian character
            char mapped;
            bool hasMapped = TryMapVkToDaqianChar(vk, out mapped);

            // CRITICAL: Only monitor when active IME is positively in English mode,
            // OR when ASUS Smart Input is active with CapsLock ON (verified: unlike MS Bopomofo,
            // ASUS Hybrid mode outputs raw uppercase English gibberish like "SU3" when CapsLock is ON!).
            // Uses zero-blocking GetForegroundImeStateFast() so WH_KEYBOARD_LL NEVER stalls or gets unhooked!
            ImeState imeState = Win32Ime.GetForegroundImeStateFast();
            bool asusCapsLockEnglish = capsLockOn && Win32Ime.IsAsusSmartInputActive();
            if (imeState != ImeState.EnglishMode && !asusCapsLockEnglish)
            {
                // Right after opening/switching to a new window (e.g. Chrome/Antigravity), the Win11 tray UIA
                // may take 80-300ms to update from the previous window's Chinese state to the new window's English state.
                // Hold initial chars briefly so the first syllable isn't lost if the new window turns out to be English!
                if (Win32Ime.IsTrayTransitionPending() && (nowUtc - _transitionStartUtc).TotalMilliseconds < 600)
                {
                    if (_pendingTransitionChars.Count < 16)
                        _pendingTransitionChars.Add(Tuple.Create(hasMapped ? mapped : '\0', capsLockOn));
                    return CallNextHookEx(_kbHook, nCode, wParam, lParam);
                }

                _pendingTransitionChars.Clear();
                _engine.Reset();
                return CallNextHookEx(_kbHook, nCode, wParam, lParam);
            }

            // Replay any buffered chars captured during window-switch transition before feeding current char
            DetectionResult result = null;
            if (_pendingTransitionChars.Count > 0)
            {
                for (int i = 0; i < _pendingTransitionChars.Count; i++)
                {
                    var item = _pendingTransitionChars[i];
                    _engine.FeedChar(item.Item1, item.Item2);
                }
                _pendingTransitionChars.Clear();
            }

            if (!hasMapped)
            {
                _engine.FeedChar('\0');
                return CallNextHookEx(_kbHook, nCode, wParam, lParam);
            }

            result = _engine.FeedChar(mapped, capsLockOn);
            if (result != null && result.ShouldTrigger)
            {
                // Trigger! Swallow THIS final keydown (and its matching keyup) so we only backspace (RawText.Length - 1) chars!
                int backspaces = result.RawText.Length - 1;
                _engine.Reset();
                _swallowedTriggerVk = vk;
                _isReplacing = true;
                lock (_queueLock) { _queuedVks.Clear(); }

                ThreadPool.QueueUserWorkItem(_ => ExecuteAutoReplacement(backspaces, result));
                return (IntPtr)1;
            }

            return CallNextHookEx(_kbHook, nCode, wParam, lParam);
        }

        private void ExecuteAutoReplacement(int backspaces, DetectionResult result)
        {
            bool switched = false;
            string methodUsed = "";
            try
            {
                Thread.Sleep(15);
                if (backspaces > 0)
                {
                    Win32Ime.SendBackspaces(backspaces);
                    Thread.Sleep(28);
                }

                // If CapsLock was accidentally ON, turn it OFF so replaying into ASUS/MS Bopomofo outputs Chinese!
                bool turnedOffCaps = Win32Ime.TurnOffCapsLockIfOn();

                bool replayedInIme = false;

                if (PreserveImeUnderline && AutoSwitchIme)
                {
                    // Switch IME to Chinese FIRST, then replay the exact Daqian keystrokes into target IME!
                    // This preserves the native dotted underline (預組虛線) so the user can pick homophones with arrow keys
                    // and the IME can auto-correct as the user keeps typing!
                    switched = Win32Ime.SwitchToChinese(SwitchFallback, TargetIme, out methodUsed);
                    if (switched)
                    {
                        if (turnedOffCaps)
                            methodUsed = string.IsNullOrEmpty(methodUsed) ? "關閉CapsLock" : methodUsed + "+關閉CapsLock";
                        Thread.Sleep(60);
                        Win32Ime.ReplayDaqianChars(result.RawText);
                        Thread.Sleep(15);
                        replayedInIme = true;
                    }
                }

                if (!replayedInIme)
                {
                    // Direct Unicode fallback (when underline mode is off, or if IME switch didn't succeed)
                    Win32Ime.SendUnicodeString(result.ChineseText);
                    Thread.Sleep(30);

                    if (AutoSwitchIme && !switched)
                    {
                        switched = Win32Ime.SwitchToChinese(SwitchFallback, TargetIme, out methodUsed);
                        Thread.Sleep(25);
                    }

                    if (!string.IsNullOrEmpty(result.PendingPartialRaw))
                    {
                        Win32Ime.ReplayDaqianChars(result.PendingPartialRaw);
                        Thread.Sleep(10);
                    }
                }

                _lastRawText = result.RawText;
                _lastChineseText = result.ChineseText;
                _lastReplaceTime = DateTime.Now;

                List<ushort> toReplay;
                lock (_queueLock)
                {
                    toReplay = new List<ushort>(_queuedVks);
                    _queuedVks.Clear();
                }

                _isReplacing = false;

                if (toReplay.Count > 0)
                {
                    Win32Ime.ReplayVirtualKeys(toReplay);
                }

                string modeLabel = replayedInIme ? "虛線重組" : "自動修正";
                string displayRaw = string.IsNullOrEmpty(result.PendingPartialRaw)
                    ? result.CompletedRawText
                    : result.CompletedRawText + " (+" + result.PendingPartialRaw + ")";
                RaiseConversion(modeLabel, displayRaw, result.ZhuyinDisplay, result.ChineseText, switched, methodUsed);
            }
            catch
            {
                _isReplacing = false;
            }
        }

        public void TryUndoLastConversionAsync()
        {
            if (string.IsNullOrEmpty(_lastRawText) || string.IsNullOrEmpty(_lastChineseText))
                return;
            if ((DateTime.Now - _lastReplaceTime).TotalSeconds > 30)
                return;

            string raw = _lastRawText;
            string zh = _lastChineseText;
            _lastRawText = null;
            _lastChineseText = null;

            // Remember undone raw text for this session + enable 5s English cooldown so it never immediately re-triggers
            _engine.AddTemporaryIgnore(raw);
            _engine.SuppressForSeconds(5.0);

            _isReplacing = true;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    Thread.Sleep(80);
                    Win32Ime.ReleaseModifiers();
                    Thread.Sleep(20);
                    Win32Ime.SendBackspaces(zh.Length);
                    Thread.Sleep(20);
                    Win32Ime.SwitchToEnglish(SwitchFallback, TargetIme);
                    Thread.Sleep(25);
                    Win32Ime.SendUnicodeString(raw);
                    RaiseConversion("已還原", zh, "", raw, false, "");
                }
                finally
                {
                    _isReplacing = false;
                }
            });
        }

        public void RunProtectedReplacement(Action action)
        {
            _isReplacing = true;
            try
            {
                action();
            }
            finally
            {
                _isReplacing = false;
            }
        }

        public void RaiseConversion(string mode, string raw, string zy, string zh, bool switched, string switchMethod)
        {
            var handler = ConversionOccurred;
            if (handler != null)
            {
                handler(this, new ConversionEventArgs
                {
                    Mode = mode,
                    RawText = raw,
                    ZhuyinText = zy,
                    ChineseText = zh,
                    ImeSwitched = switched,
                    SwitchMethod = switchMethod
                });
            }
        }

        private void RefreshEnvCacheAsync(bool checkPassword)
        {
            if (Interlocked.CompareExchange(ref _envProbeInFlight, 1, 0) != 0) return;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    if (checkPassword)
                        _cachedIsPasswordField = Win32Ime.IsFocusedPasswordField();
                    _cachedIsFullscreenD3D = Win32Ime.IsFullscreenAppActive();
                }
                catch { }
                finally
                {
                    Interlocked.Exchange(ref _envProbeInFlight, 0);
                }
            });
        }

        private static bool IsModifierKey(ushort vk)
        {
            return vk == Win32Ime.VK_SHIFT || vk == Win32Ime.VK_LSHIFT || vk == Win32Ime.VK_RSHIFT ||
                   vk == Win32Ime.VK_CONTROL || vk == Win32Ime.VK_LCONTROL || vk == Win32Ime.VK_RCONTROL ||
                   vk == Win32Ime.VK_MENU || vk == Win32Ime.VK_LMENU || vk == Win32Ime.VK_RMENU ||
                   vk == 0x5B || vk == 0x5C || vk == Win32Ime.VK_CAPITAL;
        }

        private static bool IsResetKey(ushort vk)
        {
            switch (vk)
            {
                case 0x09: // Tab
                case 0x0D: // Enter
                case 0x1B: // Esc
                case 0x21: // PgUp
                case 0x22: // PgDn
                case 0x23: // End
                case 0x24: // Home
                case 0x25: // Left
                case 0x26: // Up
                case 0x27: // Right
                case 0x28: // Down
                case 0x2E: // Delete
                    return true;
                default:
                    return false;
            }
        }

        private static char TryMapShiftedChar(ushort vk)
        {
            if (vk >= 0x41 && vk <= 0x5A)
                return (char)vk; // Uppercase 'A'..'Z'
            switch (vk)
            {
                case 0x31: return '!';
                case 0x32: return '@';
                case 0x33: return '#';
                case 0x34: return '$';
                case 0x35: return '%';
                case 0x36: return '^';
                case 0x37: return '&';
                case 0x38: return '*';
                case 0x39: return '(';
                case 0x30: return ')';
                case 0xBA: return ':'; // Shift + ;
                case 0xBB: return '+'; // Shift + =
                case 0xBC: return '<'; // Shift + ,
                case 0xBD: return '_'; // Shift + -
                case 0xBE: return '>'; // Shift + .
                case 0xBF: return '?'; // Shift + /
                case 0xC0: return '~'; // Shift + `
                case 0xDB: return '{';
                case 0xDC: return '|';
                case 0xDD: return '}';
                case 0xDE: return '"';
                default: return '\0';
            }
        }

        private static bool TryMapVkToDaqianChar(ushort vk, out char ch)
        {
            // '0'..'9'
            if (vk >= 0x30 && vk <= 0x39)
            {
                ch = (char)vk;
                return true;
            }
            // 'A'..'Z' -> lowercase 'a'..'z'
            if (vk >= 0x41 && vk <= 0x5A)
            {
                ch = (char)(vk + 32);
                return true;
            }
            switch (vk)
            {
                case 0x20: ch = ' '; return true;
                case 0xBA: ch = ';'; return true; // OEM_1
                case 0xBC: ch = ','; return true; // OEM_COMMA
                case 0xBD: ch = '-'; return true; // OEM_MINUS
                case 0xBE: ch = '.'; return true; // OEM_PERIOD
                case 0xBF: ch = '/'; return true; // OEM_2
                default:
                    ch = '\0';
                    return false;
            }
        }
    }
}
