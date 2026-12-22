using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Windows.Forms;

namespace AntigravitySwitcher
{
    internal sealed class KpiCard : Control
    {
        private string _title = "";
        private string _value = "—";
        private string _sub = "";
        private Color _accent = Theme.AccentBlue;
        private bool _valueLtr;

        public KpiCard()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.BgWindow;
        }

        public void SetData(string title, string value, string sub, Color accent, bool valueLtr)
        {
            if (_title == title && _value == value && _sub == sub && _accent == accent && _valueLtr == valueLtr)
                return;
            _title = title;
            _value = value;
            _sub = sub;
            _accent = accent;
            _valueLtr = valueLtr;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            bool rtl = I18n.IsRtl;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath path = Theme.CreateRoundRect(rect, 10))
            {
                using (var bg = new SolidBrush(Theme.BgCard)) g.FillPath(bg, path);
                using (var pen = new Pen(Theme.Border)) g.DrawPath(pen, path);
            }

            // Tiny accent dot (top-right in RTL, top-left in LTR)
            int dotX = rtl ? (Width - 20) : 13;
            using (var db = new SolidBrush(_accent))
            {
                g.FillEllipse(db, dotX, 14, 7, 7);
            }

            using (Font fTitle = Theme.CreateFont(8.1f, FontStyle.Regular))
            using (Font fVal = _valueLtr ? Theme.CreateMonoFont(9.8f, FontStyle.Bold) : Theme.CreateFont(10.3f, FontStyle.Bold))
            using (Font fSub = Theme.CreateFont(7.8f, FontStyle.Regular))
            {
                Rectangle titleRect = rtl
                    ? new Rectangle(12, 9, Width - 38, 18)
                    : new Rectangle(26, 9, Width - 38, 18);

                TextFormatFlags tf = (rtl ? (TextFormatFlags.Right | TextFormatFlags.RightToLeft) : TextFormatFlags.Left) |
                                     TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
                TextRenderer.DrawText(g, _title, fTitle, titleRect, Theme.TextMuted, tf);

                TextFormatFlags vf = ((_valueLtr || !rtl)
                    ? ((rtl ? TextFormatFlags.Right : TextFormatFlags.Left) | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine)
                    : (TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.RightToLeft | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine)) | TextFormatFlags.NoPrefix;
                TextRenderer.DrawText(g, _value, fVal, new Rectangle(12, 29, Width - 24, 22), Theme.TextPrimary, vf);

                TextRenderer.DrawText(g, _sub, fSub, new Rectangle(12, 51, Width - 24, 16), Theme.TextSecondary, tf);
            }
        }
    }

    internal sealed class MainForm : Form
    {
        private enum UpdateCheckState
        {
            Idle,
            Checking,
            UpToDate,
            UpdateAvailable,
            Error
        }

        private readonly ProfileStore _store;
        private SwitcherConfig _config;

        private readonly Panel _header;
        private readonly Panel _body;
        private readonly Panel _sectionBar;
        private readonly Panel _dock;
        private readonly Label _titleLabel;
        private readonly Panel _versionBadge;
        private readonly Label _subtitleLabel;
        private readonly Label _sectionHint;
        private readonly Label _lblTray;
        private readonly ModernButton _btnAdd;
        private readonly ModernButton _btnSync;
        private readonly ModernButton _btnDataFolder;
        private readonly ModernButton _btnBrowseExe;
        private readonly ModernButton _btnPlugin;
        private readonly ModernSelectBox _themeSelect;
        private readonly ModernSelectBox _langSelect;
        private readonly ModernButton _btnPrivacy;
        private readonly UpdateStatusButton _btnUpdate;
        private readonly KpiCard _kpiCount;
        private readonly KpiCard _kpiActive;
        private readonly KpiCard _kpiQuota;
        private readonly Panel _kpiRow;
        private readonly NoHScrollPanel _cardsHost;
        private readonly Label _sectionLabel;
        private readonly ModernToggle _trayToggle;
        private readonly ModernToggle _autoUpdateToggle;
        private readonly Label _lblAutoUpdate;
        private readonly NotifyIcon _trayIcon;
        private ContextMenuStrip _trayMenu;
        private readonly Timer _statusTimer;

        private string _lastCardsSignature = "";
        private readonly HashSet<string> _syncingIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly object _syncingIdsLock = new object();
        private volatile bool _isSyncAllRunning;
        private volatile bool _isSwitchRunning;
        private volatile bool _isCheckingUpdate;
        private bool _isUpdateDialogOpen;
        private bool _pendingAppearanceApply;
        private bool _pendingTrayMenuRebuild;
        private bool _suppressTrayToggleEvent;
        private bool _suppressAutoUpdateToggleEvent;
        private bool _startupUpdateChecked;
        private UpdateCheckState _updateState = UpdateCheckState.Idle;
        private UpdateInfo _availableUpdate;
        private DateTime _lastConfigWriteUtc = DateTime.MinValue;
        private bool _allowExit;
        private readonly PictureBox _logoBox;
        private readonly Icon _appIcon;
        private readonly System.Threading.EventWaitHandle _showWindowEvent;
        private System.Threading.RegisteredWaitHandle _showWindowWaitHandle;

        public MainForm(ProfileStore store, SwitcherConfig config, string startupWarning, bool startInTray)
        {
            _store = store;
            _config = config;
            _lastConfigWriteUtc = _store.GetConfigWriteTimeUtc();

            Theme.EnsureFontsLoaded();
            I18n.SetLanguage(_config.Language);
            Theme.ApplyMode(_config.ThemeMode);

            Text = "Antigravity Switcher v" + Program.GetAppVersion();
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(960, 560);
            Size = new Size(960, 650);
            RightToLeft = RightToLeft.No;
            RightToLeftLayout = false;
            Font = Theme.GetCachedFont(9.5f, FontStyle.Regular);
            BackColor = Theme.BgWindow;
            ForeColor = Theme.TextPrimary;
            DoubleBuffered = true;

            Load += (s, e) => Theme.ApplyDarkTitleBar(this);
            Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnSystemPreferenceChanged;

            _appIcon = Theme.LoadAppIcon();
            Icon = _appIcon;

            // Register SingleInstance wake-up event so relaunching the exe restores the tray window
            bool eventCreated;
            _showWindowEvent = new System.Threading.EventWaitHandle(
                false,
                System.Threading.EventResetMode.AutoReset,
                Program.ShowWindowEventName,
                out eventCreated
            );
            _showWindowWaitHandle = System.Threading.ThreadPool.RegisterWaitForSingleObject(
                _showWindowEvent,
                (state, timedOut) =>
                {
                    if (!IsDisposed && IsHandleCreated)
                    {
                        try { BeginInvoke(new Action(RestoreFromTray)); } catch { }
                    }
                },
                null,
                -1,
                false
            );

            // 1. Modern Header Bar (no process status pill; Theme select box pinned far-right!)
            _header = new Panel
            {
                Dock = DockStyle.Top,
                Height = 82,
                BackColor = Theme.BgHeader
            };
            Theme.EnableDoubleBuffering(_header);
            _header.Paint += (s, e) =>
            {
                using (var pen = new Pen(Theme.Border))
                {
                    e.Graphics.DrawLine(pen, 0, _header.Height - 1, _header.Width, _header.Height - 1);
                }
            };

            _logoBox = new PictureBox
            {
                Image = Theme.CreateAppEmblem(84),
                Size = new Size(44, 44),
                SizeMode = PictureBoxSizeMode.Zoom,
                Location = new Point(19, 19),
                BackColor = Color.Transparent
            };

            _titleLabel = new Label
            {
                Text = "Antigravity Switcher",
                ForeColor = Theme.TextPrimary,
                Font = Theme.GetCachedMonoFont(13.5f, FontStyle.Bold),
                AutoSize = true,
                Location = new Point(72, 16),
                BackColor = Color.Transparent
            };

            _versionBadge = new Panel
            {
                Size = new Size(58, 22),
                BackColor = Color.Transparent,
                Cursor = Cursors.Hand
            };
            Theme.EnableDoubleBuffering(_versionBadge);
            _versionBadge.Click += (s, e) => CheckForUpdatesAsync(true);
            _versionBadge.Paint += (s, e) =>
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                var rf = new RectangleF(0.5f, 0.5f, _versionBadge.Width - 1.5f, _versionBadge.Height - 1.5f);
                using (GraphicsPath path = Theme.CreateRoundRect(rf, 10))
                {
                    using (var b = new SolidBrush(Theme.VersionBadgeBg)) g.FillPath(b, path);
                    using (var p = new Pen(Theme.VersionBadgeBorder)) g.DrawPath(p, path);
                }
                using (Font vf = Theme.CreateMonoFont(8f, FontStyle.Bold))
                {
                    TextRenderer.DrawText(g, "v" + Program.GetAppVersion(), vf, _versionBadge.ClientRectangle,
                        Theme.AccentCyan, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
                }
            };

            _subtitleLabel = new Label
            {
                ForeColor = Theme.TextMuted,
                Font = Theme.GetCachedFont(8.4f, FontStyle.Regular),
                AutoSize = true,
                Location = new Point(73, 45),
                BackColor = Color.Transparent,
                UseMnemonic = false
            };

            // Far right corner: Modern Theme Select Box (icon + text + chevron)
            _themeSelect = new ModernSelectBox
            {
                Size = new Size(106, 32),
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            _themeSelect.Click += (s, e) => ShowThemeMenu();

            // Next to Theme: Language Select Box (flag icon + text + chevron)
            _langSelect = new ModernSelectBox
            {
                Size = new Size(116, 32),
                IconKind = SelectIcon.FlagIR,
                IconColor = Theme.AccentCyan,
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            _langSelect.Click += (s, e) => ShowLanguageMenu();

            // Next to Language: Privacy toggle pill
            _btnPrivacy = new ModernButton
            {
                Size = new Size(88, 32),
                Font = Theme.GetCachedFont(8.2f, FontStyle.Bold),
                CornerRadius = 9,
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            _btnPrivacy.Click += (s, e) => TogglePrivacyMode();

            // Next to Privacy: Update status indicator light + check/install button
            _btnUpdate = new UpdateStatusButton
            {
                Size = new Size(140, 32),
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            _btnUpdate.Click += (s, e) => CheckForUpdatesAsync(true);

            _header.Controls.AddRange(new Control[]
            {
                _logoBox, _titleLabel, _versionBadge, _subtitleLabel, _themeSelect, _langSelect, _btnPrivacy, _btnUpdate
            });

            Action layoutHeader = () =>
            {
                _versionBadge.Location = new Point(_titleLabel.Right + 8, 21);
                _themeSelect.Location = new Point(_header.ClientSize.Width - 20 - _themeSelect.Width, 25);
                _langSelect.Location = new Point(_themeSelect.Left - 8 - _langSelect.Width, 25);
                _btnPrivacy.Location = new Point(_langSelect.Left - 8 - _btnPrivacy.Width, 25);
                _btnUpdate.Location = new Point(_btnPrivacy.Left - 8 - _btnUpdate.Width, 25);
            };
            _header.Layout += (s, e) => layoutHeader();
            _header.Resize += (s, e) => layoutHeader();

            // 2. Main Body
            _body = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.BgWindow,
                Padding = new Padding(20, 16, 20, 12)
            };
            Theme.EnableDoubleBuffering(_body);

            _kpiRow = new Panel
            {
                Dock = DockStyle.Top,
                Height = 76,
                BackColor = Theme.BgWindow
            };
            _kpiQuota = new KpiCard();
            _kpiActive = new KpiCard();
            _kpiCount = new KpiCard();
            _kpiRow.Controls.AddRange(new Control[] { _kpiQuota, _kpiActive, _kpiCount });
            _kpiRow.Resize += (s, e) => LayoutKpiCards();

            _sectionBar = new Panel
            {
                Dock = DockStyle.Top,
                Height = 36,
                BackColor = Theme.BgWindow
            };
            _sectionLabel = new Label
            {
                AutoSize = false,
                Width = 260,
                Height = 36,
                Font = Theme.GetCachedFont(9.5f, FontStyle.Bold),
                ForeColor = Theme.TextSecondary
            };
            _sectionHint = new Label
            {
                AutoSize = false,
                Width = 400,
                Height = 36,
                Font = Theme.GetCachedFont(8f, FontStyle.Regular),
                ForeColor = Theme.TextMuted
            };
            _sectionBar.Controls.Add(_sectionHint);
            _sectionBar.Controls.Add(_sectionLabel);
            _sectionBar.Resize += (s, e) => LayoutSectionBar();

            // Vertical-only scrollable cards host (guaranteed ZERO horizontal scrollbar!)
            _cardsHost = new NoHScrollPanel
            {
                BackColor = Theme.BgWindow,
                Dock = DockStyle.Fill,
                Padding = new Padding(0, 4, 0, 4)
            };
            _cardsHost.Resize += (s, e) => LayoutAccountCards();

            _body.Controls.Add(_cardsHost);
            _body.Controls.Add(_sectionBar);
            _body.Controls.Add(_kpiRow);

            // 3. Modern Bottom Dock
            _dock = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 62,
                BackColor = Theme.BgDock
            };
            Theme.EnableDoubleBuffering(_dock);
            _dock.Paint += (s, e) =>
            {
                using (var pen = new Pen(Theme.Border))
                {
                    e.Graphics.DrawLine(pen, 0, 0, _dock.Width, 0);
                }
            };

            _btnAdd = new ModernButton
            {
                Location = new Point(20, 13),
                Size = new Size(128, 36),
                Font = Theme.GetCachedFont(9.6f, FontStyle.Bold),
                CornerRadius = 9
            };
            _btnAdd.Click += (s, e) => AddProfile();

            _btnSync = new ModernButton
            {
                Location = new Point(156, 13),
                Size = new Size(126, 36),
                CornerRadius = 9
            };
            _btnSync.Click += (s, e) => SyncAllProfilesAsync();

            _btnPlugin = new ModernButton
            {
                Location = new Point(290, 13),
                Size = new Size(158, 36),
                Font = Theme.GetCachedFont(8.5f, FontStyle.Bold),
                CornerRadius = 9
            };
            _btnPlugin.Click += (s, e) => HandleAntigravityPluginClick();

            _btnDataFolder = new ModernButton
            {
                Location = new Point(454, 13),
                Size = new Size(92, 36),
                CornerRadius = 9
            };
            _btnDataFolder.Click += (s, e) => OpenDataFolder();

            _btnBrowseExe = new ModernButton
            {
                Location = new Point(552, 13),
                Size = new Size(86, 36),
                CornerRadius = 9
            };
            _btnBrowseExe.Click += (s, e) => BrowseAntigravityExe();

            _autoUpdateToggle = new ModernToggle
            {
                Checked = _config.AutoCheckUpdates,
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            _autoUpdateToggle.CheckedChanged += (s, e) =>
            {
                if (_suppressAutoUpdateToggleEvent) return;
                bool desired = _autoUpdateToggle.Checked;
                if (!MutateConfigLocked(cfg => { cfg.AutoCheckUpdates = desired; }, true))
                {
                    _suppressAutoUpdateToggleEvent = true;
                    try { _autoUpdateToggle.Checked = !desired; }
                    finally { _suppressAutoUpdateToggleEvent = false; }
                }
            };

            _lblAutoUpdate = new Label
            {
                AutoSize = true,
                Font = Theme.GetCachedFont(8.2f, FontStyle.Regular),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Cursor = Cursors.Hand
            };
            _lblAutoUpdate.Click += (s, e) => _autoUpdateToggle.Checked = !_autoUpdateToggle.Checked;

            _trayToggle = new ModernToggle
            {
                Checked = _config.CloseToTray,
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            _trayToggle.CheckedChanged += (s, e) =>
            {
                if (_suppressTrayToggleEvent) return;
                bool desired = _trayToggle.Checked;
                if (!MutateConfigLocked(cfg => { cfg.CloseToTray = desired; }, true))
                {
                    _suppressTrayToggleEvent = true;
                    try { _trayToggle.Checked = !desired; }
                    finally { _suppressTrayToggleEvent = false; }
                }
            };

            _lblTray = new Label
            {
                AutoSize = true,
                Font = Theme.GetCachedFont(8.2f, FontStyle.Regular),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Cursor = Cursors.Hand
            };
            _lblTray.Click += (s, e) => _trayToggle.Checked = !_trayToggle.Checked;

            _dock.Controls.AddRange(new Control[]
            {
                _btnAdd, _btnSync, _btnPlugin, _btnDataFolder, _btnBrowseExe,
                _autoUpdateToggle, _lblAutoUpdate, _trayToggle, _lblTray
            });

            _dock.Layout += (s, e) => LayoutDock();
            _dock.Resize += (s, e) => LayoutDock();

            Controls.Add(_body);
            Controls.Add(_dock);
            Controls.Add(_header);

            _trayIcon = new NotifyIcon
            {
                Icon = Icon,
                Text = "Antigravity Switcher v" + Program.GetAppVersion(),
                Visible = true
            };
            _trayIcon.DoubleClick += (s, e) => RestoreFromTray();
            _trayIcon.BalloonTipClicked += (s, e) =>
            {
                if (_availableUpdate != null && _availableUpdate.IsUpdateAvailable)
                {
                    RestoreFromTray();
                    OpenUpdateDialog();
                }
            };

            // Auto-detect newly signed-in Gmail names and external updates (plugin / --switch / --sync-all)
            _statusTimer = new Timer { Interval = 2500 };
            _statusTimer.Tick += (s, e) =>
            {
                bool reloaded = ReloadConfigIfChangedOnDisk(true);
                bool emailChanged = false;
                if (!_isSwitchRunning && !_isSyncAllRunning && !HasAnySyncing())
                {
                    // Non-blocking lock attempt (0 ms): never stall the UI thread if an external
                    // CLI/plugin process holds the lock; the next tick retries.
                    emailChanged = _store.RefreshAccountEmailsLocked(ref _config, ProfileStore.GetDefaultAntigravityDataDir(), 0);
                    if (emailChanged)
                    {
                        _lastConfigWriteUtc = _store.GetConfigWriteTimeUtc();
                    }
                }
                if (reloaded || emailChanged)
                {
                    RefreshProfilesUi(reloaded);
                }
            };
            _statusTimer.Start();

            ApplyThemeAndLanguage();

            if (!string.IsNullOrEmpty(startupWarning))
            {
                Shown += (s, e) => ModernDialog.ShowInfo(this, Text, startupWarning, ModernDialogKind.Warning);
            }

            if (startInTray)
            {
                WindowState = FormWindowState.Minimized;
                ShowInTaskbar = false;
                Shown += (s, e) => Hide();
            }

            Shown += (s, e) =>
            {
                if (_startupUpdateChecked) return;
                _startupUpdateChecked = true;
                if (_config.AutoCheckUpdates)
                {
                    CheckForUpdatesAsync(false);
                }
            };
        }

        private void LayoutDock()
        {
            _trayToggle.Location = new Point(_dock.ClientSize.Width - 20 - _trayToggle.Width, 21);
            _lblTray.Location = new Point(_trayToggle.Left - 6 - _lblTray.Width, 22);
            _autoUpdateToggle.Location = new Point(_lblTray.Left - 14 - _autoUpdateToggle.Width, 21);
            _lblAutoUpdate.Location = new Point(_autoUpdateToggle.Left - 6 - _lblAutoUpdate.Width, 22);
        }

        private void LayoutSectionBar()
        {
            int w = _sectionBar.ClientSize.Width;
            bool rtl = I18n.IsRtl;
            if (rtl)
            {
                _sectionLabel.SetBounds(w - 260, 0, 260, 36);
                _sectionLabel.TextAlign = ContentAlignment.BottomLeft; // WinForms mirrors Left<->Right when RightToLeft.Yes
                _sectionLabel.RightToLeft = RightToLeft.Yes;
                _sectionLabel.Padding = new Padding(0, 0, 0, 4);

                _sectionHint.SetBounds(0, 0, Math.Max(100, w - 270), 36);
                _sectionHint.TextAlign = ContentAlignment.BottomRight; // Mirrors to Left edge
                _sectionHint.RightToLeft = RightToLeft.Yes;
                _sectionHint.Padding = new Padding(0, 0, 0, 5);
            }
            else
            {
                _sectionLabel.SetBounds(0, 0, 260, 36);
                _sectionLabel.TextAlign = ContentAlignment.BottomLeft;
                _sectionLabel.RightToLeft = RightToLeft.No;
                _sectionLabel.Padding = new Padding(0, 0, 0, 4);

                _sectionHint.SetBounds(270, 0, Math.Max(100, w - 270), 36);
                _sectionHint.TextAlign = ContentAlignment.BottomRight;
                _sectionHint.RightToLeft = RightToLeft.No;
                _sectionHint.Padding = new Padding(0, 0, 0, 5);
            }
        }

        private void LayoutKpiCards()
        {
            int totalW = _kpiRow.ClientSize.Width;
            if (totalW <= 0) return;
            int gap = 12;
            int cardW = (totalW - (gap * 2)) / 3;
            int h = _kpiRow.ClientSize.Height;

            if (I18n.IsRtl)
            {
                _kpiQuota.SetBounds(0, 0, cardW, h);
                _kpiActive.SetBounds(cardW + gap, 0, cardW, h);
                _kpiCount.SetBounds((cardW + gap) * 2, 0, totalW - ((cardW + gap) * 2), h);
            }
            else
            {
                _kpiCount.SetBounds(0, 0, cardW, h);
                _kpiActive.SetBounds(cardW + gap, 0, cardW, h);
                _kpiQuota.SetBounds((cardW + gap) * 2, 0, totalW - ((cardW + gap) * 2), h);
            }
        }

        private void LayoutAccountCards()
        {
            // Compute card width accurately accounting for vertical scrollbar so horizontal scroll NEVER triggers
            int totalContentH = 8;
            foreach (Control c in _cardsHost.Controls)
            {
                if (c is AccountCard) totalContentH += c.Height + 10;
            }
            bool needsVScroll = totalContentH > _cardsHost.ClientSize.Height;
            int reserve = needsVScroll ? (SystemInformation.VerticalScrollBarWidth + 4) : 2;
            int availW = Math.Max(280, _cardsHost.Width - reserve);

            _cardsHost.SuspendLayout();
            try
            {
                int docY = 4;
                foreach (Control c in _cardsHost.Controls)
                {
                    var card = c as AccountCard;
                    if (card == null) continue;
                    int drawY = docY + _cardsHost.AutoScrollPosition.Y;
                    card.SetBounds(0, drawY, availW, card.Height);
                    docY += card.Height + 10;
                }
                _cardsHost.AutoScrollMinSize = new Size(0, docY);
            }
            finally
            {
                _cardsHost.ResumeLayout(false);
            }
        }

        private void OnSystemPreferenceChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try
            {
                BeginInvoke(new Action(() =>
                {
                    if (IsDisposed || Disposing) return;
                    if (!string.Equals(Theme.NormalizeMode(_config.ThemeMode), "system", StringComparison.Ordinal)) return;
                    if (Application.OpenForms.Count > 1)
                    {
                        _pendingAppearanceApply = true;
                        return;
                    }
                    _pendingAppearanceApply = false;
                    Theme.ApplyMode("system");
                    ApplyThemeAndLanguage();
                }));
            }
            catch { }
        }

        private bool ReloadConfigIfChangedOnDisk(bool applyUiIfAppearanceChanged)
        {
            DateTime writeUtc = _store.GetConfigWriteTimeUtc();
            if (writeUtc == DateTime.MinValue || writeUtc == _lastConfigWriteUtc)
            {
                if (applyUiIfAppearanceChanged && _pendingAppearanceApply && Application.OpenForms.Count <= 1)
                {
                    _pendingAppearanceApply = false;
                    I18n.SetLanguage(_config.Language);
                    Theme.ApplyMode(_config.ThemeMode);
                    ApplyThemeAndLanguage();
                }
                return false;
            }

            SwitcherConfig latest = _store.TryReloadExisting();
            if (latest == null) return false;

            bool langChanged = !string.Equals(I18n.Normalize(latest.Language), I18n.Normalize(_config.Language), StringComparison.OrdinalIgnoreCase);
            bool themeChanged = !string.Equals(Theme.NormalizeMode(latest.ThemeMode), Theme.NormalizeMode(_config.ThemeMode), StringComparison.OrdinalIgnoreCase);
            bool privacyChanged = latest.PrivacyMode != _config.PrivacyMode;
            _config = latest;
            _lastConfigWriteUtc = writeUtc;

            if (_trayToggle.Checked != _config.CloseToTray)
            {
                _suppressTrayToggleEvent = true;
                try { _trayToggle.Checked = _config.CloseToTray; }
                finally { _suppressTrayToggleEvent = false; }
            }
            if (_autoUpdateToggle.Checked != _config.AutoCheckUpdates)
            {
                _suppressAutoUpdateToggleEvent = true;
                try { _autoUpdateToggle.Checked = _config.AutoCheckUpdates; }
                finally { _suppressAutoUpdateToggleEvent = false; }
            }
            if (privacyChanged)
            {
                ApplyPrivacyButtonStyle();
            }

            bool modalOpen = Application.OpenForms.Count > 1;
            if (langChanged || themeChanged)
            {
                _pendingAppearanceApply = true;
            }
            if (applyUiIfAppearanceChanged && _pendingAppearanceApply && !modalOpen)
            {
                _pendingAppearanceApply = false;
                I18n.SetLanguage(_config.Language);
                Theme.ApplyMode(_config.ThemeMode);
                ApplyThemeAndLanguage();
            }
            return true;
        }

        private void ApplyPrivacyButtonStyle()
        {
            _btnPrivacy.Text = _config.PrivacyMode ? I18n.T("نمایش ایمیل", "Show Emails") : I18n.T("مخفی‌سازی", "Hide Emails");
            _btnPrivacy.AccessibleName = _btnPrivacy.Text;
            _btnPrivacy.FillColor = _config.PrivacyMode ? Theme.AccentAmberBg : Theme.BgSurface;
            _btnPrivacy.HoverFillColor = _config.PrivacyMode ? Theme.PrivacyActiveHover : Theme.BgCardHover;
            _btnPrivacy.BorderColor = _config.PrivacyMode ? Theme.AccentAmber : Theme.Border;
            _btnPrivacy.TextColor = _config.PrivacyMode ? Theme.AccentAmber : Theme.TextSecondary;
            _btnPrivacy.Invalidate();
        }

        private bool MutateConfigLocked(Action<SwitcherConfig> mutator, bool showErrorDialog)
        {
            SwitcherConfig updated;
            string err;
            if (_store.MutateConfigLocked(mutator, 3000, out updated, out err))
            {
                _config = updated;
                _lastConfigWriteUtc = _store.GetConfigWriteTimeUtc();
                return true;
            }
            if (showErrorDialog && !IsDisposed && IsHandleCreated && !string.IsNullOrEmpty(err))
            {
                ModernDialog.ShowInfo(
                    this,
                    Text,
                    I18n.T("ذخیرهٔ تنظیمات ناموفق بود:\n", "Failed to save settings:\n") + err,
                    ModernDialogKind.Error
                );
            }
            return false;
        }

        private void DisposeMenuOnClose(ContextMenuStrip menu)
        {
            if (menu == null) return;
            menu.Closed += (s, e) =>
            {
                Action disposeAction = () =>
                {
                    foreach (ToolStripItem item in menu.Items)
                    {
                        if (item.Image != null)
                        {
                            try { item.Image.Dispose(); } catch { }
                            item.Image = null;
                        }
                    }
                    menu.Dispose();
                };
                if (!IsDisposed && IsHandleCreated)
                {
                    try { BeginInvoke(disposeAction); } catch { }
                }
                else
                {
                    disposeAction();
                }
            };
        }

        private void ShowThemeMenu()
        {
            var menu = Theme.CreateDarkMenu();
            DisposeMenuOnClose(menu);
            string cur = Theme.NormalizeMode(_config.ThemeMode);

            Action<string, string, SelectIcon> addChoice = (modeKey, label, iconKind) =>
            {
                bool active = cur == modeKey;
                Color ic = active ? Theme.AccentBlue : Theme.TextSecondary;
                var item = new ToolStripMenuItem(label, Theme.CreateVectorIconBitmap(iconKind, ic, 16));
                if (active)
                {
                    item.Font = Theme.GetCachedFont(9f, FontStyle.Bold);
                    item.ForeColor = Theme.AccentBlue;
                }
                item.Click += (s, e) => SetThemeMode(modeKey);
                menu.Items.Add(item);
            };

            addChoice("dark", I18n.T("تاریک (Dark)", "Dark"), SelectIcon.Moon);
            addChoice("light", I18n.T("روشن (Light)", "Light"), SelectIcon.Sun);
            addChoice("system", I18n.T("مطابق سیستم (System)", "System"), SelectIcon.Monitor);

            int menuX = _themeSelect.Right - Math.Max(menu.PreferredSize.Width, _themeSelect.Width);
            menu.Show(PointToScreen(new Point(_header.Left + menuX, _header.Top + _themeSelect.Bottom + 4)));
        }

        private void ShowLanguageMenu()
        {
            var menu = Theme.CreateDarkMenu();
            DisposeMenuOnClose(menu);
            menu.ImageScalingSize = new Size(18, 14);
            string cur = I18n.Normalize(_config.Language);

            Action<string, string, SelectIcon> addLang = (langKey, label, flagIcon) =>
            {
                bool active = cur == langKey;
                var item = new ToolStripMenuItem(label, Theme.CreateVectorIconBitmap(flagIcon, Color.White, 18));
                if (active)
                {
                    item.Font = Theme.GetCachedFont(9f, FontStyle.Bold);
                    item.ForeColor = Theme.AccentBlue;
                }
                item.Click += (s, e) => SetLanguage(langKey);
                menu.Items.Add(item);
            };

            addLang("fa", "فارسی (Persian)", SelectIcon.FlagIR);
            addLang("en", "English", SelectIcon.FlagGB);

            int menuX = _langSelect.Right - Math.Max(menu.PreferredSize.Width, _langSelect.Width);
            menu.Show(PointToScreen(new Point(_header.Left + menuX, _header.Top + _langSelect.Bottom + 4)));
        }

        private void SetThemeMode(string mode)
        {
            string normalized = Theme.NormalizeMode(mode);
            if (!MutateConfigLocked(cfg => { cfg.ThemeMode = normalized; }, true)) return;
            Theme.ApplyMode(normalized);
            ApplyThemeAndLanguage();
        }

        private void SetLanguage(string lang)
        {
            string normalized = I18n.Normalize(lang);
            if (!MutateConfigLocked(cfg => { cfg.Language = normalized; }, true)) return;
            I18n.SetLanguage(normalized);
            ApplyThemeAndLanguage();
        }

        private void ApplyThemeAndLanguage()
        {
            SuspendLayout();
            try
            {
                Theme.ApplyDarkTitleBar(this);

                BackColor = Theme.BgWindow;
                ForeColor = Theme.TextPrimary;
                _header.BackColor = Theme.BgHeader;
                _body.BackColor = Theme.BgWindow;
                _kpiRow.BackColor = Theme.BgWindow;
                _sectionBar.BackColor = Theme.BgWindow;
                _cardsHost.BackColor = Theme.BgWindow;
                _dock.BackColor = Theme.BgDock;

                _titleLabel.ForeColor = Theme.TextPrimary;
                _subtitleLabel.ForeColor = Theme.TextMuted;
                _subtitleLabel.RightToLeft = I18n.IsRtl ? RightToLeft.Yes : RightToLeft.No;
                _subtitleLabel.Text = I18n.T(
                    "جابه‌جایی امن بین اکانت‌ها با سابقهٔ چت، فضای کاری و تنظیمات مشترک",
                    "Safe multi-account switching with shared chat history & workspaces"
                );

                _sectionLabel.ForeColor = Theme.TextSecondary;
                UpdateSectionHint();

                // Theme Select Box
                string mode = Theme.NormalizeMode(_config.ThemeMode);
                _themeSelect.Text = I18n.ThemeModeLabel(mode);
                _themeSelect.IconKind = mode == "light" ? SelectIcon.Sun : (mode == "system" ? SelectIcon.Monitor : SelectIcon.Moon);
                _themeSelect.IconColor = mode == "light" ? Theme.AccentAmber : (mode == "system" ? Theme.AccentBlue : Theme.AccentIndigo);
                _themeSelect.Invalidate();

                // Language Select Box with country flag
                _langSelect.Text = I18n.LanguageLabel(_config.Language);
                _langSelect.IconKind = I18n.IsEnglish ? SelectIcon.FlagGB : SelectIcon.FlagIR;
                _langSelect.IconColor = Theme.AccentCyan;
                _langSelect.Invalidate();

                // Privacy toggle button
                _btnPrivacy.RtlText = I18n.IsRtl;
                _btnPrivacy.Text = _config.PrivacyMode ? I18n.T("نمایش ایمیل", "Show Emails") : I18n.T("مخفی‌سازی", "Hide Emails");
                _btnPrivacy.FillColor = _config.PrivacyMode ? Theme.AccentAmberBg : Theme.BgSurface;
                _btnPrivacy.HoverFillColor = _config.PrivacyMode ? Theme.PrivacyActiveHover : Theme.BgCardHover;
                _btnPrivacy.BorderColor = _config.PrivacyMode ? Theme.AccentAmber : Theme.Border;
                _btnPrivacy.TextColor = _config.PrivacyMode ? Theme.AccentAmber : Theme.TextSecondary;

                UpdateCheckButtonAppearance();

                // Bottom dock buttons
                _btnAdd.RtlText = I18n.IsRtl;
                _btnAdd.Text = I18n.T("افزودن اکانت", "Add Account");
                _btnAdd.Font = Theme.GetCachedFont(9.6f, FontStyle.Bold);
                _btnAdd.FillColor = Theme.PrimaryGreenFill;
                _btnAdd.HoverFillColor = Theme.PrimaryGreenHover;
                _btnAdd.BorderColor = Theme.PrimaryGreenFill;
                _btnAdd.TextColor = Color.White;

                _btnSync.RtlText = I18n.IsRtl;
                _btnSync.Enabled = !_isSyncAllRunning && !_isSwitchRunning && !HasAnySyncing();
                _btnSync.Text = _isSyncAllRunning
                    ? I18n.T("در حال به‌روزرسانی…", "Syncing…")
                    : I18n.T("همگام‌سازی همه", "Sync All");
                _btnSync.FillColor = Theme.BgSurface;
                _btnSync.HoverFillColor = Theme.BgCardHover;
                _btnSync.BorderColor = Theme.BorderStrong;
                _btnSync.TextColor = Theme.TextPrimary;

                UpdatePluginButtonAppearance();

                _btnDataFolder.RtlText = I18n.IsRtl;
                _btnDataFolder.Text = I18n.T("پوشهٔ داده‌ها", "Data Folder");
                _btnDataFolder.FillColor = Theme.BgSurface;
                _btnDataFolder.HoverFillColor = Theme.BgCardHover;
                _btnDataFolder.BorderColor = Theme.Border;
                _btnDataFolder.TextColor = Theme.TextSecondary;

                _btnBrowseExe.RtlText = I18n.IsRtl;
                _btnBrowseExe.Text = I18n.T("مسیر برنامه", "App Path");
                _btnBrowseExe.FillColor = Theme.BgSurface;
                _btnBrowseExe.HoverFillColor = Theme.BgCardHover;
                _btnBrowseExe.BorderColor = Theme.Border;
                _btnBrowseExe.TextColor = Theme.TextSecondary;

                _lblAutoUpdate.ForeColor = Theme.TextSecondary;
                _lblAutoUpdate.RightToLeft = I18n.IsRtl ? RightToLeft.Yes : RightToLeft.No;
                _lblAutoUpdate.Text = I18n.T("چک آپدیت", "Auto Update");

                _lblTray.ForeColor = Theme.TextSecondary;
                _lblTray.RightToLeft = I18n.IsRtl ? RightToLeft.Yes : RightToLeft.No;
                _lblTray.Text = I18n.T("ماندن در Tray", "Keep in Tray");

                _themeSelect.AccessibleName = I18n.T("انتخاب تم", "Theme selector") + ": " + _themeSelect.Text;
                _langSelect.AccessibleName = I18n.T("انتخاب زبان", "Language selector") + ": " + _langSelect.Text;
                _btnPrivacy.AccessibleName = _btnPrivacy.Text;
                _btnUpdate.AccessibleName = _btnUpdate.Text;
                _btnAdd.AccessibleName = _btnAdd.Text;
                _btnSync.AccessibleName = _btnSync.Text;
                _btnPlugin.AccessibleName = _btnPlugin.Text;
                _btnDataFolder.AccessibleName = _btnDataFolder.Text;
                _btnBrowseExe.AccessibleName = _btnBrowseExe.Text;
                _autoUpdateToggle.AccessibleName = I18n.T("بررسی خودکار آپدیت هنگام اجرا", "Check for updates on startup");
                _trayToggle.AccessibleName = _lblTray.Text;

                _kpiCount.BackColor = Theme.BgWindow;
                _kpiActive.BackColor = Theme.BgWindow;
                _kpiQuota.BackColor = Theme.BgWindow;

                if (_trayMenu == null || !_trayMenu.Visible)
                {
                    RecreateTrayMenu();
                }
                else
                {
                    _pendingTrayMenuRebuild = true;
                }

                LayoutSectionBar();
                LayoutKpiCards();
                LayoutDock();

                RefreshProfilesUi(true);
                Invalidate(true);
            }
            finally
            {
                ResumeLayout(true);
            }
        }

        private void TogglePrivacyMode()
        {
            bool nextPrivacy = !_config.PrivacyMode;
            if (!MutateConfigLocked(cfg => { cfg.PrivacyMode = nextPrivacy; }, true)) return;

            ApplyPrivacyButtonStyle();

            RefreshProfilesUi(true);
        }

        private void UpdateCheckButtonAppearance()
        {
            _btnUpdate.RtlText = I18n.IsRtl;
            _btnUpdate.Enabled = !_isCheckingUpdate;
            if (_isCheckingUpdate || _updateState == UpdateCheckState.Checking)
            {
                _btnUpdate.Text = I18n.T("در حال بررسی…", "Checking…");
                _btnUpdate.DotColor = Theme.AccentCyan;
                _btnUpdate.FillColor = Theme.BgSurface;
                _btnUpdate.BorderColor = Theme.BorderStrong;
                _btnUpdate.TextColor = Theme.TextSecondary;
            }
            else if (_updateState == UpdateCheckState.UpdateAvailable && _availableUpdate != null && _availableUpdate.IsUpdateAvailable)
            {
                _btnUpdate.Text = I18n.T("آپدیت v", "Update v") + _availableUpdate.LatestVersion;
                _btnUpdate.DotColor = Theme.AccentRed;
                _btnUpdate.FillColor = Theme.AccentRedBg;
                _btnUpdate.BorderColor = Theme.AccentRed;
                _btnUpdate.TextColor = Theme.AccentRed;
            }
            else if (_updateState == UpdateCheckState.UpToDate)
            {
                _btnUpdate.Text = I18n.T("به‌روز هستید", "Up to date");
                _btnUpdate.DotColor = Theme.AccentGreen;
                _btnUpdate.FillColor = Theme.AccentGreenBg;
                _btnUpdate.BorderColor = Theme.AccentGreen;
                _btnUpdate.TextColor = Theme.AccentGreen;
            }
            else if (_updateState == UpdateCheckState.Error)
            {
                _btnUpdate.Text = I18n.T("خطای بررسی", "Check failed");
                _btnUpdate.DotColor = Theme.AccentAmber;
                _btnUpdate.FillColor = Theme.AccentAmberBg;
                _btnUpdate.BorderColor = Theme.AccentAmber;
                _btnUpdate.TextColor = Theme.AccentAmber;
            }
            else
            {
                _btnUpdate.Text = I18n.T("بررسی آپدیت", "Check Update");
                _btnUpdate.DotColor = Theme.TextMuted;
                _btnUpdate.FillColor = Theme.BgSurface;
                _btnUpdate.BorderColor = Theme.Border;
                _btnUpdate.TextColor = Theme.TextSecondary;
            }
            _btnUpdate.AccessibleName = _btnUpdate.Text;
            Size measured = TextRenderer.MeasureText(_btnUpdate.Text, _btnUpdate.Font);
            _btnUpdate.Width = Math.Max(96, Math.Min(168, measured.Width + 34));
            _btnUpdate.Location = new Point(_btnPrivacy.Left - 8 - _btnUpdate.Width, 25);
            _btnUpdate.Invalidate();
        }

        private void OpenUpdateDialog()
        {
            if (_availableUpdate == null || !_availableUpdate.IsUpdateAvailable) return;
            if (_isUpdateDialogOpen || Application.OpenForms.Count > 1) return;
            _isUpdateDialogOpen = true;
            try
            {
                using (var dlg = new UpdateDialog(
                    _availableUpdate,
                    () => !_isSwitchRunning && !_isSyncAllRunning && !HasAnySyncing(),
                    () =>
                    {
                        _allowExit = true;
                        _trayIcon.Visible = false;
                        Application.Exit();
                    }))
                {
                    dlg.ShowDialog(Visible ? (IWin32Window)this : null);
                }
            }
            finally
            {
                _isUpdateDialogOpen = false;
            }
        }

        private void CheckForUpdatesAsync(bool isManual)
        {
            if (_isCheckingUpdate) return;
            if (isManual && _availableUpdate != null && _availableUpdate.IsUpdateAvailable)
            {
                OpenUpdateDialog();
                return;
            }

            _isCheckingUpdate = true;
            _updateState = UpdateCheckState.Checking;
            UpdateCheckButtonAppearance();
            string currentVer = Program.GetAppVersion();

            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                string err = null;
                UpdateInfo info = null;
                try
                {
                    info = UpdateChecker.CheckForUpdates(currentVer, out err);
                }
                catch (Exception ex)
                {
                    err = ex.Message;
                }
                finally
                {
                    if (!IsDisposed && IsHandleCreated)
                    {
                        try
                        {
                            BeginInvoke(new Action(() =>
                            {
                                _isCheckingUpdate = false;
                                if (IsDisposed || Disposing) return;
                                if (info != null && info.IsUpdateAvailable)
                                {
                                    _availableUpdate = info;
                                    _updateState = UpdateCheckState.UpdateAvailable;
                                    UpdateCheckButtonAppearance();

                                    if (!Visible && !isManual)
                                    {
                                        _trayIcon.ShowBalloonTip(
                                            6000,
                                            I18n.T("نسخهٔ جدید آماده است", "Update Available"),
                                            I18n.T(
                                                "نسخهٔ v" + info.LatestVersion + " منتشر شده است. برای نصب کلیک کنید.",
                                                "Version v" + info.LatestVersion + " is available. Click to update."
                                            ),
                                            ToolTipIcon.Info
                                        );
                                    }
                                    else if (isManual || (!_isSwitchRunning && !_isSyncAllRunning && !HasAnySyncing() && Application.OpenForms.Count <= 1))
                                    {
                                        OpenUpdateDialog();
                                    }
                                }
                                else if (info != null)
                                {
                                    _availableUpdate = null;
                                    _updateState = UpdateCheckState.UpToDate;
                                    UpdateCheckButtonAppearance();
                                    if (isManual)
                                    {
                                        ModernDialog.ShowInfo(
                                            Visible ? (IWin32Window)this : null,
                                            I18n.T("بررسی آپدیت", "Check for Updates"),
                                            I18n.T(
                                                "برنامه به‌روز است — شما از آخرین نسخهٔ منتشرشده (v" + currentVer + ") استفاده می‌کنید.",
                                                "You're up to date — running the latest version (v" + currentVer + ")."
                                            ),
                                            ModernDialogKind.Success
                                        );
                                    }
                                }
                                else
                                {
                                    _updateState = UpdateCheckState.Error;
                                    UpdateCheckButtonAppearance();
                                    if (isManual)
                                    {
                                        ModernDialog.ShowInfo(
                                            Visible ? (IWin32Window)this : null,
                                            I18n.T("بررسی آپدیت", "Check for Updates"),
                                            err ?? I18n.T("بررسی آپدیت ناموفق بود.", "Failed to check for updates."),
                                            ModernDialogKind.Warning
                                        );
                                    }
                                }
                            }));
                        }
                        catch
                        {
                            _isCheckingUpdate = false;
                        }
                    }
                    else
                    {
                        _isCheckingUpdate = false;
                    }
                }
            });
        }

        private string ComputeCardsSignature()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append(_config.ActiveProfileId).Append('|')
              .Append(_config.PrivacyMode ? "1" : "0").Append('|')
              .Append(I18n.CurrentLanguage).Append('|')
              .Append(Theme.IsDark ? "D" : "L").Append('|');
            foreach (ProfileItem p in _config.Profiles)
            {
                if (p == null) continue;
                sb.Append(p.Id).Append(',')
                  .Append(p.Name).Append(',')
                  .Append(p.AccountEmail).Append(',')
                  .Append(p.Description).Append(',')
                  .Append(p.ColorHex).Append(',')
                  .Append(p.LastUsedAt).Append(',')
                  .Append(p.Quota != null ? p.Quota.UpdatedAt : "")
                  .Append(';');
            }
            return sb.ToString();
        }

        private void RefreshProfilesUi(bool forceRebuild)
        {
            UpdateKpiCards();
            RebuildTrayMenu();

            string sig = ComputeCardsSignature();
            if (!forceRebuild && sig == _lastCardsSignature) return;
            _lastCardsSignature = sig;

            _sectionLabel.Text = I18n.T("اکانت‌های ذخیره‌شده (", "Saved Accounts (") + _config.Profiles.Count + ")";
            Point prevScroll = _cardsHost.AutoScrollPosition;

            _cardsHost.SuspendLayout();
            try
            {
                while (_cardsHost.Controls.Count > 0)
                {
                    Control old = _cardsHost.Controls[_cardsHost.Controls.Count - 1];
                    _cardsHost.Controls.RemoveAt(_cardsHost.Controls.Count - 1);
                    old.Dispose();
                }

                var ordered = new List<ProfileItem>(_config.Profiles);
                ordered.Sort((a, b) =>
                {
                    bool aAct = string.Equals(a.Id, _config.ActiveProfileId, StringComparison.OrdinalIgnoreCase);
                    bool bAct = string.Equals(b.Id, _config.ActiveProfileId, StringComparison.OrdinalIgnoreCase);
                    if (aAct && !bAct) return -1;
                    if (!aAct && bAct) return 1;
                    return 0;
                });

                foreach (ProfileItem p in ordered)
                {
                    ProfileItem capture = p;
                    bool isActive = string.Equals(p.Id, _config.ActiveProfileId, StringComparison.OrdinalIgnoreCase);
                    bool syncBusy = _isSwitchRunning || _isSyncAllRunning || HasAnySyncing();
                    var card = new AccountCard(p, isActive, _config.PrivacyMode)
                    {
                        IsSyncing = IsSyncingId(p.Id),
                        SyncEnabled = !syncBusy
                    };
                    card.SwitchRequested += (s, e) => SwitchToProfile(capture);
                    card.SyncRequested += (s, e) => SyncSingleProfileAsync(capture);
                    card.DetailsRequested += (s, e) => ShowQuotaDetails(capture);
                    card.MenuRequested += (s, screenPt) => ShowCardContextMenu(capture, isActive, screenPt);
                    _cardsHost.Controls.Add(card);
                }
            }
            finally
            {
                _cardsHost.ResumeLayout(true);
                LayoutAccountCards();
                if (prevScroll.Y != 0)
                {
                    _cardsHost.AutoScrollPosition = new Point(0, Math.Abs(prevScroll.Y));
                }
            }
        }

        private void UpdateKpiCards()
        {
            int total = _config.Profiles.Count;
            int signedIn = 0;
            ProfileItem active = null;
            foreach (ProfileItem p in _config.Profiles)
            {
                if (p == null) continue;
                if (!string.IsNullOrWhiteSpace(p.AccountEmail)) signedIn++;
                if (string.Equals(p.Id, _config.ActiveProfileId, StringComparison.OrdinalIgnoreCase)) active = p;
            }

            _kpiCount.SetData(
                I18n.T("تعداد اکانت‌ها", "Accounts"),
                I18n.ProfilesCount(total),
                I18n.ConnectedCount(signedIn),
                Theme.AccentIndigo,
                false
            );

            if (active != null)
            {
                bool hasEmail = !string.IsNullOrWhiteSpace(active.AccountEmail);
                string activeLabel = hasEmail
                    ? (_config.PrivacyMode ? Theme.MaskEmail(active.AccountEmail) : active.AccountEmail)
                    : active.Name;
                string activeSub = !string.IsNullOrWhiteSpace(active.Description)
                    ? active.Description
                    : (active.IsDefaultSystemProfile
                        ? I18n.T("پروفایل پیش‌فرض سیستم", "Default system profile")
                        : I18n.T("پروفایل مجزا", "Isolated profile"));

                _kpiActive.SetData(
                    I18n.T("اکانت فعال", "Active Account"),
                    activeLabel,
                    activeSub,
                    Theme.AccentGreen,
                    hasEmail
                );

                string qSummary = QuotaService.FormatShortSummary(active.Quota);
                int modelCount = active.Quota != null
                    ? QuotaService.GetDistinctBaseModels(active.Quota.AvailableModels).Count
                    : 0;
                string qSub = (active.Quota != null && !string.IsNullOrWhiteSpace(active.Quota.UpdatedAt))
                    ? ((modelCount > 0 ? (I18n.ModelsCount(modelCount) + "  •  ") : "") +
                       I18n.T("به‌روزرسانی: ", "Updated: ") + Theme.FormatRelativePast(active.Quota.UpdatedAt))
                    : I18n.T("دکمهٔ همگام‌سازی را بزنید", "Click Sync Quota");

                _kpiQuota.SetData(
                    I18n.T("سهمیهٔ اکانت فعال", "Active Quota"),
                    string.IsNullOrEmpty(qSummary) ? I18n.T("همگام‌سازی نشده", "Not synced") : qSummary,
                    qSub,
                    Theme.AccentCyan,
                    false
                );
            }
            else
            {
                _kpiActive.SetData(I18n.T("اکانت فعال", "Active Account"), "—", I18n.T("هیچ اکانتی فعال نیست", "No active account"), Theme.TextMuted, false);
                _kpiQuota.SetData(I18n.T("سهمیهٔ اکانت فعال", "Active Quota"), "—", "", Theme.TextMuted, false);
            }
        }

        private void ShowCardContextMenu(ProfileItem p, bool isActive, Point screenPt)
        {
            var menu = Theme.CreateDarkMenu();
            DisposeMenuOnClose(menu);
            menu.ShowImageMargin = false;

            if (!isActive)
            {
                var switchItem = new ToolStripMenuItem(I18n.T("سوییچ و اجرا", "Switch & Launch"));
                switchItem.Font = Theme.GetCachedFont(9f, FontStyle.Bold);
                switchItem.Click += (s, e) => SwitchToProfile(p);
                menu.Items.Add(switchItem);
            }

            var syncItem = new ToolStripMenuItem(I18n.T("به‌روزرسانی سهمیه و مدل‌ها", "Refresh Quota & Models"));
            syncItem.Font = isActive ? Theme.GetCachedFont(9f, FontStyle.Bold) : Theme.GetCachedFont(9f, FontStyle.Regular);
            syncItem.Click += (s, e) => SyncSingleProfileAsync(p);
            menu.Items.Add(syncItem);

            var detailItem = new ToolStripMenuItem(I18n.T("جزئیات سهمیه و مدل‌ها", "Quota & Models Details"));
            detailItem.Click += (s, e) => ShowQuotaDetails(p);
            menu.Items.Add(detailItem);

            var editItem = new ToolStripMenuItem(I18n.T("ویرایش رنگ و یادداشت", "Edit Color & Note"));
            editItem.Click += (s, e) => EditProfile(p);
            menu.Items.Add(editItem);

            menu.Items.Add(new ToolStripSeparator());

            var scDesktop = new ToolStripMenuItem(I18n.T("ساخت شورتکات دسکتاپ", "Create Desktop Shortcut"));
            scDesktop.Click += (s, e) => CreateShortcut(p, false);
            menu.Items.Add(scDesktop);

            var scStart = new ToolStripMenuItem(I18n.T("ساخت شورتکات منوی استارت", "Create Start Menu Shortcut"));
            scStart.Click += (s, e) => CreateShortcut(p, true);
            menu.Items.Add(scStart);

            var openDir = new ToolStripMenuItem(I18n.T("بازکردن پوشهٔ پروفایل", "Open Profile Folder"));
            openDir.Click += (s, e) =>
            {
                try
                {
                    string dir = _store.GetProfileDataDir(p);
                    if (Directory.Exists(dir))
                    {
                        string explorerExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                        using (Process.Start(File.Exists(explorerExe) ? explorerExe : "explorer.exe", "\"" + dir + "\"")) { }
                    }
                }
                catch { }
            };
            menu.Items.Add(openDir);

            if (!p.IsDefaultSystemProfile && !isActive)
            {
                menu.Items.Add(new ToolStripSeparator());
                var delItem = new ToolStripMenuItem(I18n.T("حذف از لیست", "Remove from List"));
                delItem.ForeColor = Theme.AccentRed;
                delItem.Click += (s, e) => DeleteProfile(p);
                menu.Items.Add(delItem);
            }

            menu.Show(screenPt, I18n.IsRtl ? ToolStripDropDownDirection.BelowRight : ToolStripDropDownDirection.BelowLeft);
        }

        private void RecreateTrayMenu()
        {
            ContextMenuStrip oldTrayMenu = _trayMenu;
            _trayMenu = Theme.CreateDarkMenu();
            _trayMenu.Closed += (ms, me) =>
            {
                if (_pendingTrayMenuRebuild && !IsDisposed && IsHandleCreated)
                {
                    try
                    {
                        BeginInvoke(new Action(() =>
                        {
                            if (IsDisposed || Disposing || (_trayMenu != null && _trayMenu.Visible)) return;
                            RecreateTrayMenu();
                            RebuildTrayMenu();
                        }));
                    }
                    catch { }
                }
            };
            _trayIcon.ContextMenuStrip = _trayMenu;
            if (oldTrayMenu != null) oldTrayMenu.Dispose();
        }

        private void RebuildTrayMenu()
        {
            if (_trayMenu == null) return;
            if (_trayMenu.Visible)
            {
                _pendingTrayMenuRebuild = true;
                return;
            }
            _pendingTrayMenuRebuild = false;
            _trayMenu.ShowImageMargin = false;
            while (_trayMenu.Items.Count > 0)
            {
                ToolStripItem oldItem = _trayMenu.Items[0];
                _trayMenu.Items.RemoveAt(0);
                oldItem.Dispose();
            }

            var openItem = new ToolStripMenuItem(I18n.T("بازکردن Antigravity Switcher", "Open Antigravity Switcher"));
            openItem.Font = Theme.GetCachedFont(9f, FontStyle.Bold);
            openItem.Click += (s, e) => RestoreFromTray();
            _trayMenu.Items.Add(openItem);
            _trayMenu.Items.Add(new ToolStripSeparator());

            foreach (ProfileItem p in _config.Profiles)
            {
                if (p == null) continue;
                ProfileItem capture = p;
                bool isActive = string.Equals(p.Id, _config.ActiveProfileId, StringComparison.OrdinalIgnoreCase);
                string label = !string.IsNullOrWhiteSpace(p.AccountEmail) && _config.PrivacyMode
                    ? Theme.MaskEmail(p.AccountEmail)
                    : p.DisplayName;
                string safeMenuLabel = (label ?? "").Replace("&", "&&");
                var item = new ToolStripMenuItem((isActive ? "● " : "") + safeMenuLabel);
                if (isActive) item.ForeColor = Theme.AccentGreen;
                item.Click += (s, e) => SwitchToProfileAsync(capture.Id, true);
                _trayMenu.Items.Add(item);
            }

            _trayMenu.Items.Add(new ToolStripSeparator());
            var updateItem = new ToolStripMenuItem(I18n.T("بررسی آپدیت…", "Check for Updates…"));
            updateItem.Click += (s, e) => CheckForUpdatesAsync(true);
            _trayMenu.Items.Add(updateItem);
            var exitItem = new ToolStripMenuItem(I18n.T("خروج کامل", "Exit"));
            exitItem.ForeColor = Theme.AccentRed;
            exitItem.Click += (s, e) =>
            {
                if (!ConfirmExitIfBusy()) return;
                _allowExit = true;
                _trayIcon.Visible = false;
                Application.Exit();
            };
            _trayMenu.Items.Add(exitItem);
        }

        private bool ConfirmExitIfBusy()
        {
            if (!_isSwitchRunning && !_isSyncAllRunning && !HasAnySyncing() && !_isUpdateDialogOpen) return true;
            IWin32Window dlgOwner = Visible ? (IWin32Window)this : null;
            string body = _isUpdateDialogOpen && !_isSwitchRunning && !_isSyncAllRunning && !HasAnySyncing()
                ? I18n.T(
                    "پنجرهٔ بررسی/نصب آپدیت هم‌اکنون باز است. خروج فوری ممکن است دانلود یا نصب را متوقف کند.\n\nآیا مطمئن هستید که می‌خواهید خارج شوید؟",
                    "The update dialog is currently open. Exiting now may interrupt an active download or install.\n\nExit anyway?"
                )
                : I18n.T(
                    "یک عملیات سوییچ اکانت یا همگام‌سازی سهمیه هم‌اکنون در حال اجرا است (یا پنجرهٔ آپدیت باز است). خروج فوری ممکن است عملیات را نیمه‌تمام بگذارد.\n\nآیا مطمئن هستید که می‌خواهید خارج شوید؟",
                    "An account switch or quota sync is currently running (or the update dialog is open). Exiting now may interrupt the operation.\n\nExit anyway?"
                );
            return ModernDialog.ShowConfirm(
                dlgOwner,
                I18n.T("عملیات در حال انجام", "Operation in Progress"),
                body,
                ModernDialogKind.Warning,
                I18n.T("خروج", "Exit Anyway"),
                I18n.T("صبر کن", "Wait"),
                true
            );
        }

        private void AddProfile()
        {
            try
            {
                ProfileItem added = null;
                if (!MutateConfigLocked(cfg => { added = _store.AddBlankProfileNoSave(cfg); }, true) || added == null)
                    return;
                RefreshProfilesUi(true);

                bool switchNow = ModernDialog.ShowConfirm(
                    this,
                    I18n.T("افزودن اکانت", "Add Account"),
                    I18n.T(
                        "پروفایل جدید ساخته شد. پس از ورود در Antigravity، ایمیل جیمیل به‌صورت خودکار نمایش داده می‌شود.\n\nآیا الان برای ورود به اکانت جدید سوییچ شود؟",
                        "New profile created. After signing in to Antigravity, your Gmail address will appear automatically.\n\nSwitch now to sign in?"
                    ),
                    ModernDialogKind.Success,
                    I18n.T("سوییچ و ورود", "Switch & Sign In"),
                    I18n.T("فعلاً نه", "Later"),
                    false
                );
                if (switchNow)
                {
                    SwitchToProfile(added);
                }
            }
            catch (Exception ex)
            {
                ModernDialog.ShowInfo(this, Text, I18n.T("افزودن پروفایل ناموفق بود:\n", "Failed to add profile:\n") + ex.Message,
                    ModernDialogKind.Error);
            }
        }

        private void EditProfile(ProfileItem p)
        {
            using (var dlg = new ProfileEditDialog(p, _config.PrivacyMode))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    if (!MutateConfigLocked(cfg => { _store.UpdateProfileNoSave(cfg, p.Id, null, dlg.ProfileNote, dlg.ProfileColorHex); }, true))
                        return;
                    RefreshProfilesUi(true);
                }
                catch (Exception ex)
                {
                    ModernDialog.ShowInfo(this, Text, I18n.T("ذخیرهٔ تغییرات ناموفق بود:\n", "Failed to save changes:\n") + ex.Message,
                        ModernDialogKind.Error);
                }
            }
        }

        private void DeleteProfile(ProfileItem p)
        {
            if (p.IsDefaultSystemProfile) return;
            string safeLabel = _config.PrivacyMode && !string.IsNullOrWhiteSpace(p.AccountEmail)
                ? Theme.MaskEmail(p.AccountEmail)
                : p.DisplayName;
            bool confirm = ModernDialog.ShowConfirm(
                this,
                I18n.T("حذف پروفایل", "Remove Profile"),
                I18n.T(
                    "آیا پروفایل «" + safeLabel + "» از لیست حذف شود؟\n\nپوشهٔ دادهٔ پروفایل برای ایمنی دست‌نخورده باقی می‌ماند.",
                    "Remove profile \"" + safeLabel + "\" from the list?\n\nIts profile folder will be kept intact for safety."
                ),
                ModernDialogKind.Warning,
                I18n.T("حذف از لیست", "Remove"),
                I18n.T("انصراف", "Cancel"),
                true
            );
            if (!confirm) return;

            try
            {
                if (!MutateConfigLocked(cfg => { _store.RemoveProfileFromListNoSave(cfg, p.Id, false); }, true))
                    return;
                RefreshProfilesUi(true);
            }
            catch (Exception ex)
            {
                ModernDialog.ShowInfo(this, Text, I18n.T("حذف پروفایل ناموفق بود:\n", "Failed to remove profile:\n") + ex.Message,
                    ModernDialogKind.Error);
            }
        }

        private void SwitchToProfile(ProfileItem p)
        {
            if (p == null) return;
            SwitchToProfileAsync(p.Id, false);
        }

        private void AddSyncingId(string id)
        {
            if (string.IsNullOrEmpty(id)) return;
            lock (_syncingIdsLock) { _syncingIds.Add(id); }
        }

        private void RemoveSyncingId(string id)
        {
            if (string.IsNullOrEmpty(id)) return;
            lock (_syncingIdsLock) { _syncingIds.Remove(id); }
        }

        private bool IsSyncingId(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            lock (_syncingIdsLock) { return _syncingIds.Contains(id); }
        }

        private bool HasAnySyncing()
        {
            lock (_syncingIdsLock) { return _syncingIds.Count > 0; }
        }

        private void UpdateSectionHint()
        {
            if (_sectionHint == null) return;
            bool syncing = _isSyncAllRunning || HasAnySyncing();
            if (syncing)
            {
                _sectionHint.Font = Theme.GetCachedFont(8.1f, FontStyle.Bold);
                _sectionHint.ForeColor = Theme.AccentAmber;
                _sectionHint.Text = I18n.T(
                    "⚠ در حال همگام‌سازی سهمیه… لطفاً تا پایان کار با Antigravity کار نکنید.",
                    "⚠ Syncing quota… Please do not interact with Antigravity until finished."
                );
            }
            else
            {
                _sectionHint.Font = Theme.GetCachedFont(8f, FontStyle.Regular);
                _sectionHint.ForeColor = Theme.TextMuted;
                _sectionHint.Text = I18n.T(
                    "دابل‌کلیک برای سوییچ  •  راست‌کلیک یا «⋯» برای ابزارهای بیشتر",
                    "Double-click to switch  •  Right-click or ⋯ for more options"
                );
            }
        }

        private void UpdateSyncButtonEnabled()
        {
            _btnSync.Enabled = !_isSwitchRunning && !_isSyncAllRunning && !HasAnySyncing();
            UpdateSectionHint();
            UpdateCardsSyncAvailability();
        }

        private void SwitchToProfileAsync(string profileId, bool fromTray)
        {
            if (_isSwitchRunning || string.IsNullOrWhiteSpace(profileId)) return;
            if (_isSyncAllRunning || HasAnySyncing())
            {
                string busyMsg = I18n.T(
                    "به‌روزرسانی سهمیه هم‌اکنون در حال انجام است. لطفاً پس از پایان آن دوباره برای سوییچ تلاش کنید.",
                    "A quota sync is currently in progress. Please try switching again after it finishes."
                );
                if (fromTray)
                {
                    _trayIcon.ShowBalloonTip(3500, "Antigravity Switcher", busyMsg, ToolTipIcon.Info);
                }
                else
                {
                    ModernDialog.ShowInfo(this, Text, busyMsg, ModernDialogKind.Info);
                }
                return;
            }
            ReloadConfigIfChangedOnDisk(false);
            SwitcherConfig snapshot = _store.TryReloadExisting();
            if (snapshot == null)
            {
                string errMsg = I18n.T("فایل تنظیمات قابل خواندن نبود.", "Could not read profiles.json.");
                if (fromTray) _trayIcon.ShowBalloonTip(3500, "Antigravity Switcher", errMsg, ToolTipIcon.Warning);
                else ModernDialog.ShowInfo(this, Text, errMsg, ModernDialogKind.Warning);
                return;
            }
            _isSwitchRunning = true;
            UpdateSyncButtonEnabled();

            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                string error = null;
                bool ok = false;
                try
                {
                    Func<string, string, ModernDialogKind, string, string, bool, bool> uiConfirm =
                        delegate(string title, string message, ModernDialogKind kind, string okText, string cancelText, bool danger)
                        {
                            if (IsDisposed || !IsHandleCreated) return false;
                            bool result = false;
                            try
                            {
                                Invoke(new Action(() =>
                                {
                                    if (IsDisposed || Disposing) return;
                                    IWin32Window dlgOwner = Visible ? (IWin32Window)this : null;
                                    result = ModernDialog.ShowConfirm(dlgOwner, title, message, kind, okText, cancelText, danger);
                                }));
                            }
                            catch { }
                            return result;
                        };

                    // Always confirm closing a running Antigravity instance, including when triggered from System Tray
                    ok = Program.PerformSwitch(_store, snapshot, profileId, false, out error, this, uiConfirm, false);
                }
                catch (Exception ex)
                {
                    ok = false;
                    error = ex.Message;
                }
                finally
                {
                    if (!IsDisposed && IsHandleCreated)
                    {
                        try
                        {
                            BeginInvoke(new Action(() =>
                            {
                                _isSwitchRunning = false;
                                if (IsDisposed || Disposing) return;
                                UpdateSyncButtonEnabled();
                                ReloadConfigIfChangedOnDisk(false);
                                RefreshProfilesUi(true);
                                if (!ok && !string.IsNullOrEmpty(error))
                                {
                                    if (fromTray)
                                    {
                                        _trayIcon.ShowBalloonTip(4000, "Antigravity Switcher", error, ToolTipIcon.Warning);
                                    }
                                    else
                                    {
                                        ModernDialog.ShowInfo(Visible ? (IWin32Window)this : null, Text, error, ModernDialogKind.Warning);
                                    }
                                }
                            }));
                        }
                        catch
                        {
                            _isSwitchRunning = false;
                        }
                    }
                    else
                    {
                        _isSwitchRunning = false;
                    }
                }
            });
        }

        private void SyncSingleProfileAsync(ProfileItem profile)
        {
            if (profile == null || _isSwitchRunning || _isSyncAllRunning || HasAnySyncing()) return;
            ReloadConfigIfChangedOnDisk(false);

            string targetId = profile.Id;
            string activeIdSnapshot = _config.ActiveProfileId;

            AddSyncingId(targetId);
            UpdateSyncButtonEnabled();
            SetCardSyncingState(targetId, true);
            UpdateCardsSyncAvailability();

            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                string err = null;
                QuotaSnapshot snap = null;
                try
                {
                    snap = QuotaService.FetchQuotaForProfile(_store, activeIdSnapshot, targetId, out err);
                    if (snap != null)
                    {
                        string mergeErr;
                        if (!Program.MergeQuotaSnapshot(_store, targetId, snap, out mergeErr))
                        {
                            err = mergeErr;
                            snap = null;
                        }
                    }
                }
                catch (Exception ex)
                {
                    snap = null;
                    err = ex.Message;
                }
                finally
                {
                    if (!IsDisposed && IsHandleCreated)
                    {
                        try
                        {
                            BeginInvoke(new Action(() =>
                            {
                                RemoveSyncingId(targetId);
                                if (IsDisposed || Disposing) return;
                                UpdateSyncButtonEnabled();
                                UpdateCardsSyncAvailability();
                                if (snap != null)
                                {
                                    ReloadConfigIfChangedOnDisk(false);
                                    RefreshProfilesUi(true);
                                }
                                else
                                {
                                    SetCardSyncingState(targetId, false);
                                    UpdateCardsSyncAvailability();
                                    if (!string.IsNullOrEmpty(err))
                                    {
                                        ModernDialog.ShowInfo(Visible ? (IWin32Window)this : null, I18n.T("به‌روزرسانی سهمیه", "Refresh Quota"), err, ModernDialogKind.Warning);
                                    }
                                }
                            }));
                        }
                        catch
                        {
                            RemoveSyncingId(targetId);
                        }
                    }
                    else
                    {
                        RemoveSyncingId(targetId);
                    }
                }
            });
        }

        private void SyncAllProfilesAsync()
        {
            if (_isSwitchRunning || _isSyncAllRunning || HasAnySyncing()) return;
            ReloadConfigIfChangedOnDisk(false);

            string activeIdSnapshot = _config.ActiveProfileId;
            var targets = new List<string>();
            foreach (ProfileItem p in _config.Profiles)
            {
                if (p != null && !string.IsNullOrWhiteSpace(p.Id))
                {
                    targets.Add(p.Id);
                }
            }
            if (targets.Count == 0) return;

            _isSyncAllRunning = true;
            UpdateSyncButtonEnabled();
            UpdateCardsSyncAvailability();
            _btnSync.Text = I18n.T("در حال به‌روزرسانی…", "Syncing…");

            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                int okCount = 0;
                int skipCount = 0;
                var failedEntries = new List<KeyValuePair<string, string>>();
                try
                {
                    foreach (string targetId in targets)
                    {
                        if (IsDisposed || !IsHandleCreated) return;
                        AddSyncingId(targetId);
                        try
                        {
                            BeginInvoke(new Action(() =>
                            {
                                if (IsDisposed || Disposing) return;
                                SetCardSyncingState(targetId, true);
                                UpdateSectionHint();
                                UpdateCardsSyncAvailability();
                            }));
                        }
                        catch { }

                        string err = null;
                        QuotaSnapshot snap = null;
                        try
                        {
                            snap = QuotaService.FetchQuotaForProfile(_store, activeIdSnapshot, targetId, out err);
                            if (snap != null)
                            {
                                string mergeErr;
                                if (!Program.MergeQuotaSnapshot(_store, targetId, snap, out mergeErr))
                                {
                                    err = mergeErr;
                                    snap = null;
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            snap = null;
                            err = ex.Message;
                        }

                        bool succeeded = (snap != null);
                        if (succeeded) okCount++;
                        else
                        {
                            skipCount++;
                            if (!string.IsNullOrEmpty(err))
                            {
                                failedEntries.Add(new KeyValuePair<string, string>(targetId, err));
                            }
                        }

                        if (!IsDisposed && IsHandleCreated)
                        {
                            try
                            {
                                BeginInvoke(new Action(() =>
                                {
                                    RemoveSyncingId(targetId);
                                    if (IsDisposed || Disposing) return;
                                    UpdateCardsSyncAvailability();
                                    if (succeeded)
                                    {
                                        ReloadConfigIfChangedOnDisk(false);
                                    }
                                    RefreshProfilesUi(true);
                                }));
                            }
                            catch
                            {
                                RemoveSyncingId(targetId);
                            }
                        }
                        else
                        {
                            RemoveSyncingId(targetId);
                        }
                    }
                }
                catch (Exception ex)
                {
                    skipCount++;
                    failedEntries.Add(new KeyValuePair<string, string>("", ex.Message));
                }
                finally
                {
                    if (!IsDisposed && IsHandleCreated)
                    {
                        try
                        {
                            BeginInvoke(new Action(() =>
                            {
                                _isSyncAllRunning = false;
                                if (IsDisposed || Disposing) return;
                                UpdateSyncButtonEnabled();
                                UpdateCardsSyncAvailability();
                                _btnSync.Text = I18n.T("همگام‌سازی همه", "Sync All");
                                RefreshProfilesUi(true);

                                string summary = I18n.T(
                                    okCount + " از " + targets.Count + " اکانت با موفقیت به‌روزرسانی شدند.",
                                    "Updated " + okCount + " of " + targets.Count + " accounts."
                                );
                                if (skipCount > 0 && failedEntries.Count > 0)
                                {
                                    var lines = new List<string>();
                                    foreach (KeyValuePair<string, string> fe in failedEntries)
                                    {
                                        if (string.IsNullOrEmpty(fe.Key))
                                        {
                                            lines.Add(fe.Value);
                                            continue;
                                        }
                                        ProfileItem fp = _store.FindById(_config, fe.Key);
                                        string safeName = fp == null
                                            ? fe.Key
                                            : (_config.PrivacyMode && !string.IsNullOrWhiteSpace(fp.AccountEmail)
                                                ? Theme.MaskEmail(fp.AccountEmail)
                                                : fp.DisplayName);
                                        lines.Add(safeName + ": " + fe.Value);
                                    }
                                    summary += "\n\n" + string.Join("\n", lines.ToArray());
                                }
                                ModernDialog.ShowInfo(
                                    Visible ? (IWin32Window)this : null,
                                    I18n.T("همگام‌سازی همه", "Sync All"),
                                    summary,
                                    (okCount > 0 && skipCount == 0) ? ModernDialogKind.Success : ModernDialogKind.Warning
                                );
                            }));
                        }
                        catch
                        {
                            _isSyncAllRunning = false;
                        }
                    }
                    else
                    {
                        _isSyncAllRunning = false;
                    }
                }
            });
        }

        private void SetCardSyncingState(string profileId, bool syncing)
        {
            foreach (Control c in _cardsHost.Controls)
            {
                var card = c as AccountCard;
                if (card != null && string.Equals(card.Profile.Id, profileId, StringComparison.OrdinalIgnoreCase))
                {
                    card.IsSyncing = syncing;
                }
            }
        }

        private void UpdateCardsSyncAvailability()
        {
            bool busy = _isSwitchRunning || _isSyncAllRunning || HasAnySyncing();
            foreach (Control c in _cardsHost.Controls)
            {
                var card = c as AccountCard;
                if (card != null) card.SyncEnabled = !busy;
            }
        }

        private void ShowQuotaDetails(ProfileItem p)
        {
            using (var dlg = new QuotaDetailDialog(p, _config.PrivacyMode))
            {
                dlg.ShowDialog(this);
            }
        }

        private void CreateShortcut(ProfileItem p, bool onStartMenu)
        {
            try
            {
                string switcherExe = Application.ExecutablePath;
                string created = ShortcutHelper.CreateProfileShortcut(p, switcherExe, onStartMenu);
                string shown = _config.PrivacyMode
                    ? (Path.GetDirectoryName(created) ?? created)
                    : created;
                ModernDialog.ShowInfo(this, Text, I18n.T("شورتکات ساخته شد:\n", "Shortcut created:\n") + shown,
                    ModernDialogKind.Success);
            }
            catch (Exception ex)
            {
                ModernDialog.ShowInfo(this, Text, I18n.T("ساخت شورتکات ناموفق بود:\n", "Failed to create shortcut:\n") + ex.Message,
                    ModernDialogKind.Error);
            }
        }

        private void UpdatePluginButtonAppearance()
        {
            bool installed = PluginInstaller.IsInstalled();
            _btnPlugin.RtlText = I18n.IsRtl;
            if (installed)
            {
                _btnPlugin.Text = I18n.T("شورتکات Antigravity ✓", "In Antigravity ✓");
                _btnPlugin.FillColor = Theme.AccentGreenBg;
                _btnPlugin.HoverFillColor = Theme.BgCardHover;
                _btnPlugin.BorderColor = Theme.AccentGreen;
                _btnPlugin.TextColor = Theme.AccentGreen;
            }
            else
            {
                _btnPlugin.Text = I18n.T("افزودن به Antigravity", "Add to Antigravity");
                _btnPlugin.FillColor = Theme.BgSurface;
                _btnPlugin.HoverFillColor = Theme.BgCardHover;
                _btnPlugin.BorderColor = Theme.BorderStrong;
                _btnPlugin.TextColor = Theme.TextPrimary;
            }
            _btnPlugin.Invalidate();
        }

        private void HandleAntigravityPluginClick()
        {
            if (!PluginInstaller.IsInstalled())
            {
                InstallAntigravityPlugin();
                return;
            }

            var menu = Theme.CreateDarkMenu();
            DisposeMenuOnClose(menu);
            menu.ShowImageMargin = false;

            var updateItem = new ToolStripMenuItem(I18n.T("به‌روزرسانی شورتکات در Antigravity", "Update Shortcut in Antigravity"));
            updateItem.Font = Theme.GetCachedFont(9f, FontStyle.Bold);
            updateItem.Click += (s, e) => InstallAntigravityPlugin();
            menu.Items.Add(updateItem);

            var openDirItem = new ToolStripMenuItem(I18n.T("بازکردن پوشهٔ پلاگین", "Open Plugin Folder"));
            openDirItem.Click += (s, e) =>
            {
                try
                {
                    string dir = PluginInstaller.GetPluginDir();
                    if (Directory.Exists(dir))
                    {
                        string explorerExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                        using (Process.Start(File.Exists(explorerExe) ? explorerExe : "explorer.exe", "\"" + dir + "\"")) { }
                    }
                }
                catch { }
            };
            menu.Items.Add(openDirItem);

            menu.Items.Add(new ToolStripSeparator());

            var removeItem = new ToolStripMenuItem(I18n.T("حذف شورتکات از Antigravity", "Remove from Antigravity"));
            removeItem.ForeColor = Theme.AccentRed;
            removeItem.Click += (s, e) => UninstallAntigravityPlugin();
            menu.Items.Add(removeItem);

            Point pt = _btnPlugin.PointToScreen(new Point(0, -menu.PreferredSize.Height - 4));
            menu.Show(pt);
        }

        private void InstallAntigravityPlugin()
        {
            try
            {
                PluginInstaller.Install(Application.ExecutablePath);
                UpdatePluginButtonAppearance();
                ModernDialog.ShowInfo(
                    this,
                    I18n.T("افزودن به Antigravity", "Add to Antigravity"),
                    I18n.T(
                        "شورتکات رسمی در مسیر پلاگین‌های سراسری نصب شد:\n\u200E%USERPROFILE%\\.gemini\\config\\plugins\\account-switcher\u200E\n\nبرای فعال‌سازی، یک بار Antigravity را باز و بسته کنید (یا از بخش Plugins / Customizations فعالش کنید).",
                        "Global shortcut plugin installed at:\n%USERPROFILE%\\.gemini\\config\\plugins\\account-switcher\n\nRestart Antigravity once (or enable it under Plugins / Customizations) to activate it."
                    ),
                    ModernDialogKind.Success
                );
            }
            catch (Exception ex)
            {
                ModernDialog.ShowInfo(
                    this,
                    I18n.T("افزودن به Antigravity", "Add to Antigravity"),
                    I18n.T("نصب شورتکات ناموفق بود:\n", "Failed to install shortcut plugin:\n") + ex.Message,
                    ModernDialogKind.Error
                );
            }
        }

        private void UninstallAntigravityPlugin()
        {
            bool confirm = ModernDialog.ShowConfirm(
                this,
                I18n.T("حذف شورتکات", "Remove Shortcut"),
                I18n.T(
                    "آیا پلاگین شورتکات \u200Eaccount-switcher\u200E از Antigravity حذف شود؟\n\nپروفایل‌ها و اکانت‌های ذخیره‌شدهٔ شما دست‌نخورده باقی می‌مانند.",
                    "Remove the \"account-switcher\" shortcut plugin from Antigravity?\n\nYour saved profiles and accounts will remain untouched."
                ),
                ModernDialogKind.Warning,
                I18n.T("حذف شورتکات", "Remove"),
                I18n.T("انصراف", "Cancel"),
                true
            );
            if (!confirm) return;

            try
            {
                PluginInstaller.Uninstall();
                UpdatePluginButtonAppearance();
                ModernDialog.ShowInfo(
                    this,
                    I18n.T("حذف شورتکات", "Remove Shortcut"),
                    I18n.T("پلاگین شورتکات با موفقیت حذف شد.", "Shortcut plugin removed."),
                    ModernDialogKind.Info
                );
            }
            catch (Exception ex)
            {
                ModernDialog.ShowInfo(
                    this,
                    I18n.T("حذف شورتکات", "Remove Shortcut"),
                    I18n.T("حذف ناموفق بود:\n", "Failed to remove plugin:\n") + ex.Message,
                    ModernDialogKind.Error
                );
            }
        }

        private void OpenDataFolder()
        {
            try
            {
                _store.EnsureDirectories();
                string explorerExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                using (Process.Start(File.Exists(explorerExe) ? explorerExe : "explorer.exe", "\"" + _store.RootDir + "\"")) { }
            }
            catch (Exception ex)
            {
                ModernDialog.ShowInfo(this, Text, I18n.T("بازکردن پوشه ناموفق بود:\n", "Failed to open folder:\n") + ex.Message,
                    ModernDialogKind.Error);
            }
        }

        private void BrowseAntigravityExe()
        {
            using (var ofd = new OpenFileDialog())
            {
                ofd.Title = I18n.T("انتخاب فایل اجرایی Antigravity.exe", "Select Antigravity.exe");
                ofd.Filter = I18n.T("Antigravity.exe|Antigravity.exe|برنامه‌های اجرایی (*.exe)|*.exe",
                                    "Antigravity.exe|Antigravity.exe|Executables (*.exe)|*.exe");
                if (ofd.ShowDialog(this) != DialogResult.OK) return;

                if (MutateConfigLocked(cfg => { cfg.AntigravityExePath = ofd.FileName; }, true))
                {
                    RefreshProfilesUi(true);
                }
            }
        }

        private void RestoreFromTray()
        {
            if (IsDisposed || Disposing) return;
            ShowInTaskbar = true;
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
        }

        private bool _resourcesDisposed;

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_allowExit && _config.CloseToTray && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                ShowInTaskbar = false;
                _trayIcon.ShowBalloonTip(2000, "Antigravity Switcher",
                    I18n.T("برنامه در System Tray فعال است.", "Running in the System Tray."), ToolTipIcon.Info);
                return;
            }
            if (!_allowExit && e.CloseReason == CloseReason.UserClosing && !ConfirmExitIfBusy())
            {
                e.Cancel = true;
                return;
            }
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_resourcesDisposed)
            {
                _resourcesDisposed = true;
                Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnSystemPreferenceChanged;
                if (_statusTimer != null)
                {
                    try { _statusTimer.Stop(); } catch { }
                    try { _statusTimer.Dispose(); } catch { }
                }
                if (_showWindowWaitHandle != null)
                {
                    try
                    {
                        using (var done = new System.Threading.ManualResetEvent(false))
                        {
                            _showWindowWaitHandle.Unregister(done);
                            done.WaitOne(500);
                        }
                    }
                    catch { }
                    _showWindowWaitHandle = null;
                }
                if (_showWindowEvent != null)
                {
                    try { _showWindowEvent.Dispose(); } catch { }
                }
                if (_trayIcon != null)
                {
                    try { _trayIcon.Visible = false; } catch { }
                    try { _trayIcon.Dispose(); } catch { }
                }
                if (_trayMenu != null)
                {
                    try { _trayMenu.Dispose(); } catch { }
                }
                if (_logoBox != null && _logoBox.Image != null)
                {
                    try { _logoBox.Image.Dispose(); } catch { }
                    _logoBox.Image = null;
                }
                if (_appIcon != null)
                {
                    try { Icon = null; } catch { }
                    try { _appIcon.Dispose(); } catch { }
                }
            }
            base.Dispose(disposing);
        }
    }
}
