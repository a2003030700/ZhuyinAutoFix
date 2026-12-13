using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ZhuyinAutoFix
{
    public class MainForm : Form
    {
        private const string StartupRegKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
        private const string SettingsRegKey = @"SOFTWARE\ZhuyinAutoFix";
        private const string AppName = "ZhuyinAutoFix";

        private readonly ZhuyinEngine _engine;
        private readonly GlobalInputMonitor _monitor;

        private NotifyIcon _trayIcon;
        private ContextMenuStrip _trayMenu;
        private ToolStripMenuItem _menuToggleEnable;
        private ToolStripMenuItem _menuStartup;
        private Icon _iconActive;
        private Icon _iconPaused;

        private Label _lblStatus;
        private Label _lblImeDiag;
        private Button _btnCheckUpdate;
        private Label _lblUpdateStatus;
        private CheckBox _chkEnabled;
        private CheckBox _chkAutoSwitch;
        private CheckBox _chkPreserveUnderline;
        private CheckBox _chkNotify;
        private CheckBox _chkStartup;
        private ComboBox _cmbMinSyl;
        private ComboBox _cmbFallback;
        private ComboBox _cmbTargetIme;
        private Button _btnTestSwitch;

        private TextBox _txtDemoInput;
        private Label _lblDemoZhuyin;
        private Label _lblDemoChinese;
        private TextBox _txtLiveTest;
        private ListBox _lstLog;

        private System.Windows.Forms.Timer _diagTimer;
        private bool _allowExit = false;
        private bool _shownMinimizeHint = false;
        private volatile bool _isUpdating = false;
        private UpdateInfo _pendingUpdate = null;
        private bool _startedMinimized = false;
        private float _dpiScale = 1.0f;

        private int S(int px)
        {
            return (int)Math.Round(px * _dpiScale);
        }

        public MainForm(ZhuyinEngine engine, GlobalInputMonitor monitor, bool startedMinimized = false)
        {
            _engine = engine;
            _monitor = monitor;
            _startedMinimized = startedMinimized;

            InitializeIcons();
            InitializeUi();
            InitializeTray();
            WireEvents();

            UpdateStatusBanner();
            RunDemoPreview();
            ScheduleDailyUpdateCheck();
        }

        private void InitializeIcons()
        {
            try
            {
                Icon embedded = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (embedded != null)
                {
                    _iconActive = embedded;
                    _iconPaused = CreatePausedIconFrom(embedded);
                    this.Icon = _iconActive;
                    return;
                }
            }
            catch { }

            _iconActive = CreateBadgeIcon(Color.FromArgb(14, 148, 136), "ㄅ");
            _iconPaused = CreateBadgeIcon(Color.FromArgb(120, 126, 136), "停");
            this.Icon = _iconActive;
        }

        private static Icon CreatePausedIconFrom(Icon baseIcon)
        {
            using (Bitmap src = baseIcon.ToBitmap())
            using (var bmp = new Bitmap(32, 32))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.Clear(Color.Transparent);

                // Desaturate and slightly dim the active icon to clearly show paused state
                var cm = new System.Drawing.Imaging.ColorMatrix(new float[][]
                {
                    new float[] {0.28f, 0.28f, 0.28f, 0f, 0f},
                    new float[] {0.55f, 0.55f, 0.55f, 0f, 0f},
                    new float[] {0.10f, 0.10f, 0.10f, 0f, 0f},
                    new float[] {0f,    0f,    0f,    0.85f, 0f},
                    new float[] {0f,    0f,    0f,    0f, 1f}
                });
                using (var ia = new System.Drawing.Imaging.ImageAttributes())
                {
                    ia.SetColorMatrix(cm);
                    g.DrawImage(src, new Rectangle(0, 0, 32, 32), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, ia);
                }

                // Small red pause badge at bottom-right
                using (var dotBg = new SolidBrush(Color.FromArgb(239, 68, 68)))
                using (var dotBorder = new Pen(Color.White, 1.5f))
                {
                    g.FillEllipse(dotBg, 20, 20, 10, 10);
                    g.DrawEllipse(dotBorder, 20, 20, 10, 10);
                }

                IntPtr hIcon = bmp.GetHicon();
                return Icon.FromHandle(hIcon);
            }
        }

        private static Icon CreateBadgeIcon(Color bgColor, string text)
        {
            using (var bmp = new Bitmap(32, 32))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);

                using (var brush = new SolidBrush(bgColor))
                using (var path = RoundedRect(new Rectangle(2, 2, 28, 28), 7))
                {
                    g.FillPath(brush, path);
                }

                using (var font = new Font("Microsoft JhengHei UI", 14.5f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var textBrush = new SolidBrush(Color.White))
                {
                    var sf = new StringFormat
                    {
                        Alignment = StringAlignment.Center,
                        LineAlignment = StringAlignment.Center
                    };
                    g.DrawString(text, font, textBrush, new RectangleF(1, 2, 30, 29), sf);
                }

                IntPtr hIcon = bmp.GetHicon();
                return Icon.FromHandle(hIcon);
            }
        }

        private static GraphicsPath RoundedRect(Rectangle bounds, int radius)
        {
            int d = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private void InitializeUi()
        {
            using (Graphics g = this.CreateGraphics())
            {
                _dpiScale = Math.Max(1.0f, g.DpiX / 96f);
            }

            this.SuspendLayout();
            this.AutoScaleMode = AutoScaleMode.None;
            this.Text = "注音防亂碼小幫手 (ZhuyinAutoFix v" + AutoUpdater.CurrentVersion + ")";
            this.ClientSize = new Size(S(680), S(748));
            this.MinimumSize = new Size(S(680), S(760));
            this.StartPosition = FormStartPosition.CenterScreen;
            this.Font = new Font("Microsoft JhengHei UI", 9.5f);
            this.BackColor = Color.FromArgb(247, 249, 252);

            // Top Header Banner
            var header = new Panel
            {
                Dock = DockStyle.Top,
                Height = S(100),
                BackColor = Color.FromArgb(15, 23, 42),
                Padding = new Padding(S(16), S(10), S(16), S(10))
            };

            var lblTitle = new Label
            {
                Text = "注音防亂碼小幫手  v" + AutoUpdater.CurrentVersion,
                ForeColor = Color.White,
                Font = new Font("Microsoft JhengHei UI", 13.5f, FontStyle.Bold),
                AutoSize = true,
                Location = new Point(S(16), S(10))
            };

            _btnCheckUpdate = new Button
            {
                Text = "檢查並一鍵更新",
                Size = new Size(S(140), S(32)),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(14, 148, 136),
                ForeColor = Color.White,
                Font = new Font("Microsoft JhengHei UI", 9f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            _btnCheckUpdate.FlatAppearance.BorderSize = 0;

            _lblUpdateStatus = new Label
            {
                Text = "",
                ForeColor = Color.FromArgb(253, 224, 71),
                Font = new Font("Microsoft JhengHei UI", 8.2f),
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleRight,
                Size = new Size(S(210), S(20))
            };

            Action layoutHeaderRight = () =>
            {
                int rightX = header.ClientSize.Width - S(16);
                _btnCheckUpdate.Location = new Point(Math.Max(S(300), rightX - _btnCheckUpdate.Width), S(12));
                _lblUpdateStatus.Location = new Point(Math.Max(S(260), rightX - _lblUpdateStatus.Width), S(48));
            };
            header.Resize += (s, e) => layoutHeaderRight();

            _lblStatus = new Label
            {
                Text = "狀態：監控中",
                ForeColor = Color.FromArgb(94, 234, 212),
                Font = new Font("Microsoft JhengHei UI", 9.5f, FontStyle.Bold),
                AutoSize = true,
                Location = new Point(S(18), S(42))
            };

            _lblImeDiag = new Label
            {
                Text = "IME 狀態偵測中...",
                ForeColor = Color.FromArgb(203, 213, 225),
                Font = new Font("Microsoft JhengHei UI", 8.5f),
                AutoSize = true,
                Location = new Point(S(18), S(69))
            };

            header.Controls.Add(lblTitle);
            header.Controls.Add(_btnCheckUpdate);
            header.Controls.Add(_lblUpdateStatus);
            header.Controls.Add(_lblStatus);
            header.Controls.Add(_lblImeDiag);
            this.Controls.Add(header);

            // Main Content Panel
            var content = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(S(14)),
                AutoScroll = true,
                Size = new Size(this.ClientSize.Width, this.ClientSize.Height - header.Height)
            };
            this.Controls.Add(content);
            content.BringToFront();

            int marginX = S(16);
            int grpW = this.ClientSize.Width - marginX * 2;

            // 1. Settings Group
            var grpSettings = new GroupBox
            {
                Text = "核心設定與快捷鍵",
                Location = new Point(marginX, S(12)),
                Size = new Size(grpW, S(244)),
                BackColor = Color.White
            };

            _chkEnabled = new CheckBox
            {
                Text = "啟用即時偵測（英數模式下打注音亂碼時，自動轉中文並切回目標輸入法）",
                Checked = true,
                AutoSize = true,
                Location = new Point(S(16), S(26))
            };

            _chkAutoSwitch = new CheckBox
            {
                Text = "修正亂碼後自動切換回目標中文輸入法",
                Checked = true,
                AutoSize = true,
                Location = new Point(S(16), S(54))
            };

            _chkNotify = new CheckBox
            {
                Text = "轉換時顯示右下角氣泡通知",
                Checked = false,
                AutoSize = true,
                Location = new Point(S(338), S(54))
            };

            _chkPreserveUnderline = new CheckBox
            {
                Text = "保留輸入法底下虛線（交由華碩／微軟注音重組，可直接按方向鍵選同音字）",
                Checked = true,
                AutoSize = true,
                Location = new Point(S(16), S(82))
            };

            var lblTargetIme = new Label
            {
                Text = "目標輸入法：",
                AutoSize = true,
                Location = new Point(S(16), S(116))
            };
            _cmbTargetIme = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new Point(S(112), S(112)),
                Width = grpW - S(128)
            };
            bool hasAsus = Win32Ime.IsAsusSmartInputInstalled();
            _cmbTargetIme.Items.AddRange(new object[] {
                hasAsus
                    ? "華碩智慧輸入法（注音英文混合模式，推薦）"
                    : "華碩智慧輸入法（本機未安裝，將自動退回微軟注音）",
                "微軟注音（中文模式）",
                "維持目前繁中輸入法（相容舊版）"
            });
            TargetImePreference savedTarget = LoadSavedTargetIme(hasAsus);
            _monitor.TargetIme = savedTarget;
            _cmbTargetIme.SelectedIndex = savedTarget == TargetImePreference.AsusSmartInput ? 0
                : (savedTarget == TargetImePreference.MicrosoftBopomofo ? 1 : 2);

            var lblMinSyl = new Label
            {
                Text = "判定模式：",
                AutoSize = true,
                Location = new Point(S(16), S(150))
            };
            _cmbMinSyl = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new Point(S(96), S(146)),
                Width = S(224)
            };
            _cmbMinSyl.Items.AddRange(new object[] {
                "單字立判：英符+數字即轉 (推薦)",
                "滿 6 字元含空格觸發 (約2中字)",
                "滿 8 字元含空格觸發 (更嚴謹)"
            });
            _cmbMinSyl.SelectedIndex = 0;

            var lblFallback = new Label
            {
                Text = "切換方式：",
                AutoSize = true,
                Location = new Point(S(334), S(150))
            };
            _cmbFallback = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new Point(S(414), S(146)),
                Width = grpW - S(430)
            };
            _cmbFallback.Items.AddRange(new object[] {
                "自動偵測 (依系統設定，推薦)",
                "右 Shift (Right Shift)",
                "左 Shift (Left Shift)",
                "Ctrl + Space",
                "僅使用 Win32 API"
            });
            _cmbFallback.SelectedIndex = 0;

            _chkStartup = new CheckBox
            {
                Text = "Windows 開機自動啟動（常駐系統匣）",
                Checked = IsStartupEnabled(),
                AutoSize = true,
                Location = new Point(S(16), S(182))
            };

            var lblHotkeys = new Label
            {
                Text = "快捷鍵：Ctrl+Alt+Z 轉換已選取的亂碼   |   Ctrl+Alt+U 還原上次自動轉換",
                ForeColor = Color.FromArgb(71, 85, 105),
                Font = new Font("Microsoft JhengHei UI", 8.5f),
                AutoSize = true,
                Location = new Point(S(16), S(212))
            };

            grpSettings.Controls.AddRange(new Control[] {
                _chkEnabled, _chkAutoSwitch, _chkNotify, _chkPreserveUnderline,
                lblTargetIme, _cmbTargetIme,
                lblMinSyl, _cmbMinSyl, lblFallback, _cmbFallback,
                _chkStartup, lblHotkeys
            });
            content.Controls.Add(grpSettings);

            // 2. Demo Converter Group
            var grpDemo = new GroupBox
            {
                Text = string.Format("亂碼即時轉換預覽（內建詞庫：{0} 個注音音節 + {1:N0} 筆繁中詞彙）",
                    _engine.SingleCount, _engine.PhraseCount),
                Location = new Point(marginX, S(266)),
                Size = new Size(grpW, S(128)),
                BackColor = Color.White
            };

            var lblIn = new Label
            {
                Text = "輸入亂碼：",
                AutoSize = true,
                Location = new Point(S(16), S(30))
            };
            _txtDemoInput = new TextBox
            {
                Text = "u 2842jo4u/ jp6xj04a83",
                Location = new Point(S(98), S(26)),
                Width = grpW - S(114),
                Font = new Font("Consolas", 10.5f)
            };

            _lblDemoZhuyin = new Label
            {
                Text = "注音符號：",
                ForeColor = Color.FromArgb(51, 65, 85),
                AutoSize = true,
                Location = new Point(S(16), S(64))
            };

            _lblDemoChinese = new Label
            {
                Text = "轉換結果：",
                ForeColor = Color.FromArgb(13, 148, 136),
                Font = new Font("Microsoft JhengHei UI", 11.5f, FontStyle.Bold),
                AutoSize = true,
                Location = new Point(S(16), S(92))
            };

            grpDemo.Controls.AddRange(new Control[] { lblIn, _txtDemoInput, _lblDemoZhuyin, _lblDemoChinese });
            content.Controls.Add(grpDemo);

            // 3. Live Typing Sandbox
            var grpLive = new GroupBox
            {
                Text = "實戰打字測試框（切到英數或誤按 Shift 後，試打 u.3、tj0 、h94、su3 看看自動切回！）",
                Location = new Point(marginX, S(404)),
                Size = new Size(grpW, S(96)),
                BackColor = Color.White
            };

            int btnTestW = S(122);
            int btnGap = S(10);
            _txtLiveTest = new TextBox
            {
                Multiline = true,
                Location = new Point(S(16), S(26)),
                Size = new Size(grpW - S(32) - btnTestW - btnGap, S(58)),
                Font = new Font("Microsoft JhengHei UI", 11f)
            };

            _btnTestSwitch = new Button
            {
                Text = GetTestSwitchButtonText(_monitor.TargetIme),
                Location = new Point(grpW - S(16) - btnTestW, S(26)),
                Size = new Size(btnTestW, S(58)),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(14, 148, 136),
                ForeColor = Color.White,
                Font = new Font("Microsoft JhengHei UI", 9f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            _btnTestSwitch.FlatAppearance.BorderSize = 0;
            _btnTestSwitch.Click += (s, e) =>
            {
                _txtLiveTest.Focus();
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    _monitor.RunProtectedReplacement(() =>
                    {
                        Thread.Sleep(60);
                        string method;
                        bool ok = Win32Ime.SwitchToChinese(_monitor.SwitchFallback, _monitor.TargetIme, out method);
                        string targetText = Win32Ime.FormatTargetPreference(_monitor.TargetIme);
                        _monitor.RaiseConversion("手動測試", "英數模式", "", ok ? ("已切回 " + targetText) : "切換失敗", ok, method);
                    });
                });
            };

            grpLive.Controls.Add(_txtLiveTest);
            grpLive.Controls.Add(_btnTestSwitch);
            content.Controls.Add(grpLive);

            // 4. Conversion Log
            var grpLog = new GroupBox
            {
                Text = "最近轉換紀錄",
                Location = new Point(marginX, S(510)),
                Size = new Size(grpW, S(124)),
                BackColor = Color.White
            };

            _lstLog = new ListBox
            {
                Location = new Point(S(16), S(26)),
                Size = new Size(grpW - S(32), S(86)),
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Microsoft JhengHei UI", 9f)
            };
            grpLog.Controls.Add(_lstLog);
            content.Controls.Add(grpLog);

            Action layoutContent = () =>
            {
                int cw = Math.Max(S(640), content.ClientSize.Width);
                int w = cw - marginX * 2;
                grpSettings.Width = w;
                _cmbTargetIme.Width = Math.Max(S(200), w - S(128));
                _cmbFallback.Width = Math.Max(S(140), w - S(430));

                grpDemo.Width = w;
                _txtDemoInput.Width = Math.Max(S(200), w - S(114));

                grpLive.Width = w;
                _btnTestSwitch.Location = new Point(w - S(16) - btnTestW, S(26));
                _txtLiveTest.Width = Math.Max(S(200), w - S(32) - btnTestW - btnGap);

                grpLog.Width = w;
                int availLogH = Math.Max(S(110), content.ClientSize.Height - grpLog.Top - S(14));
                grpLog.Height = availLogH;
                _lstLog.Size = new Size(w - S(32), Math.Max(S(70), availLogH - S(38)));
            };
            content.Resize += (s, e) => layoutContent();

            this.ResumeLayout(false);
            this.PerformLayout();
            layoutHeaderRight();
            layoutContent();
        }

        private void InitializeTray()
        {
            _trayMenu = new ContextMenuStrip();

            _menuToggleEnable = new ToolStripMenuItem("啟用自動偵測修正", null, (s, e) =>
            {
                _chkEnabled.Checked = !_chkEnabled.Checked;
            });
            _menuToggleEnable.Checked = true;

            var menuOpen = new ToolStripMenuItem("開啟控制面板與測試區", null, (s, e) => ShowMainWindow());
            var menuConvertSel = new ToolStripMenuItem("選取文字立即轉換 (Ctrl+Alt+Z)", null, (s, e) => ConvertSelectionWorker());
            var menuUndo = new ToolStripMenuItem("還原上次自動轉換 (Ctrl+Alt+U)", null, (s, e) => _monitor.TryUndoLastConversionAsync());
            var menuCheckUpdate = new ToolStripMenuItem("檢查更新 / 一鍵更新 (v" + AutoUpdater.CurrentVersion + ")", null, (s, e) => CheckForUpdateInteractive(true));

            _menuStartup = new ToolStripMenuItem("開機自動啟動", null, (s, e) =>
            {
                _chkStartup.Checked = !_chkStartup.Checked;
            });
            _menuStartup.Checked = _chkStartup.Checked;

            var menuExit = new ToolStripMenuItem("結束程式", null, (s, e) =>
            {
                _allowExit = true;
                _trayIcon.Visible = false;
                Application.Exit();
            });

            _trayMenu.Items.Add(_menuToggleEnable);
            _trayMenu.Items.Add(menuOpen);
            _trayMenu.Items.Add(new ToolStripSeparator());
            _trayMenu.Items.Add(menuConvertSel);
            _trayMenu.Items.Add(menuUndo);
            _trayMenu.Items.Add(new ToolStripSeparator());
            _trayMenu.Items.Add(menuCheckUpdate);
            _trayMenu.Items.Add(_menuStartup);
            _trayMenu.Items.Add(new ToolStripSeparator());
            _trayMenu.Items.Add(menuExit);

            _trayIcon = new NotifyIcon
            {
                Icon = _iconActive,
                Text = "注音防亂碼小幫手 (監控中)",
                ContextMenuStrip = _trayMenu,
                Visible = true
            };
            _trayIcon.DoubleClick += (s, e) => ShowMainWindow();
        }

        private void WireEvents()
        {
            _chkEnabled.CheckedChanged += (s, e) =>
            {
                _monitor.Enabled = _chkEnabled.Checked;
                _menuToggleEnable.Checked = _chkEnabled.Checked;
                _engine.Reset();
                UpdateStatusBanner();
            };

            _chkAutoSwitch.CheckedChanged += (s, e) =>
            {
                _monitor.AutoSwitchIme = _chkAutoSwitch.Checked;
            };

            _chkPreserveUnderline.CheckedChanged += (s, e) =>
            {
                _monitor.PreserveImeUnderline = _chkPreserveUnderline.Checked;
            };

            _cmbTargetIme.SelectedIndexChanged += (s, e) =>
            {
                if (_cmbTargetIme.SelectedIndex == 0) _monitor.TargetIme = TargetImePreference.AsusSmartInput;
                else if (_cmbTargetIme.SelectedIndex == 1) _monitor.TargetIme = TargetImePreference.MicrosoftBopomofo;
                else _monitor.TargetIme = TargetImePreference.CurrentZhTwIme;
                SaveTargetIme(_monitor.TargetIme);
                _btnTestSwitch.Text = GetTestSwitchButtonText(_monitor.TargetIme);
                UpdateStatusBanner();
            };

            _cmbMinSyl.SelectedIndexChanged += (s, e) =>
            {
                int[] modes = { 0, 6, 8 };
                int idx = _cmbMinSyl.SelectedIndex;
                _engine.MinTriggerChars = (idx >= 0 && idx < modes.Length) ? modes[idx] : 0;
                _engine.Reset();
            };

            _cmbFallback.SelectedIndexChanged += (s, e) =>
            {
                if (_cmbFallback.SelectedIndex == 0) _monitor.SwitchFallback = ImeSwitchFallback.AutoDetect;
                else if (_cmbFallback.SelectedIndex == 1) _monitor.SwitchFallback = ImeSwitchFallback.RightShift;
                else if (_cmbFallback.SelectedIndex == 2) _monitor.SwitchFallback = ImeSwitchFallback.LeftShift;
                else if (_cmbFallback.SelectedIndex == 3) _monitor.SwitchFallback = ImeSwitchFallback.CtrlSpace;
                else _monitor.SwitchFallback = ImeSwitchFallback.ApiOnly;
            };

            this.HandleCreated += (s, e) =>
            {
                _monitor.ExcludedControlHandle = _txtDemoInput.Handle;
            };

            _chkStartup.CheckedChanged += (s, e) =>
            {
                SetStartupEnabled(_chkStartup.Checked);
                _menuStartup.Checked = _chkStartup.Checked;
            };

            _txtDemoInput.TextChanged += (s, e) => RunDemoPreview();
            _btnCheckUpdate.Click += (s, e) => CheckForUpdateInteractive(true);

            _monitor.ConversionOccurred += OnConversionOccurred;
            _monitor.ManualConvertRequested += ConvertSelectionWorker;

            // Refresh low-level keyboard/mouse hooks immediately on Windows Sleep/Modern Standby resume or Unlock
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            SystemEvents.SessionSwitch += OnSessionSwitch;

            _diagTimer = new System.Windows.Forms.Timer { Interval = 450 };
            _diagTimer.Tick += (s, e) =>
            {
                if (this.Visible && this.WindowState != FormWindowState.Minimized)
                {
                    _lblImeDiag.Text = Win32Ime.GetImeDiagnosticSummary(_monitor.TargetIme);
                }
            };
            _diagTimer.Start();

            this.FormClosing += (s, e) =>
            {
                if (!_allowExit && e.CloseReason == CloseReason.UserClosing)
                {
                    e.Cancel = true;
                    this.Hide();
                    if (!_shownMinimizeHint)
                    {
                        _shownMinimizeHint = true;
                        _trayIcon.ShowBalloonTip(2500, "注音防亂碼小幫手已在背景常駐",
                            "程式已縮到右下角系統匣繼續運作。點擊右鍵可設定或結束程式。", ToolTipIcon.Info);
                    }
                }
            };
        }

        private void UpdateStatusBanner()
        {
            string targetLabel = Win32Ime.FormatTargetPreference(_monitor.TargetIme);
            if (_monitor.Enabled)
            {
                _lblStatus.Text = "● 監控中（英數誤打注音 → 自動切回 " + targetLabel + "）";
                _lblStatus.ForeColor = Color.FromArgb(94, 234, 212);
                _trayIcon.Icon = _iconActive;
                _trayIcon.Text = "注音防亂碼小幫手 (" + targetLabel + ")";
            }
            else
            {
                _lblStatus.Text = "○ 已暫停監控";
                _lblStatus.ForeColor = Color.FromArgb(248, 113, 113);
                _trayIcon.Icon = _iconPaused;
                _trayIcon.Text = "注音防亂碼小幫手 (已暫停)";
            }
        }

        private void RunDemoPreview()
        {
            string raw = _txtDemoInput.Text;
            string zh, zy;
            if (_engine.TryConvertString(raw, out zh, out zy))
            {
                _lblDemoZhuyin.Text = "注音符號：" + zy;
                _lblDemoChinese.Text = "轉換結果：" + zh;
                _lblDemoChinese.ForeColor = Color.FromArgb(13, 148, 136);
            }
            else
            {
                _lblDemoZhuyin.Text = "注音符號：（非有效注音亂碼）";
                _lblDemoChinese.Text = "轉換結果：" + raw;
                _lblDemoChinese.ForeColor = Color.FromArgb(100, 116, 139);
            }
        }

        private void OnConversionOccurred(object sender, ConversionEventArgs e)
        {
            if (this.IsDisposed) return;
            try
            {
                this.BeginInvoke((Action)(() =>
                {
                    string switchTag = "";
                    if (e.Mode != "已還原")
                    {
                        if (e.ImeSwitched)
                            switchTag = string.IsNullOrEmpty(e.SwitchMethod)
                                ? " [已切回中文]"
                                : string.Format(" [已切回中文: {0}]", e.SwitchMethod);
                        else
                            switchTag = " [未切回中文]";
                    }
                    string entry = string.Format("[{0}] ({1}) {2}  →  {3}{4}",
                        DateTime.Now.ToString("HH:mm:ss"), e.Mode, e.RawText, e.ChineseText, switchTag);
                    _lstLog.Items.Insert(0, entry);
                    if (_lstLog.Items.Count > 100)
                        _lstLog.Items.RemoveAt(_lstLog.Items.Count - 1);

                    if (_chkNotify.Checked)
                    {
                        _trayIcon.ShowBalloonTip(1500, "注音防亂碼小幫手 - " + e.Mode,
                            string.Format("{0} → {1}{2}", e.RawText, e.ChineseText, switchTag), ToolTipIcon.None);
                    }
                }));
            }
            catch { }
        }

        /// <summary>
        /// Converts currently highlighted text in any active app via Ctrl+Alt+Z.
        /// </summary>
        private void ConvertSelectionWorker()
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                _monitor.RunProtectedReplacement(() =>
                {
                    Thread.Sleep(90);
                    Win32Ime.ReleaseModifiers();
                    Thread.Sleep(25);

                    string originalClip = null;
                    bool hadTextClip = false;
                    InvokeOnUi(() =>
                    {
                        try
                        {
                            if (Clipboard.ContainsText())
                            {
                                hadTextClip = true;
                                originalClip = Clipboard.GetText();
                            }
                            Clipboard.Clear();
                        }
                        catch { }
                    });

                    // Send Ctrl+C
                    Win32Ime.SendKeyChord(Win32Ime.VK_LCONTROL, 0x43); // 'C'

                    string selected = null;
                    for (int attempt = 0; attempt < 12; attempt++)
                    {
                        Thread.Sleep(20);
                        InvokeOnUi(() =>
                        {
                            try
                            {
                                if (Clipboard.ContainsText())
                                    selected = Clipboard.GetText();
                            }
                            catch { }
                        });
                        if (!string.IsNullOrEmpty(selected)) break;
                    }

                    if (!string.IsNullOrEmpty(selected))
                    {
                        string chinese, zhuyin;
                        if (_engine.TryConvertString(selected, out chinese, out zhuyin) && chinese != selected)
                        {
                            bool switched = false;
                            string method = "";
                            bool replayed = false;

                            // If preserve-underline is on and selection is pure Daqian Zhuyin (<= 60 keys),
                            // switch to Chinese first and replay into Microsoft Bopomofo so the dotted underline stays!
                            if (_monitor.PreserveImeUnderline && _monitor.AutoSwitchIme && selected.Length <= 60 && IsAllDaqianKeys(selected))
                            {
                                Win32Ime.TurnOffCapsLockIfOn();
                                switched = Win32Ime.SwitchToChinese(_monitor.SwitchFallback, _monitor.TargetIme, out method);
                                if (switched)
                                {
                                    Win32Ime.SendBackspaces(1); // deletes highlighted selection
                                    Thread.Sleep(25);
                                    Win32Ime.ReplayDaqianChars(selected);
                                    Thread.Sleep(20);
                                    replayed = true;
                                }
                            }

                            if (!replayed)
                            {
                                InvokeOnUi(() =>
                                {
                                    try { Clipboard.SetText(chinese); } catch { }
                                });
                                Thread.Sleep(20);
                                Win32Ime.SendKeyChord(Win32Ime.VK_LCONTROL, 0x56); // Ctrl+V
                                Thread.Sleep(55);

                                if (_monitor.AutoSwitchIme && !switched)
                                    switched = Win32Ime.SwitchToChinese(_monitor.SwitchFallback, _monitor.TargetIme, out method);
                            }

                            _monitor.RaiseConversion(replayed ? "選取虛線重組" : "選取轉換", selected, zhuyin, chinese, switched, method);
                        }
                    }

                    // Restore original clipboard text
                    if (hadTextClip && originalClip != null)
                    {
                        Thread.Sleep(35);
                        InvokeOnUi(() =>
                        {
                            try { Clipboard.SetText(originalClip); } catch { }
                        });
                    }
                });
            });
        }

        private static bool IsAllDaqianKeys(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c >= 'A' && c <= 'Z') c = (char)(c + 32);
                if (!ZhuyinEngine.IsZhuyinKey(c)) return false;
            }
            return true;
        }

        private void InvokeOnUi(Action action)
        {
            if (this.IsDisposed || !this.IsHandleCreated) return;
            try { this.Invoke(action); } catch { }
        }

        private void ShowMainWindow()
        {
            this.Show();
            if (this.WindowState == FormWindowState.Minimized)
                this.WindowState = FormWindowState.Normal;
            this.Activate();
        }

        private void ScheduleDailyUpdateCheck()
        {
            if (!AutoUpdater.ShouldRunDailyCheck())
                return;

            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    Thread.Sleep(8000);
                    CheckForUpdateInteractive(false);
                }
                catch { }
            });
        }

        private void CheckForUpdateInteractive(bool userInitiated)
        {
            if (_isUpdating) return;

            if (userInitiated && _pendingUpdate != null && _pendingUpdate.Available)
            {
                PromptAndApplyUpdate(_pendingUpdate);
                return;
            }

            _isUpdating = true;
            if (userInitiated)
            {
                InvokeOnUi(() =>
                {
                    _btnCheckUpdate.Enabled = false;
                    _btnCheckUpdate.Text = "檢查更新中...";
                    _lblUpdateStatus.Text = "正在連線 GitHub...";
                });
            }

            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    UpdateInfo info = AutoUpdater.CheckForUpdate();
                    AutoUpdater.MarkCheckedToday(info.LatestVersion);

                    InvokeOnUi(() =>
                    {
                        _isUpdating = false;
                        _btnCheckUpdate.Enabled = true;

                        if (info.Available)
                        {
                            _pendingUpdate = info;
                            _btnCheckUpdate.Text = "一鍵更新 v" + info.LatestVersion;
                            _btnCheckUpdate.BackColor = Color.FromArgb(217, 119, 6);
                            _lblUpdateStatus.Text = "發現新版 v" + info.LatestVersion + "！";

                            if (userInitiated)
                            {
                                PromptAndApplyUpdate(info);
                            }
                            else
                            {
                                string skipped = AutoUpdater.GetSkippedVersion();
                                if (!string.Equals(skipped, info.LatestVersion, StringComparison.OrdinalIgnoreCase))
                                {
                                    _trayIcon.ShowBalloonTip(3500,
                                        "ZhuyinAutoFix 發現新版本 v" + info.LatestVersion,
                                        "開啟視窗或右鍵選單點「檢查更新 / 一鍵更新」即可自動升級。",
                                        ToolTipIcon.Info);
                                }
                            }
                        }
                        else
                        {
                            _pendingUpdate = null;
                            _btnCheckUpdate.Text = "檢查並一鍵更新";
                            _btnCheckUpdate.BackColor = Color.FromArgb(14, 148, 136);
                            _lblUpdateStatus.Text = "已是最新版 v" + AutoUpdater.CurrentVersion;
                            if (userInitiated)
                            {
                                MessageBox.Show(
                                    string.Format("目前已經是最新版本 v{0}！\n（GitHub 最新版本：v{1}）",
                                        info.CurrentVersion, info.LatestVersion),
                                    "ZhuyinAutoFix 更新檢查",
                                    MessageBoxButtons.OK,
                                    MessageBoxIcon.Information);
                            }
                        }
                    });
                }
                catch (Exception ex)
                {
                    InvokeOnUi(() =>
                    {
                        _isUpdating = false;
                        _btnCheckUpdate.Enabled = true;
                        _btnCheckUpdate.Text = "檢查並一鍵更新";
                        _lblUpdateStatus.Text = userInitiated ? "檢查更新失敗" : "";
                        if (userInitiated)
                        {
                            MessageBox.Show("檢查更新失敗：\n" + ex.Message,
                                "ZhuyinAutoFix 更新檢查",
                                MessageBoxButtons.OK,
                                MessageBoxIcon.Warning);
                        }
                    });
                }
            });
        }

        private void PromptAndApplyUpdate(UpdateInfo info)
        {
            string notesPreview = string.IsNullOrWhiteSpace(info.Notes)
                ? "（無更新說明）"
                : (info.Notes.Length > 600 ? info.Notes.Substring(0, 600) + "\n..." : info.Notes);

            string msg = string.Format(
                "發現新版本 v{0}（目前版本 v{1}）\n\n更新內容：\n{2}\n\n" +
                "按「是 (Yes)」立即一鍵下載、自動驗證並覆蓋重啟；\n" +
                "按「否 (No)」先略過此版本提醒；\n" +
                "按「取消 (Cancel)」稍後再說。",
                info.LatestVersion, info.CurrentVersion, notesPreview);

            DialogResult dr = MessageBox.Show(
                this.Visible ? (IWin32Window)this : null,
                msg,
                "發現新版本 v" + info.LatestVersion + " - 一鍵更新",
                MessageBoxButtons.YesNoCancel,
                MessageBoxIcon.Information);

            if (dr == DialogResult.No)
            {
                AutoUpdater.SetSkippedVersion(info.LatestVersion);
                _lblUpdateStatus.Text = "已略過 v" + info.LatestVersion;
                return;
            }
            if (dr != DialogResult.Yes)
                return;

            if (string.IsNullOrEmpty(info.AssetUrl))
            {
                if (!string.IsNullOrEmpty(info.ReleaseUrl))
                {
                    try { System.Diagnostics.Process.Start(info.ReleaseUrl); } catch { }
                }
                MessageBox.Show("此 Release 未附加可下載檔案，已為您開啟 GitHub 發布頁面。",
                    "ZhuyinAutoFix 更新", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            _isUpdating = true;
            _btnCheckUpdate.Enabled = false;
            _btnCheckUpdate.Text = "正在更新...";
            _lblUpdateStatus.Text = "準備下載新版...";

            bool relaunchMin = _startedMinimized && !this.Visible;
            string exePath = Application.ExecutablePath;

            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    AutoUpdater.DownloadAndLaunchUpdate(info, exePath, relaunchMin, status =>
                    {
                        InvokeOnUi(() => _lblUpdateStatus.Text = status);
                    });

                    // Updater script started -> cleanly exit this process so the script can swap & relaunch!
                    InvokeOnUi(() =>
                    {
                        _allowExit = true;
                        if (_trayIcon != null) _trayIcon.Visible = false;
                        _monitor.Stop();
                        Application.Exit();
                    });
                }
                catch (Exception ex)
                {
                    InvokeOnUi(() =>
                    {
                        _isUpdating = false;
                        _btnCheckUpdate.Enabled = true;
                        _btnCheckUpdate.Text = "一鍵更新 v" + info.LatestVersion;
                        _lblUpdateStatus.Text = "更新失敗，原版未受影響";
                        MessageBox.Show(
                            "一鍵更新失敗（原程式未受任何影響）：\n" + ex.Message,
                            "ZhuyinAutoFix 更新失敗",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Error);
                    });
                }
            });
        }

        private static string GetTestSwitchButtonText(TargetImePreference target)
        {
            if (target == TargetImePreference.AsusSmartInput && Win32Ime.IsAsusSmartInputInstalled())
                return "測試切回\n華碩混合";
            if (target == TargetImePreference.MicrosoftBopomofo)
                return "測試切回\n微軟注音";
            return "測試切回中文";
        }

        private static TargetImePreference LoadSavedTargetIme(bool hasAsus)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(SettingsRegKey, false))
                {
                    if (key != null)
                    {
                        object val = key.GetValue("TargetIme");
                        if (val != null)
                        {
                            TargetImePreference parsed;
                            if (Enum.TryParse(val.ToString(), true, out parsed))
                                return parsed;
                        }
                    }
                }
            }
            catch { }
            return hasAsus ? TargetImePreference.AsusSmartInput : TargetImePreference.CurrentZhTwIme;
        }

        private static void SaveTargetIme(TargetImePreference target)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(SettingsRegKey))
                {
                    if (key != null)
                        key.SetValue("TargetIme", target.ToString());
                }
            }
            catch { }
        }

        private static bool IsStartupEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(StartupRegKey, false))
                {
                    if (key == null) return false;
                    object val = key.GetValue(AppName);
                    return val != null && !string.IsNullOrEmpty(val.ToString());
                }
            }
            catch { return false; }
        }

        private static void SetStartupEnabled(bool enable)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(StartupRegKey, true))
                {
                    if (key == null) return;
                    if (enable)
                        key.SetValue(AppName, "\"" + Application.ExecutablePath + "\" --minimized");
                    else
                        key.DeleteValue(AppName, false);
                }
            }
            catch { }
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume)
            {
                BeginInvokeOnUi(() => _monitor.RefreshAfterWake());
            }
        }

        private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason == SessionSwitchReason.SessionUnlock || e.Reason == SessionSwitchReason.ConsoleConnect)
            {
                BeginInvokeOnUi(() => _monitor.RefreshAfterWake());
            }
        }

        private void BeginInvokeOnUi(Action action)
        {
            if (this.IsDisposed || !this.IsHandleCreated) return;
            try { this.BeginInvoke(action); } catch { }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try
                {
                    SystemEvents.PowerModeChanged -= OnPowerModeChanged;
                    SystemEvents.SessionSwitch -= OnSessionSwitch;
                }
                catch { }
                if (_diagTimer != null) _diagTimer.Dispose();
                if (_trayIcon != null) _trayIcon.Dispose();
                if (_trayMenu != null) _trayMenu.Dispose();
                if (_monitor != null) _monitor.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
