using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Windows.Forms;

namespace AntigravitySwitcher
{
    internal sealed class ColorSwatchControl : Control
    {
        private sealed class SwatchAccessibleObject : ControlAccessibleObject
        {
            private readonly ColorSwatchControl _owner;
            public SwatchAccessibleObject(ColorSwatchControl owner) : base(owner) { _owner = owner; }
            public override AccessibleStates State
            {
                get
                {
                    AccessibleStates st = base.State;
                    if (_owner.Selected) st |= AccessibleStates.Checked;
                    return st;
                }
            }
        }

        public string ColorHex { get; set; }
        public bool Selected { get; set; }

        protected override AccessibleObject CreateAccessibilityInstance()
        {
            return new SwatchAccessibleObject(this);
        }

        public ColorSwatchControl()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor |
                     ControlStyles.Selectable, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            TabStop = true;
            AccessibleRole = AccessibleRole.RadioButton;
            Size = new Size(28, 28);
        }

        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
            {
                e.Handled = true;
                OnClick(EventArgs.Empty);
            }
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color c = Theme.ParseHex(ColorHex, Theme.AccentBlue);
            Color ringColor = Theme.IsDark ? Color.White : Theme.TextPrimary;

            if (Focused)
            {
                using (var focusPen = new Pen(Theme.AccentCyan, 1.5f))
                {
                    g.DrawEllipse(focusPen, 0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
                }
            }

            if (Selected)
            {
                using (var ring = new Pen(ringColor, 2f))
                {
                    g.DrawEllipse(ring, 3, 3, Width - 6, Height - 6);
                }
                using (var b = new SolidBrush(c))
                {
                    g.FillEllipse(b, 6, 6, Width - 12, Height - 12);
                }
            }
            else
            {
                using (var b = new SolidBrush(c))
                {
                    g.FillEllipse(b, 4, 4, Width - 8, Height - 8);
                }
            }
        }
    }

    internal sealed class ProfileEditDialog : Form
    {
        private readonly TextBox _noteBox;
        private string _selectedColor;
        private readonly List<ColorSwatchControl> _swatches = new List<ColorSwatchControl>();

        public string ProfileNote { get { return _noteBox.Text.Trim(); } }
        public string ProfileColorHex { get { return _selectedColor; } }

        public ProfileEditDialog(ProfileItem profile, bool privacyMode)
        {
            if (profile == null) throw new ArgumentNullException("profile");
            _selectedColor = string.IsNullOrWhiteSpace(profile.ColorHex) ? Theme.PaletteHexes[0] : profile.ColorHex;

            Text = I18n.T("شخصی‌سازی پروفایل", "Customize Profile");
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            BackColor = Theme.BgWindow;
            ForeColor = Theme.TextPrimary;
            ClientSize = new Size(410, 260);
            Font = Theme.GetCachedFont(9.5f, FontStyle.Regular);
            RightToLeft = RightToLeft.No;
            RightToLeftLayout = false;

            Load += (s, e) => Theme.ApplyDarkTitleBar(this);

            string titleText = !string.IsNullOrWhiteSpace(profile.AccountEmail)
                ? (privacyMode ? Theme.MaskEmail(profile.AccountEmail) : profile.AccountEmail)
                : profile.Name;

            var lblAccount = new Label
            {
                Text = titleText,
                Location = new Point(22, 18),
                Size = new Size(366, 26),
                Font = Theme.GetCachedMonoFont(11f, FontStyle.Bold),
                ForeColor = Theme.TextPrimary,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                UseMnemonic = false
            };

            var lblHint = new Label
            {
                Text = I18n.T("نام نمایشی به‌صورت خودکار از جیمیل Antigravity خوانده می‌شود.", "Display name is read automatically from Antigravity's Gmail."),
                Location = new Point(22, 44),
                Size = new Size(366, 22),
                Font = Theme.GetCachedFont(8.5f, FontStyle.Regular),
                ForeColor = Theme.TextMuted,
                RightToLeft = I18n.IsRtl ? RightToLeft.Yes : RightToLeft.No,
                TextAlign = ContentAlignment.MiddleLeft
            };

            var lblNote = new Label
            {
                Text = I18n.T("برچسب یا یادداشت کوتاه (اختیاری — مثلاً کار، شخصی):", "Short tag or note (optional — e.g., Work, Personal):"),
                Location = new Point(22, 78),
                Size = new Size(366, 22),
                Font = Theme.GetCachedFont(9f, FontStyle.Regular),
                ForeColor = Theme.TextSecondary,
                RightToLeft = I18n.IsRtl ? RightToLeft.Yes : RightToLeft.No,
                TextAlign = ContentAlignment.MiddleLeft
            };

            var noteFrame = new Panel
            {
                Location = new Point(22, 104),
                Size = new Size(366, 34),
                BackColor = Theme.BgInput,
                Padding = new Padding(8, 6, 8, 6)
            };
            noteFrame.Paint += (s, e) =>
            {
                using (var pen = new Pen(Theme.BorderStrong))
                {
                    e.Graphics.DrawRectangle(pen, 0, 0, noteFrame.Width - 1, noteFrame.Height - 1);
                }
            };

            _noteBox = new TextBox
            {
                BorderStyle = BorderStyle.None,
                BackColor = Theme.BgInput,
                ForeColor = Theme.TextPrimary,
                Dock = DockStyle.Fill,
                Font = Theme.GetCachedFont(9.5f, FontStyle.Regular),
                RightToLeft = I18n.IsRtl ? RightToLeft.Yes : RightToLeft.No,
                Text = profile.Description ?? "",
                MaxLength = 120,
                AccessibleName = I18n.T("یادداشت پروفایل", "Profile note")
            };
            noteFrame.Controls.Add(_noteBox);

            var lblColor = new Label
            {
                Text = I18n.T("رنگ نشانگر کارت:", "Card accent color:"),
                Location = new Point(22, 150),
                Size = new Size(366, 22),
                Font = Theme.GetCachedFont(9f, FontStyle.Regular),
                ForeColor = Theme.TextSecondary,
                RightToLeft = I18n.IsRtl ? RightToLeft.Yes : RightToLeft.No,
                TextAlign = ContentAlignment.MiddleLeft
            };

            bool rtl = I18n.IsRtl;
            int startX = rtl ? (388 - 30) : 22;
            int stepX = rtl ? -38 : 38;
            for (int i = 0; i < Theme.PaletteHexes.Length; i++)
            {
                string hex = Theme.PaletteHexes[i];
                var swatch = new ColorSwatchControl
                {
                    Location = new Point(startX + (i * stepX), 178),
                    ColorHex = hex,
                    Selected = string.Equals(hex, _selectedColor, StringComparison.OrdinalIgnoreCase),
                    AccessibleName = I18n.T("رنگ کارت ", "Card color ") + hex
                };
                swatch.Click += (s, e) =>
                {
                    var picked = (ColorSwatchControl)s;
                    _selectedColor = picked.ColorHex;
                    foreach (ColorSwatchControl sw in _swatches)
                    {
                        sw.Selected = string.Equals(sw.ColorHex, _selectedColor, StringComparison.OrdinalIgnoreCase);
                        sw.Invalidate();
                    }
                };
                _swatches.Add(swatch);
                Controls.Add(swatch);
            }

            var btnSave = new ModernButton
            {
                Text = I18n.T("ذخیره", "Save"),
                Location = new Point(rtl ? 22 : (410 - 22 - 104), 212),
                Size = new Size(104, 34),
                FillColor = Theme.AccentBlue,
                HoverFillColor = Theme.AccentBlueHover,
                BorderColor = Theme.AccentBlue,
                TextColor = Color.White,
                RtlText = rtl
            };
            btnSave.Click += (s, e) => { DialogResult = DialogResult.OK; Close(); };

            var btnCancel = new ModernButton
            {
                Text = I18n.T("انصراف", "Cancel"),
                Location = new Point(rtl ? 136 : (btnSave.Left - 10 - 92), 212),
                Size = new Size(92, 34),
                FillColor = Theme.BgSurface,
                HoverFillColor = Theme.BgCardHover,
                BorderColor = Theme.BorderStrong,
                TextColor = Theme.TextSecondary,
                RtlText = rtl
            };
            btnCancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };

            Controls.AddRange(new Control[] { lblAccount, lblHint, lblNote, noteFrame, lblColor, btnSave, btnCancel });
            AcceptButton = btnSave;
            CancelButton = btnCancel;
        }
    }

    internal sealed class QuotaDetailDialog : Form
    {
        public QuotaDetailDialog(ProfileItem profile, bool privacyMode)
        {
            if (profile == null) throw new ArgumentNullException("profile");
            Text = I18n.T("سهمیه و مدل‌های در دسترس", "Quota & Available Models");
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            BackColor = Theme.BgWindow;
            ForeColor = Theme.TextPrimary;
            ClientSize = new Size(520, 440);
            Font = Theme.GetCachedFont(9.5f, FontStyle.Regular);
            RightToLeft = RightToLeft.No;
            RightToLeftLayout = false;

            Load += (s, e) => Theme.ApplyDarkTitleBar(this);

            string title = !string.IsNullOrWhiteSpace(profile.AccountEmail)
                ? (privacyMode ? Theme.MaskEmail(profile.AccountEmail) : profile.AccountEmail)
                : profile.Name;

            var header = new Panel
            {
                Dock = DockStyle.Top,
                Height = 68,
                BackColor = Theme.BgHeader
            };
            header.Paint += (s, e) =>
            {
                using (var pen = new Pen(Theme.Border))
                {
                    e.Graphics.DrawLine(pen, 0, header.Height - 1, header.Width, header.Height - 1);
                }
            };

            var lblTitle = new Label
            {
                Text = title,
                Location = new Point(22, 12),
                Size = new Size(476, 26),
                Font = Theme.GetCachedMonoFont(11.5f, FontStyle.Bold),
                ForeColor = Theme.TextPrimary,
                AutoEllipsis = true,
                UseMnemonic = false
            };

            string syncedText = (profile.Quota != null && !string.IsNullOrWhiteSpace(profile.Quota.UpdatedAt))
                ? I18n.T("آخرین همگام‌سازی: ", "Last synced: ") + Theme.FormatRelativePast(profile.Quota.UpdatedAt)
                : I18n.T("هنوز همگام‌سازی نشده است", "Not synced yet");

            var lblSynced = new Label
            {
                Text = syncedText,
                Location = new Point(22, 38),
                Size = new Size(476, 20),
                Font = Theme.GetCachedFont(8.5f, FontStyle.Regular),
                ForeColor = Theme.TextMuted,
                RightToLeft = I18n.IsRtl ? RightToLeft.Yes : RightToLeft.No,
                TextAlign = ContentAlignment.MiddleLeft
            };
            header.Controls.Add(lblTitle);
            header.Controls.Add(lblSynced);

            var content = new Panel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                Padding = new Padding(20, 14, 20, 14),
                BackColor = Theme.BgWindow
            };
            Theme.EnableDoubleBuffering(content);

            int y = 14;
            if (profile.Quota == null || profile.Quota.Groups == null || profile.Quota.Groups.Count == 0)
            {
                var emptyLbl = new Label
                {
                    Text = I18n.T("اطلاعات سهمیه برای این اکانت هنوز دریافت نشده است.\nروی این اکانت سوییچ کنید و دکمهٔ «همگام‌سازی سهمیه» را بزنید.",
                                  "Quota has not been synced for this account yet.\nSwitch to this account and click Sync Quota."),
                    Location = new Point(20, 50),
                    Size = new Size(460, 70),
                    ForeColor = Theme.TextSecondary,
                    Font = Theme.GetCachedFont(9.5f, FontStyle.Regular),
                    RightToLeft = I18n.IsRtl ? RightToLeft.Yes : RightToLeft.No,
                    TextAlign = ContentAlignment.MiddleCenter
                };
                content.Controls.Add(emptyLbl);
            }
            else
            {
                foreach (QuotaGroup g in profile.Quota.Groups)
                {
                    if (g == null) continue;
                    int bucketCount = g.Buckets != null ? g.Buckets.Count : 0;
                    var card = new QuotaGroupCard(g)
                    {
                        Location = new Point(20, y),
                        Size = new Size(462, 54 + (bucketCount * 46))
                    };
                    content.Controls.Add(card);
                    y += card.Height + 12;
                }

                var distinctModels = QuotaService.GetDistinctBaseModels(profile.Quota.AvailableModels);
                if (distinctModels.Count > 0)
                {
                    var lblModels = new Label
                    {
                        Text = I18n.T("مدل‌های در دسترس (", "Available models (") + distinctModels.Count + "):",
                        Location = new Point(20, y + 4),
                        Size = new Size(462, 24),
                        Font = Theme.GetCachedFont(9.2f, FontStyle.Bold),
                        ForeColor = Theme.TextPrimary,
                        RightToLeft = I18n.IsRtl ? RightToLeft.Yes : RightToLeft.No,
                        TextAlign = ContentAlignment.MiddleLeft
                    };
                    content.Controls.Add(lblModels);
                    y += 32;

                    var chipsPanel = new FlowLayoutPanel
                    {
                        Location = new Point(20, y),
                        Size = new Size(462, 110),
                        AutoSize = true,
                        MaximumSize = new Size(462, 0),
                        FlowDirection = FlowDirection.LeftToRight,
                        WrapContents = true,
                        BackColor = Color.Transparent
                    };
                    foreach (string model in distinctModels)
                    {
                        chipsPanel.Controls.Add(new ModelChip(model));
                    }
                    content.Controls.Add(chipsPanel);
                }
            }

            var footer = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 56,
                BackColor = Theme.BgHeader
            };
            footer.Paint += (s, e) =>
            {
                using (var pen = new Pen(Theme.Border))
                {
                    e.Graphics.DrawLine(pen, 0, 0, footer.Width, 0);
                }
            };

            var btnClose = new ModernButton
            {
                Text = I18n.T("بستن", "Close"),
                Location = new Point(I18n.IsRtl ? 20 : (520 - 20 - 96), 11),
                Size = new Size(96, 34),
                FillColor = Theme.BgSurface,
                HoverFillColor = Theme.BgCardHover,
                BorderColor = Theme.BorderStrong,
                TextColor = Theme.TextPrimary,
                RtlText = I18n.IsRtl
            };
            btnClose.Click += (s, e) => Close();
            footer.Controls.Add(btnClose);

            Controls.Add(content);
            Controls.Add(footer);
            Controls.Add(header);
            CancelButton = btnClose;
        }
    }

    internal sealed class QuotaGroupCard : Control
    {
        private readonly QuotaGroup _group;

        public QuotaGroupCard(QuotaGroup group)
        {
            _group = group;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.BgWindow;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath path = Theme.CreateRoundRect(rect, 10))
            {
                using (var fill = new SolidBrush(Theme.BgCard)) g.FillPath(fill, path);
                using (var border = new Pen(Theme.Border)) g.DrawPath(border, path);
            }

            using (Font fTitle = Theme.CreateMonoFont(9.8f, FontStyle.Bold))
            using (Font fDesc = Theme.CreateMonoFont(8f, FontStyle.Regular))
            using (Font fLabel = Theme.CreateFont(8.5f, FontStyle.Regular))
            using (Font fPct = Theme.CreateMonoFont(8.8f, FontStyle.Bold))
            {
                TextRenderer.DrawText(g, _group.Name, fTitle, new Rectangle(14, 10, Width - 28, 20),
                    Theme.TextPrimary, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g, _group.Description, fDesc, new Rectangle(14, 29, Width - 28, 16),
                    Theme.TextMuted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

                int y = 52;
                bool rtl = I18n.IsRtl;
                if (_group.Buckets == null) return;
                foreach (QuotaBucket b in _group.Buckets)
                {
                    if (b == null) continue;
                    bool invalid = double.IsNaN(b.RemainingFraction) || double.IsInfinity(b.RemainingFraction) || b.RemainingFraction < 0;
                    double frac = invalid ? 0 : Math.Max(0, Math.Min(1, b.RemainingFraction));
                    int pct = invalid ? -1 : (int)Math.Round(frac * 100.0);
                    Color fillColor = invalid ? Theme.TextMuted : Theme.QuotaColor(frac);
                    string pctText = invalid ? "—" : (pct + "%");

                    string winName = string.Equals(b.Window, "5h", StringComparison.OrdinalIgnoreCase)
                        ? I18n.T("سهمیهٔ ۵ ساعته", "5h Quota")
                        : (string.Equals(b.Window, "weekly", StringComparison.OrdinalIgnoreCase) ? I18n.T("سهمیهٔ هفتگی", "Weekly Quota") : (b.Name ?? ""));
                    string resetText = Theme.FormatCountdown(b.ResetTime);

                    if (rtl)
                    {
                        TextRenderer.DrawText(g, pctText, fPct, new Rectangle(14, y, 50, 18),
                            fillColor, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                        TextRenderer.DrawText(g, resetText, fLabel, new Rectangle(68, y, Math.Max(40, Width - 262), 18),
                            Theme.TextMuted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.RightToLeft | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                        TextRenderer.DrawText(g, winName, fLabel, new Rectangle(Width - 190, y, 176, 18),
                            Theme.TextSecondary, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.RightToLeft | TextFormatFlags.NoPrefix);
                    }
                    else
                    {
                        TextRenderer.DrawText(g, winName, fLabel, new Rectangle(14, y, 160, 18),
                            Theme.TextSecondary, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                        TextRenderer.DrawText(g, resetText, fLabel, new Rectangle(174, y, Math.Max(40, Width - 240), 18),
                            Theme.TextMuted, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                        TextRenderer.DrawText(g, pctText, fPct, new Rectangle(Width - 62, y, 48, 18),
                            fillColor, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                    }

                    var track = new RectangleF(14, y + 22, Width - 28, 8);
                    using (GraphicsPath tp = Theme.CreateRoundRect(track, 4))
                    using (var tb = new SolidBrush(Theme.BgTrack))
                    {
                        g.FillPath(tb, tp);
                    }

                    float fillW = (float)((Width - 28) * frac);
                    if (fillW > 2f)
                    {
                        float drawW = Math.Max(8f, fillW);
                        float fillX = rtl ? (Width - 14 - drawW) : 14f;
                        var fillRect = new RectangleF(fillX, y + 22, drawW, 8);
                        using (GraphicsPath fp = Theme.CreateRoundRect(fillRect, 4))
                        using (var fb = new SolidBrush(fillColor))
                        {
                            g.FillPath(fb, fp);
                        }
                    }

                    y += 46;
                }
            }
        }
    }

    internal sealed class ModelChip : Control
    {
        public ModelChip(string text)
        {
            Text = text;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer, true);
            Font = Theme.GetCachedMonoFont(8.2f, FontStyle.Regular);
            Size sz = TextRenderer.MeasureText(text, Font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPrefix);
            Size = new Size(sz.Width + 18, 26);
            Margin = new Padding(0, 0, 6, 6);
            BackColor = Theme.BgWindow;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath path = Theme.CreateRoundRect(rect, 12))
            {
                using (var brush = new SolidBrush(Theme.BgSurface)) g.FillPath(brush, path);
                using (var pen = new Pen(Theme.Border)) g.DrawPath(pen, path);
            }

            TextRenderer.DrawText(g, Text, Font, ClientRectangle, Theme.TextSecondary,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
    }

    internal enum ModernDialogKind
    {
        Info,
        Question,
        Warning,
        Error,
        Success
    }

    internal sealed class ModernDialog : Form
    {
        private ModernDialog(
            string title,
            string message,
            ModernDialogKind kind,
            bool showYesNo,
            string confirmText,
            string cancelText,
            bool confirmIsDanger)
        {
            bool rtl = I18n.IsRtl;

            Text = "Antigravity Switcher";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            BackColor = Theme.BgWindow;
            ForeColor = Theme.TextPrimary;
            Font = Theme.GetCachedFont(9.2f, FontStyle.Regular);
            RightToLeft = RightToLeft.No;
            RightToLeftLayout = false;

            Load += (s, e) => Theme.ApplyDarkTitleBar(this);

            int dlgWidth = 480;
            int pad = 22;
            int iconSize = 40;
            int msgAreaWidth = dlgWidth - (pad * 2) - iconSize - 16;

            // Colors & glyph per kind
            Color accent;
            Color accentBg;
            string glyph;
            switch (kind)
            {
                case ModernDialogKind.Warning:
                    accent = Theme.AccentAmber;
                    accentBg = Theme.AccentAmberBg;
                    glyph = "!";
                    break;
                case ModernDialogKind.Error:
                    accent = Theme.AccentRed;
                    accentBg = Theme.AccentRedBg;
                    glyph = "×";
                    break;
                case ModernDialogKind.Success:
                    accent = Theme.AccentGreen;
                    accentBg = Theme.AccentGreenBg;
                    glyph = "✓";
                    break;
                case ModernDialogKind.Question:
                    accent = Theme.AccentBlue;
                    accentBg = Theme.IsDark ? Color.FromArgb(20, 38, 68) : Color.FromArgb(219, 234, 254);
                    glyph = "⇄";
                    break;
                default:
                    accent = Theme.AccentCyan;
                    accentBg = Theme.VersionBadgeBg;
                    glyph = "i";
                    break;
            }

            // Measure message height cleanly with word wrap
            TextFormatFlags msgFlags = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix |
                                       (rtl ? (TextFormatFlags.Right | TextFormatFlags.RightToLeft) : TextFormatFlags.Left);
            Size measured;
            using (Font measureFont = Theme.CreateFont(9.2f, FontStyle.Regular))
            {
                measured = TextRenderer.MeasureText(
                    message ?? "",
                    measureFont,
                    new Size(msgAreaWidth, int.MaxValue),
                    msgFlags
                );
            }
            int msgHeight = Math.Max(42, measured.Height + 6);
            int maxBodyHeight = Math.Max(220, (int)(Screen.PrimaryScreen.WorkingArea.Height * 0.6));
            bool needsScroll = (msgHeight + 64) > maxBodyHeight;
            int bodyHeight = Math.Min(maxBodyHeight, Math.Max(iconSize + 36, msgHeight + 64));
            int footerHeight = 60;

            ClientSize = new Size(dlgWidth, bodyHeight + footerHeight);

            var bodyPanel = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.BgWindow,
                AutoScroll = needsScroll
            };
            if (needsScroll)
            {
                bodyPanel.AutoScrollMinSize = new Size(0, msgHeight + 64);
            }
            Theme.EnableDoubleBuffering(bodyPanel);

            int iconX = rtl ? (dlgWidth - pad - iconSize) : pad;
            var iconBadge = new Panel
            {
                Location = new Point(iconX, 22),
                Size = new Size(iconSize, iconSize),
                BackColor = Color.Transparent
            };
            Theme.EnableDoubleBuffering(iconBadge);
            iconBadge.Paint += (s, e) =>
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                var rf = new RectangleF(1, 1, iconSize - 2, iconSize - 2);
                using (GraphicsPath p = Theme.CreateRoundRect(rf, 12))
                {
                    using (var b = new SolidBrush(accentBg)) g.FillPath(b, p);
                    using (var pen = new Pen(Color.FromArgb(90, accent.R, accent.G, accent.B), 1.2f)) g.DrawPath(pen, p);
                }
                using (Font gf = new Font("Segoe UI Symbol", glyph == "×" ? 16f : 14f, FontStyle.Bold))
                {
                    TextRenderer.DrawText(g, glyph, gf, iconBadge.ClientRectangle, accent,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
                }
            };

            int textX = rtl ? pad : (pad + iconSize + 16);
            string headingText = title ?? "";
            string bodyText = message ?? "";
            Rectangle headingRect = new Rectangle(textX, 20, msgAreaWidth, 24);
            Rectangle bodyRect = new Rectangle(textX, 50, msgAreaWidth, msgHeight);

            bodyPanel.Scroll += (s, e) => bodyPanel.Invalidate();
            bodyPanel.MouseWheel += (s, e) => bodyPanel.Invalidate();
            bodyPanel.Paint += (s, e) =>
            {
                Graphics g = e.Graphics;
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                int scrollY = bodyPanel.AutoScrollPosition.Y;
                Rectangle scrolledHeading = new Rectangle(headingRect.X, headingRect.Y + scrollY, headingRect.Width, headingRect.Height);
                Rectangle scrolledBody = new Rectangle(bodyRect.X, bodyRect.Y + scrollY, bodyRect.Width, bodyRect.Height);

                TextFormatFlags hFlags = (rtl ? (TextFormatFlags.Right | TextFormatFlags.RightToLeft) : TextFormatFlags.Left) |
                                         TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
                TextFormatFlags bFlags = (rtl ? (TextFormatFlags.Right | TextFormatFlags.RightToLeft) : TextFormatFlags.Left) |
                                         TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;

                using (Font headingFont = Theme.CreateFont(10.5f, FontStyle.Bold))
                using (Font bodyFont = Theme.CreateFont(9.2f, FontStyle.Regular))
                {
                    TextRenderer.DrawText(g, headingText, headingFont, scrolledHeading, Theme.TextPrimary, hFlags);
                    TextRenderer.DrawText(g, bodyText, bodyFont, scrolledBody, Theme.TextSecondary, bFlags);
                }
            };

            bodyPanel.Controls.Add(iconBadge);

            var footerPanel = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = footerHeight,
                BackColor = Theme.BgHeader
            };
            Theme.EnableDoubleBuffering(footerPanel);
            footerPanel.Paint += (s, e) =>
            {
                using (var pen = new Pen(Theme.Border))
                {
                    e.Graphics.DrawLine(pen, 0, 0, footerPanel.Width, 0);
                }
            };

            Color confirmFill = confirmIsDanger ? Theme.AccentRed : Theme.AccentBlue;
            Color confirmHover = confirmIsDanger
                ? Color.FromArgb(Math.Max(0, Theme.AccentRed.R - 24), Math.Max(0, Theme.AccentRed.G - 20), Math.Max(0, Theme.AccentRed.B - 20))
                : Theme.AccentBlueHover;

            if (showYesNo)
            {
                string okLabel = string.IsNullOrWhiteSpace(confirmText) ? I18n.T("تأیید", "Confirm") : confirmText;
                string noLabel = string.IsNullOrWhiteSpace(cancelText) ? I18n.T("انصراف", "Cancel") : cancelText;

                int okW;
                int noW;
                using (Font btnMeasureFont = Theme.CreateFont(9.2f, FontStyle.Bold))
                {
                    okW = Math.Max(118, TextRenderer.MeasureText(okLabel, btnMeasureFont).Width + 32);
                    noW = Math.Max(92, TextRenderer.MeasureText(noLabel, btnMeasureFont).Width + 28);
                }

                var btnConfirm = new ModernButton
                {
                    Text = okLabel,
                    Size = new Size(okW, 36),
                    Location = new Point(rtl ? pad : (dlgWidth - pad - okW), 12),
                    FillColor = confirmFill,
                    HoverFillColor = confirmHover,
                    BorderColor = confirmFill,
                    TextColor = Color.White,
                    Font = Theme.GetCachedFont(9.2f, FontStyle.Bold),
                    CornerRadius = 9,
                    RtlText = rtl,
                    DialogResult = DialogResult.Yes
                };
                btnConfirm.Click += (s, e) => { DialogResult = DialogResult.Yes; Close(); };

                var btnCancel = new ModernButton
                {
                    Text = noLabel,
                    Size = new Size(noW, 36),
                    Location = new Point(rtl ? (btnConfirm.Right + 10) : (btnConfirm.Left - 10 - noW), 12),
                    FillColor = Theme.BgSurface,
                    HoverFillColor = Theme.BgCardHover,
                    BorderColor = Theme.BorderStrong,
                    TextColor = Theme.TextSecondary,
                    Font = Theme.GetCachedFont(9.2f, FontStyle.Bold),
                    CornerRadius = 9,
                    RtlText = rtl,
                    DialogResult = DialogResult.No
                };
                btnCancel.Click += (s, e) => { DialogResult = DialogResult.No; Close(); };

                footerPanel.Controls.Add(btnConfirm);
                footerPanel.Controls.Add(btnCancel);
                AcceptButton = btnConfirm;
                CancelButton = btnCancel;
            }
            else
            {
                string okLabel = string.IsNullOrWhiteSpace(confirmText) ? I18n.T("متوجه شدم", "OK") : confirmText;
                int okW;
                using (Font btnMeasureFont = Theme.CreateFont(9.2f, FontStyle.Bold))
                {
                    okW = Math.Max(108, TextRenderer.MeasureText(okLabel, btnMeasureFont).Width + 32);
                }

                var btnOk = new ModernButton
                {
                    Text = okLabel,
                    Size = new Size(okW, 36),
                    Location = new Point(rtl ? pad : (dlgWidth - pad - okW), 12),
                    FillColor = confirmFill,
                    HoverFillColor = confirmHover,
                    BorderColor = confirmFill,
                    TextColor = Color.White,
                    Font = Theme.GetCachedFont(9.2f, FontStyle.Bold),
                    CornerRadius = 9,
                    RtlText = rtl,
                    DialogResult = DialogResult.OK
                };
                btnOk.Click += (s, e) => { DialogResult = DialogResult.OK; Close(); };

                footerPanel.Controls.Add(btnOk);
                AcceptButton = btnOk;
                CancelButton = btnOk;
            }

            Controls.Add(bodyPanel);
            Controls.Add(footerPanel);
        }

        public static void ShowInfo(IWin32Window owner, string title, string message, ModernDialogKind kind = ModernDialogKind.Info, string okText = null)
        {
            using (var dlg = new ModernDialog(title, message, kind, false, okText, null, kind == ModernDialogKind.Error))
            {
                if (owner != null)
                {
                    dlg.StartPosition = FormStartPosition.CenterParent;
                    dlg.ShowDialog(owner);
                }
                else
                {
                    dlg.StartPosition = FormStartPosition.CenterScreen;
                    dlg.ShowInTaskbar = true;
                    dlg.TopMost = true;
                    using (Icon appIcon = Theme.LoadAppIcon())
                    {
                        try
                        {
                            dlg.Icon = appIcon;
                            dlg.Shown += (s, e) => BringToFrontForce(dlg);
                            dlg.ShowDialog();
                        }
                        finally
                        {
                            dlg.Icon = null;
                        }
                    }
                }
            }
        }

        public static bool ShowConfirm(
            IWin32Window owner,
            string title,
            string message,
            ModernDialogKind kind = ModernDialogKind.Question,
            string confirmText = null,
            string cancelText = null,
            bool confirmIsDanger = false)
        {
            using (var dlg = new ModernDialog(title, message, kind, true, confirmText, cancelText, confirmIsDanger))
            {
                DialogResult res;
                if (owner != null)
                {
                    dlg.StartPosition = FormStartPosition.CenterParent;
                    res = dlg.ShowDialog(owner);
                }
                else
                {
                    dlg.StartPosition = FormStartPosition.CenterScreen;
                    dlg.ShowInTaskbar = true;
                    dlg.TopMost = true;
                    using (Icon appIcon = Theme.LoadAppIcon())
                    {
                        try
                        {
                            dlg.Icon = appIcon;
                            dlg.Shown += (s, e) => BringToFrontForce(dlg);
                            res = dlg.ShowDialog();
                        }
                        finally
                        {
                            dlg.Icon = null;
                        }
                    }
                }
                return res == DialogResult.Yes;
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        private static void BringToFrontForce(Form form)
        {
            try
            {
                ShowWindow(form.Handle, 9); // SW_RESTORE
                form.TopMost = true;
                form.BringToFront();
                form.Activate();
                SetForegroundWindow(form.Handle);
            }
            catch
            {
            }
        }
    }

    internal sealed class UpdateDialog : Form
    {
        private readonly UpdateInfo _info;
        private readonly Func<bool> _canStartInstall;
        private readonly Action _requestExitForUpdate;
        private readonly Label _lblStatus;
        private readonly Panel _progressBar;
        private readonly ModernButton _btnInstall;
        private readonly ModernButton _btnPage;
        private readonly ModernButton _btnClose;

        private bool _isDownloading;
        private volatile bool _cancelRequested;
        private volatile bool _launchingUpdate;
        private readonly bool _canAutoInstall;
        private int _progressPct;
        private readonly object _tempDirLock = new object();
        private string _tempDir;
        private volatile bool _closing;
        private Icon _ownedIcon;

        public UpdateDialog(UpdateInfo info, Func<bool> canStartInstall, Action requestExitForUpdate)
        {
            if (info == null) throw new ArgumentNullException("info");
            _info = info;
            _canStartInstall = canStartInstall;
            _requestExitForUpdate = requestExitForUpdate;
            bool rtl = I18n.IsRtl;

            bool isInstalled = UpdateChecker.IsInstalledCopy();
            string modeLabel = isInstalled
                ? I18n.T("حالت نصب: نصبی (Setup) — آپدیت خودکار و بازراه‌اندازی", "Mode: Installed (Setup) — silent upgrade & restart")
                : I18n.T("حالت نصب: پرتابل (Portable) — جایگزینی امن و بازراه‌اندازی", "Mode: Portable — safe self-replace & restart");

            Text = I18n.T("به‌روزرسانی برنامه", "Software Update");
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            BackColor = Theme.BgWindow;
            ForeColor = Theme.TextPrimary;
            ClientSize = new Size(520, 466);
            Font = Theme.GetCachedFont(9.5f, FontStyle.Regular);
            RightToLeft = RightToLeft.No;
            RightToLeftLayout = false;

            Load += (s, e) =>
            {
                if (Owner == null)
                {
                    StartPosition = FormStartPosition.CenterScreen;
                    ShowInTaskbar = true;
                    try
                    {
                        _ownedIcon = Theme.LoadAppIcon();
                        Icon = _ownedIcon;
                    }
                    catch { }
                    CenterToScreen();
                }
                Theme.ApplyDarkTitleBar(this);
            };

            var header = new Panel
            {
                Dock = DockStyle.Top,
                Height = 86,
                BackColor = Theme.BgHeader
            };
            header.Paint += (s, e) =>
            {
                using (var pen = new Pen(Theme.Border))
                {
                    e.Graphics.DrawLine(pen, 0, header.Height - 1, header.Width, header.Height - 1);
                }
            };

            var lblTitle = new Label
            {
                Text = I18n.T(
                    "نسخهٔ جدید v" + info.LatestVersion + " آماده است!",
                    "Update Available: v" + info.LatestVersion
                ),
                Location = new Point(22, 12),
                Size = new Size(476, 26),
                Font = Theme.GetCachedFont(11.5f, FontStyle.Bold),
                ForeColor = Theme.AccentRed,
                RightToLeft = rtl ? RightToLeft.Yes : RightToLeft.No,
                TextAlign = ContentAlignment.MiddleLeft
            };

            var lblVersions = new Label
            {
                Text = I18n.T(
                    "نسخهٔ فعلی: v" + info.CurrentVersion + "  ←  نسخهٔ جدید: v" + info.LatestVersion + "   •   اکانت‌ها و تنظیمات حفظ می‌شوند",
                    "Current: v" + info.CurrentVersion + "  →  Latest: v" + info.LatestVersion + "   •   Accounts & settings preserved"
                ),
                Location = new Point(22, 39),
                Size = new Size(476, 20),
                Font = Theme.GetCachedFont(8.4f, FontStyle.Regular),
                ForeColor = Theme.TextSecondary,
                RightToLeft = rtl ? RightToLeft.Yes : RightToLeft.No,
                TextAlign = ContentAlignment.MiddleLeft
            };

            var lblMode = new Label
            {
                Text = modeLabel,
                Location = new Point(22, 62),
                Size = new Size(476, 18),
                Font = Theme.GetCachedFont(7.8f, FontStyle.Regular),
                ForeColor = Theme.TextMuted,
                RightToLeft = rtl ? RightToLeft.Yes : RightToLeft.No,
                TextAlign = ContentAlignment.MiddleLeft
            };
            header.Controls.Add(lblTitle);
            header.Controls.Add(lblVersions);
            header.Controls.Add(lblMode);

            var body = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.BgWindow,
                Padding = new Padding(22, 12, 22, 10)
            };

            var lblPrompt = new Label
            {
                Text = I18n.T(
                    "آیا مایلید این آپدیت با تأیید امنیتی SHA-256 دانلود و نصب شود؟",
                    "Download and install this update with SHA-256 verification?"
                ),
                Location = new Point(22, 10),
                Size = new Size(476, 22),
                Font = Theme.GetCachedFont(8.8f, FontStyle.Bold),
                ForeColor = Theme.TextPrimary,
                RightToLeft = rtl ? RightToLeft.Yes : RightToLeft.No,
                TextAlign = ContentAlignment.MiddleLeft
            };

            var notesFrame = new Panel
            {
                Location = new Point(22, 36),
                Size = new Size(476, 210),
                BackColor = Theme.BgInput,
                Padding = new Padding(10, 8, 10, 8)
            };
            notesFrame.Paint += (s, e) =>
            {
                using (var pen = new Pen(Theme.BorderStrong))
                {
                    e.Graphics.DrawRectangle(pen, 0, 0, notesFrame.Width - 1, notesFrame.Height - 1);
                }
            };

            var notesBox = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                BorderStyle = BorderStyle.None,
                ScrollBars = ScrollBars.Vertical,
                BackColor = Theme.BgInput,
                ForeColor = Theme.TextPrimary,
                Font = Theme.GetCachedFont(8.6f, FontStyle.Regular),
                Text = string.IsNullOrWhiteSpace(info.ReleaseNotes)
                    ? I18n.T("جزئیات تغییرات در صفحهٔ GitHub Release موجود است.", "See the GitHub Release page for full details.")
                    : info.ReleaseNotes,
                AccessibleName = I18n.T("تغییرات نسخه", "Release notes")
            };
            notesFrame.Controls.Add(notesBox);

            _lblStatus = new Label
            {
                Location = new Point(22, 252),
                Size = new Size(476, 36),
                Font = Theme.GetCachedFont(8.2f, FontStyle.Regular),
                ForeColor = Theme.TextSecondary,
                RightToLeft = rtl ? RightToLeft.Yes : RightToLeft.No,
                TextAlign = ContentAlignment.TopLeft,
                UseMnemonic = false,
                Text = ""
            };

            _progressBar = new Panel
            {
                Location = new Point(22, 294),
                Size = new Size(476, 10),
                BackColor = Color.Transparent,
                AccessibleRole = AccessibleRole.ProgressBar,
                AccessibleName = I18n.T("پیشرفت دانلود", "Download progress"),
                Visible = false
            };
            Theme.EnableDoubleBuffering(_progressBar);
            _progressBar.Paint += (s, e) =>
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var track = new RectangleF(0, 0, _progressBar.Width, _progressBar.Height);
                using (GraphicsPath tp = Theme.CreateRoundRect(track, 5))
                using (var tb = new SolidBrush(Theme.BgTrack))
                {
                    g.FillPath(tb, tp);
                }
                int pct = Math.Max(0, Math.Min(100, _progressPct));
                if (pct > 0)
                {
                    float w = Math.Max(10f, (_progressBar.Width * pct) / 100f);
                    float x = rtl ? (_progressBar.Width - w) : 0f;
                    var fill = new RectangleF(x, 0, w, _progressBar.Height);
                    using (GraphicsPath fp = Theme.CreateRoundRect(fill, 5))
                    using (var fb = new SolidBrush(Theme.AccentGreen))
                    {
                        g.FillPath(fb, fp);
                    }
                }
            };

            body.Controls.Add(lblPrompt);
            body.Controls.Add(notesFrame);
            body.Controls.Add(_lblStatus);
            body.Controls.Add(_progressBar);

            var footer = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 60,
                BackColor = Theme.BgHeader
            };
            footer.Paint += (s, e) =>
            {
                using (var pen = new Pen(Theme.Border))
                {
                    e.Graphics.DrawLine(pen, 0, 0, footer.Width, 0);
                }
            };

            int xCursor = rtl ? 20 : 500;
            Action<ModernButton> placeBtn = (btn) =>
            {
                if (rtl)
                {
                    btn.Location = new Point(xCursor, 12);
                    xCursor += btn.Width + 8;
                }
                else
                {
                    xCursor -= btn.Width;
                    btn.Location = new Point(xCursor, 12);
                    xCursor -= 8;
                }
                footer.Controls.Add(btn);
            };

            string targetUrl = isInstalled ? info.SetupDownloadUrl : info.PortableDownloadUrl;
            long targetSize = isInstalled ? info.SetupSizeBytes : info.PortableSizeBytes;
            _canAutoInstall = info.IsUpdateAvailable &&
                              !string.IsNullOrEmpty(targetUrl) &&
                              !string.IsNullOrEmpty(info.ChecksumsDownloadUrl) &&
                              !string.IsNullOrEmpty(info.ChecksumsSigDownloadUrl);

            lblPrompt.Text = _canAutoInstall
                ? I18n.T(
                    "آیا مایلید این آپدیت با تأیید امضای دیجیتال و SHA-256 دانلود و نصب شود؟",
                    "Download and install this update with signature & SHA-256 verification?"
                )
                : I18n.T(
                    "نصب خودکار برای این نسخه در دسترس نیست؛ می‌توانید از صفحهٔ انتشار دانلود کنید.",
                    "Automatic install is unavailable for this release; please download from the Release Page."
                );

            if (_canAutoInstall)
            {
                string sizeStr = UpdateChecker.FormatFileSize(targetSize);
                _btnInstall = new ModernButton
                {
                    Text = I18n.T("دانلود و نصب", "Download & Install") + (sizeStr.Length > 0 ? " (" + sizeStr + ")" : ""),
                    Size = new Size(188, 36),
                    FillColor = Theme.PrimaryGreenFill,
                    HoverFillColor = Theme.PrimaryGreenHover,
                    BorderColor = Theme.PrimaryGreenFill,
                    TextColor = Color.White,
                    Font = Theme.GetCachedFont(8.8f, FontStyle.Bold),
                    CornerRadius = 9,
                    RtlText = rtl,
                    Enabled = true
                };
                _btnInstall.Click += (s, e) => StartInAppUpdate(isInstalled);
                placeBtn(_btnInstall);
                AcceptButton = _btnInstall;
            }
            else
            {
                _lblStatus.ForeColor = Theme.AccentAmber;
                _lblStatus.Text = I18n.T(
                    "بستهٔ خودکار، SHA256SUMS.txt یا امضای دیجیتال SHA256SUMS.txt.sig برای این نسخه پیدا نشد.",
                    "Auto-update package, SHA256SUMS.txt, or SHA256SUMS.txt.sig was not found for this release."
                );
            }

            _btnPage = new ModernButton
            {
                Text = I18n.T("صفحهٔ تغییرات", "Release Page"),
                Size = new Size(116, 36),
                FillColor = Theme.BgSurface,
                HoverFillColor = Theme.BgCardHover,
                BorderColor = Theme.BorderStrong,
                TextColor = Theme.AccentCyan,
                Font = Theme.GetCachedFont(8.6f, FontStyle.Bold),
                CornerRadius = 9,
                RtlText = rtl
            };
            _btnPage.Click += (s, e) => OpenUrlSafe(info.ReleasePageUrl);
            placeBtn(_btnPage);
            if (AcceptButton == null) AcceptButton = _btnPage;

            _btnClose = new ModernButton
            {
                Text = I18n.T("فعلاً نه", "Later"),
                Size = new Size(86, 36),
                FillColor = Theme.BgSurface,
                HoverFillColor = Theme.BgCardHover,
                BorderColor = Theme.Border,
                TextColor = Theme.TextSecondary,
                Font = Theme.GetCachedFont(8.6f, FontStyle.Bold),
                CornerRadius = 9,
                RtlText = rtl
            };
            _btnClose.Click += (s, e) =>
            {
                if (_isDownloading)
                {
                    _cancelRequested = true;
                    _btnClose.Enabled = false;
                    UpdateChecker.AbortActiveDownload();
                    _lblStatus.Text = I18n.T("در حال لغو دانلود…", "Cancelling download…");
                }
                else
                {
                    Close();
                }
            };
            placeBtn(_btnClose);
            CancelButton = _btnClose;

            Controls.Add(body);
            Controls.Add(footer);
            Controls.Add(header);
        }

        private void StartInAppUpdate(bool isInstalled)
        {
            if (_isDownloading) return;
            if (_canStartInstall != null && !_canStartInstall())
            {
                ModernDialog.ShowInfo(
                    this,
                    Text,
                    I18n.T(
                        "یک عملیات سوییچ اکانت یا همگام‌سازی سهمیه در حال اجرا است. لطفاً پس از پایان آن دوباره تلاش کنید.",
                        "An account switch or quota sync is currently running. Please try again after it finishes."
                    ),
                    ModernDialogKind.Warning
                );
                return;
            }

            if (!isInstalled)
            {
                string exeDir = Path.GetDirectoryName(Application.ExecutablePath);
                if (!UpdateChecker.CanWriteToDirectory(exeDir))
                {
                    ModernDialog.ShowInfo(
                        this,
                        Text,
                        I18n.T(
                            "پوشهٔ فعلی برنامه قابل نوشتن نیست. لطفاً فایل را از صفحهٔ انتشار دانلود کنید یا نسخهٔ نصبی (Setup) را استفاده نمایید.",
                            "The current app folder is read-only. Please download from the Release Page or use the Setup installer."
                        ),
                        ModernDialogKind.Warning
                    );
                    return;
                }
            }

            string assetName = isInstalled ? _info.SetupAssetName : _info.PortableAssetName;
            string assetUrl = isInstalled ? _info.SetupDownloadUrl : _info.PortableDownloadUrl;
            long assetSize = isInstalled ? _info.SetupSizeBytes : _info.PortableSizeBytes;
            string checksumsUrl = _info.ChecksumsDownloadUrl;
            long checksumsSize = _info.ChecksumsSizeBytes;
            string checksumsSigUrl = _info.ChecksumsSigDownloadUrl;
            long checksumsSigSize = _info.ChecksumsSigSizeBytes;

            _isDownloading = true;
            _cancelRequested = false;
            _progressPct = 0;
            _progressBar.Visible = true;
            _progressBar.Invalidate();
            _btnInstall.Enabled = false;
            _btnPage.Enabled = false;
            _btnClose.Enabled = true;
            _btnClose.Text = I18n.T("لغو", "Cancel");
            _lblStatus.ForeColor = Theme.TextSecondary;
            _lblStatus.Text = I18n.T("در حال دانلود نسخهٔ v" + _info.LatestVersion + "…", "Downloading v" + _info.LatestVersion + "…");

            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                string tempDir = null;
                string err = null;
                bool readyToLaunch = false;
                string stagedExe = null;
                string expectedHash = null;

                try
                {
                    tempDir = UpdateChecker.CreateTempUpdateDir();
                    lock (_tempDirLock) { _tempDir = tempDir; }

                    string sumsPath = Path.Combine(tempDir, "SHA256SUMS.txt");
                    if (!UpdateChecker.DownloadFileWithProgress(checksumsUrl, sumsPath, checksumsSize, UpdateChecker.MaxChecksumsBytes, null, () => _cancelRequested, out err))
                    {
                        return;
                    }

                    string sigPath = Path.Combine(tempDir, "SHA256SUMS.txt.sig");
                    if (!UpdateChecker.DownloadFileWithProgress(checksumsSigUrl, sigPath, checksumsSigSize, UpdateChecker.MaxSignatureBytes, null, () => _cancelRequested, out err))
                    {
                        return;
                    }

                    byte[] sumsRawBytes = File.ReadAllBytes(sumsPath);
                    string sigText = File.ReadAllText(sigPath, System.Text.Encoding.UTF8);
                    if (!UpdateChecker.VerifyDetachedRsaSignature(sumsRawBytes, sigText, UpdateChecker.PinnedReleasePublicKeyXml))
                    {
                        err = I18n.T(
                            "امضای دیجیتال انتشار (SHA256SUMS.txt.sig) نامعتبر است؛ نصب خودکار برای ایمنی متوقف شد. لطفاً از صفحهٔ انتشار بررسی کنید.",
                            "Release signature (SHA256SUMS.txt.sig) verification failed; automatic install aborted for safety. Please check the Release Page."
                        );
                        return;
                    }

                    var sums = UpdateChecker.ParseSha256Sums(System.Text.Encoding.UTF8.GetString(sumsRawBytes));
                    if (!sums.TryGetValue(assetName, out expectedHash))
                    {
                        err = I18n.T(
                            "هش SHA-256 برای فایل «" + assetName + "» در SHA256SUMS.txt یافت نشد. نصب خودکار متوقف شد.",
                            "SHA-256 checksum for \"" + assetName + "\" was not found in SHA256SUMS.txt. Automatic install aborted."
                        );
                        return;
                    }

                    stagedExe = Path.Combine(tempDir, assetName);
                    bool downloaded = UpdateChecker.DownloadFileWithProgress(
                        assetUrl,
                        stagedExe,
                        assetSize,
                        (pct, rec, total) =>
                        {
                            if (!IsDisposed && IsHandleCreated)
                            {
                                try
                                {
                                    BeginInvoke(new Action(() =>
                                    {
                                        if (IsDisposed || Disposing || _cancelRequested) return;
                                        _progressPct = pct >= 0 ? pct : 0;
                                        _progressBar.Invalidate();
                                        string sizeProg = "\u200E" + UpdateChecker.FormatFileSize(rec) + " / " + UpdateChecker.FormatFileSize(total) + "\u200E";
                                        string label = pct >= 0
                                            ? I18n.T("در حال دانلود نسخهٔ v" + _info.LatestVersion + "… ", "Downloading v" + _info.LatestVersion + "… ") + pct + "% (" + sizeProg + ")"
                                            : I18n.T("در حال دانلود نسخهٔ v" + _info.LatestVersion + "… ", "Downloading v" + _info.LatestVersion + "… ") + UpdateChecker.FormatFileSize(rec);
                                        _lblStatus.Text = label;
                                    }));
                                }
                                catch { }
                            }
                        },
                        () => _cancelRequested,
                        out err
                    );
                    if (!downloaded || _cancelRequested) return;

                    if (!IsDisposed && IsHandleCreated)
                    {
                        try
                        {
                            BeginInvoke(new Action(() =>
                            {
                                if (IsDisposed || Disposing || _cancelRequested) return;
                                _progressPct = 100;
                                _progressBar.Invalidate();
                                _lblStatus.Text = I18n.T("در حال بررسی صحت فایل (SHA-256)…", "Verifying file integrity (SHA-256)…");
                            }));
                        }
                        catch { }
                    }

                    if (!UpdateChecker.VerifyFileSha256(stagedExe, expectedHash))
                    {
                        try { if (File.Exists(stagedExe)) File.Delete(stagedExe); } catch { }
                        err = I18n.T(
                            "صحت فایل دانلودشده تأیید نشد و برای ایمنی حذف گردید. لطفاً دوباره تلاش کنید یا فایل را مستقیم از GitHub دریافت کنید.",
                            "Downloaded file SHA-256 verification failed and the file was deleted for safety. Please retry or download directly from GitHub."
                        );
                        return;
                    }

                    // Log Authenticode status without blocking unsigned community builds
                    int winTrustCode;
                    bool signed = UpdateChecker.HasTrustedAuthenticodeSignature(stagedExe, out winTrustCode);
                    Program.LogStep("Update downloaded v" + _info.LatestVersion + " sig=OK sha256=OK authenticode=" + (signed ? "TRUSTED" : ("UNSIGNED_OR_UNTRUSTED(0x" + winTrustCode.ToString("X8") + ")")));

                    if (_cancelRequested)
                    {
                        err = I18n.T("دانلود لغو شد.", "Download cancelled.");
                        return;
                    }

                    readyToLaunch = true;
                }
                catch (Exception ex)
                {
                    err = I18n.T("خطا در آماده‌سازی آپدیت: ", "Failed to prepare update: ") + ex.Message;
                }
                finally
                {
                    if (!IsDisposed && IsHandleCreated && !_closing)
                    {
                        try
                        {
                            BeginInvoke(new Action(() =>
                            {
                                _isDownloading = false;
                                if (IsDisposed || Disposing || _closing)
                                {
                                    CleanupTempDirAsync();
                                    return;
                                }
                                if (readyToLaunch && !_cancelRequested && !string.IsNullOrEmpty(stagedExe))
                                {
                                    // Final safety check before closing and launching updater
                                    if (_canStartInstall != null && !_canStartInstall())
                                    {
                                        CleanupTempDirAsync();
                                        ResetUiAfterFailure(I18n.T(
                                            "یک عملیات سوییچ یا همگام‌سازی تازه شروع شد. لطفاً پس از اتمام آن دوباره تلاش کنید.",
                                            "A switch or sync operation just started. Please retry installing the update after it finishes."
                                        ));
                                        return;
                                    }

                                    try
                                    {
                                        _lblStatus.ForeColor = Theme.AccentGreen;
                                        _lblStatus.Text = isInstalled
                                            ? I18n.T("در حال اجرای نصاب و بازراه‌اندازی برنامه…", "Launching installer and restarting…")
                                            : I18n.T("در حال جایگزینی فایل و بازراه‌اندازی برنامه…", "Replacing executable and restarting…");
                                        _launchingUpdate = true;

                                        if (isInstalled)
                                        {
                                            UpdateChecker.LaunchSetupInstaller(stagedExe);
                                        }
                                        else
                                        {
                                            UpdateChecker.LaunchPortableSelfReplace(stagedExe, Application.ExecutablePath, tempDir, expectedHash);
                                        }

                                        Close();
                                        if (_requestExitForUpdate != null) _requestExitForUpdate();
                                    }
                                    catch (Exception launchEx)
                                    {
                                        _launchingUpdate = false;
                                        CleanupTempDirAsync();
                                        ResetUiAfterFailure(I18n.T("اجرای نصاب ناموفق بود: ", "Failed to launch updater: ") + launchEx.Message);
                                    }
                                }
                                else
                                {
                                    CleanupTempDirAsync();
                                    ResetUiAfterFailure(err ?? (_cancelRequested
                                        ? I18n.T("دانلود لغو شد.", "Download cancelled.")
                                        : I18n.T("آپدیت ناموفق بود.", "Update failed.")));
                                }
                            }));
                        }
                        catch
                        {
                            if (!_launchingUpdate) CleanupTempDir();
                        }
                    }
                    else if (!_launchingUpdate)
                    {
                        CleanupTempDir();
                    }
                }
            });
        }

        private void ResetUiAfterFailure(string message)
        {
            _progressBar.Visible = false;
            if (_btnInstall != null) _btnInstall.Enabled = _canAutoInstall;
            _btnPage.Enabled = true;
            _btnClose.Enabled = true;
            _btnClose.Text = I18n.T("فعلاً نه", "Later");
            _lblStatus.ForeColor = _cancelRequested ? Theme.TextMuted : Theme.AccentAmber;
            _lblStatus.Text = message;
        }

        private void CleanupTempDirAsync()
        {
            string dir;
            lock (_tempDirLock)
            {
                dir = _tempDir;
                _tempDir = null;
            }
            if (string.IsNullOrEmpty(dir)) return;
            System.Threading.ThreadPool.QueueUserWorkItem(_ => DeleteStagingDirSafe(dir));
        }

        private void CleanupTempDir()
        {
            string dir;
            lock (_tempDirLock)
            {
                dir = _tempDir;
                _tempDir = null;
            }
            DeleteStagingDirSafe(dir);
        }

        private static void DeleteStagingDirSafe(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    if (!Directory.Exists(dir)) return;
                    if (ProfileStore.ContainsReparsePointInAncestors(dir) || ProfileStore.ContainsReparsePoint(dir)) return;
                    Directory.Delete(dir, true);
                    return;
                }
                catch
                {
                    System.Threading.Thread.Sleep(150);
                }
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            lock (_tempDirLock) { _closing = true; }
            if (_isDownloading && !_launchingUpdate)
            {
                _cancelRequested = true;
                UpdateChecker.AbortActiveDownload();
            }
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _ownedIcon != null)
            {
                try { Icon = null; } catch { }
                try { _ownedIcon.Dispose(); } catch { }
                _ownedIcon = null;
            }
            base.Dispose(disposing);
        }

        private void OpenUrlSafe(string url)
        {
            try
            {
                UpdateChecker.OpenTrustedUrl(url);
            }
            catch (Exception ex)
            {
                ModernDialog.ShowInfo(
                    this,
                    Text,
                    I18n.T("بازکردن مرورگر ناموفق بود:\n", "Failed to open browser:\n") + ex.Message,
                    ModernDialogKind.Error
                );
            }
        }
    }
}
