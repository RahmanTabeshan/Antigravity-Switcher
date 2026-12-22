using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace AntigravitySwitcher
{
    internal sealed class AccountCard : Control
    {
        private readonly ProfileItem _profile;
        private readonly bool _isActive;
        private readonly bool _privacyMode;
        private bool _hover;
        private bool _isSyncing;
        private bool _syncEnabled = true;
        private int _hoverZone; // 0=none, 1=primaryBtn, 2=moreBtn, 3=modelsPill, 4=refreshBtn
        private Rectangle _primaryBtnRect;
        private Rectangle _refreshBtnRect;
        private Rectangle _moreBtnRect;
        private Rectangle _modelsPillRect;

        public ProfileItem Profile { get { return _profile; } }
        public bool IsSyncing { get { return _isSyncing; } set { if (_isSyncing != value) { _isSyncing = value; Invalidate(); } } }
        public bool SyncEnabled { get { return _syncEnabled; } set { if (_syncEnabled != value) { _syncEnabled = value; Invalidate(); } } }

        public event EventHandler SwitchRequested;
        public event EventHandler SyncRequested;
        public event EventHandler DetailsRequested;
        public event EventHandler<Point> MenuRequested;

        public AccountCard(ProfileItem profile, bool isActive, bool privacyMode)
        {
            _profile = profile;
            _isActive = isActive;
            _privacyMode = privacyMode;

            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.Selectable, true);
            BackColor = Theme.BgWindow;
            Height = 122;
            Margin = new Padding(0, 0, 0, 10);
            Cursor = Cursors.Hand;
            TabStop = true;
            AccessibleRole = AccessibleRole.ListItem;
            AccessibleName = profile != null
                ? ((privacyMode && !string.IsNullOrWhiteSpace(profile.AccountEmail))
                    ? Theme.MaskEmail(profile.AccountEmail)
                    : profile.DisplayName)
                : "";
        }

        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.Handled = true;
                if (_isActive) { if (DetailsRequested != null) DetailsRequested(this, EventArgs.Empty); }
                else { if (SwitchRequested != null) SwitchRequested(this, EventArgs.Empty); }
            }
            else if (e.KeyCode == Keys.Apps)
            {
                e.Handled = true;
                if (MenuRequested != null) MenuRequested(this, PointToScreen(new Point(Width / 2, Height / 2)));
            }
            base.OnKeyDown(e);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            _hover = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hover = false;
            _hoverZone = 0;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int newZone = 0;
            if (!_primaryBtnRect.IsEmpty && _primaryBtnRect.Contains(e.Location)) newZone = 1;
            else if (_moreBtnRect.Contains(e.Location)) newZone = 2;
            else if (!_modelsPillRect.IsEmpty && _modelsPillRect.Contains(e.Location)) newZone = 3;
            else if (_refreshBtnRect.Contains(e.Location)) newZone = 4;

            if (newZone != _hoverZone)
            {
                _hoverZone = newZone;
                Invalidate();
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
            {
                if (MenuRequested != null) MenuRequested(this, PointToScreen(e.Location));
                return;
            }
            if (e.Button == MouseButtons.Left)
            {
                if (_refreshBtnRect.Contains(e.Location))
                {
                    if (!_isSyncing && _syncEnabled && SyncRequested != null) SyncRequested(this, EventArgs.Empty);
                    return;
                }
                if (!_primaryBtnRect.IsEmpty && _primaryBtnRect.Contains(e.Location))
                {
                    if (!_isActive && SwitchRequested != null) SwitchRequested(this, EventArgs.Empty);
                    return;
                }
                if (_moreBtnRect.Contains(e.Location))
                {
                    int mx = I18n.IsRtl ? _moreBtnRect.Left : _moreBtnRect.Right;
                    var pt = PointToScreen(new Point(mx, _moreBtnRect.Bottom + 4));
                    if (MenuRequested != null) MenuRequested(this, pt);
                    return;
                }
                if (!_modelsPillRect.IsEmpty && _modelsPillRect.Contains(e.Location))
                {
                    if (DetailsRequested != null) DetailsRequested(this, EventArgs.Empty);
                    return;
                }
            }
            base.OnMouseClick(e);
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left &&
                (_primaryBtnRect.IsEmpty || !_primaryBtnRect.Contains(e.Location)) &&
                (_modelsPillRect.IsEmpty || !_modelsPillRect.Contains(e.Location)) &&
                !_refreshBtnRect.Contains(e.Location) &&
                !_moreBtnRect.Contains(e.Location))
            {
                if (_isActive)
                {
                    if (DetailsRequested != null) DetailsRequested(this, EventArgs.Empty);
                }
                else
                {
                    if (SwitchRequested != null) SwitchRequested(this, EventArgs.Empty);
                }
            }
            base.OnMouseDoubleClick(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (_profile == null) return;
            bool rtl = I18n.IsRtl;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Color accent = Theme.ParseHex(_profile.ColorHex, Theme.AccentBlue);
            Color cardBg = _isActive
                ? (_hover ? Theme.BgCardActiveHover : Theme.BgCardActive)
                : (_hover ? Theme.BgCardHover : Theme.BgCard);
            Color borderColor = Focused
                ? Theme.AccentCyan
                : (_isActive
                    ? Theme.BorderActive
                    : (_hover ? Theme.BorderStrong : Theme.Border));

            var cardRect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath path = Theme.CreateRoundRect(cardRect, 12))
            {
                using (var bg = new SolidBrush(cardBg)) g.FillPath(bg, path);
                using (var pen = new Pen(borderColor, _isActive ? 1.5f : 1f))
                {
                    g.DrawPath(pen, path);
                }
            }

            // Sleek inset rounded accent bar (right in RTL, left in LTR)
            float stripeX = rtl ? (Width - 10) : 6;
            using (GraphicsPath barPath = Theme.CreateRoundRect(new RectangleF(stripeX, 14, 4, Height - 28), 2f))
            using (var stripe = new SolidBrush(accent))
            {
                g.FillPath(stripe, barPath);
            }

            // Avatar monogram
            int avatarSize = 44;
            int avatarX = rtl ? (Width - 24 - avatarSize) : 24;
            var avatarRect = new Rectangle(avatarX, 16, avatarSize, avatarSize);
            using (var ringBg = new SolidBrush(Color.FromArgb(46, accent.R, accent.G, accent.B)))
            {
                g.FillEllipse(ringBg, avatarRect);
            }
            using (var ringPen = new Pen(accent, 1.8f))
            {
                g.DrawEllipse(ringPen, avatarRect);
            }
            using (Font fAvatar = Theme.CreateMonoFont(13.5f, FontStyle.Bold))
            {
                TextRenderer.DrawText(g, GetAvatarInitial(_profile.DisplayName), fAvatar, avatarRect, Theme.TextPrimary,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            }

            // Action buttons (left in RTL, right in LTR): [⋯] [↻] [Switch (inactive only)]
            int primaryW = 112;
            if (rtl)
            {
                _moreBtnRect = new Rectangle(16, 20, 34, 34);
                _refreshBtnRect = new Rectangle(_moreBtnRect.Right + 8, 20, 34, 34);
                _primaryBtnRect = _isActive ? Rectangle.Empty : new Rectangle(_refreshBtnRect.Right + 8, 20, primaryW, 34);
            }
            else
            {
                _moreBtnRect = new Rectangle(Width - 16 - 34, 20, 34, 34);
                _refreshBtnRect = new Rectangle(_moreBtnRect.Left - 8 - 34, 20, 34, 34);
                _primaryBtnRect = _isActive ? Rectangle.Empty : new Rectangle(_refreshBtnRect.Left - 8 - primaryW, 20, primaryW, 34);
            }

            if (!_isActive)
            {
                DrawActionButton(
                    g,
                    _primaryBtnRect,
                    I18n.T("سوییچ و اجرا", "Switch"),
                    Theme.AccentBlue,
                    Theme.AccentBlueHover,
                    Theme.AccentBlue,
                    Color.White,
                    _hoverZone == 1
                );
            }

            DrawRefreshButton(g, _refreshBtnRect, _hoverZone == 4, _isSyncing, _syncEnabled);

            DrawActionButton(
                g,
                _moreBtnRect,
                "⋯",
                Theme.BgSurface,
                Theme.BgCardHover,
                Theme.Border,
                Theme.TextSecondary,
                _hoverZone == 2
            );

            // Title & meta area bounds
            int rightMostLeftAction = _primaryBtnRect.IsEmpty ? _refreshBtnRect.Right : _primaryBtnRect.Right;
            int leftMostRightAction = _primaryBtnRect.IsEmpty ? _refreshBtnRect.Left : _primaryBtnRect.Left;
            int textLeft = rtl ? (rightMostLeftAction + 12) : (avatarRect.Right + 14);
            int textRight = rtl ? (avatarX - 14) : (leftMostRightAction - 12);
            int textWidth = Math.Max(80, textRight - textLeft);

            bool hasEmail = !string.IsNullOrWhiteSpace(_profile.AccountEmail);
            string displayTitle = hasEmail
                ? (_privacyMode ? Theme.MaskEmail(_profile.AccountEmail) : _profile.AccountEmail)
                : _profile.Name;

            using (Font fTitle = hasEmail ? Theme.CreateMonoFont(11f, FontStyle.Bold) : Theme.CreateFont(10.5f, FontStyle.Bold))
            using (Font fBadge = Theme.CreateFont(7.8f, FontStyle.Bold))
            using (Font fSub = Theme.CreateFont(8.3f, FontStyle.Regular))
            {
                Size titleSize = TextRenderer.MeasureText(displayTitle, fTitle, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPrefix);
                int clampedTitleW = Math.Min(titleSize.Width + 4, textWidth);
                Rectangle titleRect = rtl
                    ? new Rectangle(textRight - clampedTitleW, 17, clampedTitleW, 24)
                    : new Rectangle(textLeft, 17, clampedTitleW, 24);

                TextFormatFlags titleFlags = (hasEmail || !rtl)
                    ? ((rtl ? TextFormatFlags.Right : TextFormatFlags.Left) | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix)
                    : (TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.RightToLeft | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

                TextRenderer.DrawText(g, displayTitle, fTitle, titleRect, Theme.TextPrimary, titleFlags);

                // Active / Pending badge next to title
                if (_isActive || !hasEmail)
                {
                    string badgeText = _isActive ? I18n.T("فعال", "Active") : I18n.T("در انتظار ورود", "Pending Sign-In");
                    Color bBg = _isActive ? Theme.AccentGreenBg : Theme.AccentAmberBg;
                    Color bFg = _isActive ? Theme.AccentGreen : Theme.AccentAmber;
                    Size bs = TextRenderer.MeasureText(badgeText, fBadge);
                    int bw = bs.Width + 14;
                    int bx = rtl ? (titleRect.Left - 8 - bw) : (titleRect.Right + 8);
                    bool fits = rtl ? (bx >= textLeft) : (bx + bw <= textRight);
                    if (fits)
                    {
                        var bRect = new Rectangle(bx, 19, bw, 20);
                        using (GraphicsPath bp = Theme.CreateRoundRect(new RectangleF(bx, 19, bw, 20), 10))
                        using (var bb = new SolidBrush(bBg))
                        {
                            g.FillPath(bb, bp);
                        }
                        TextRenderer.DrawText(g, badgeText, fBadge, bRect, bFg,
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | (rtl ? TextFormatFlags.RightToLeft : TextFormatFlags.Left) | TextFormatFlags.SingleLine);
                    }
                }

                // Meta line beneath title
                string notePart = !string.IsNullOrWhiteSpace(_profile.Description) ? _profile.Description + "  •  " : "";
                string typePart = _profile.IsDefaultSystemProfile
                    ? I18n.T("پروفایل اصلی", "Default profile")
                    : I18n.T("پروفایل مجزا", "Isolated profile");
                string lastPart = !string.IsNullOrWhiteSpace(_profile.LastUsedAt)
                    ? I18n.T("آخرین استفاده: ", "Last used: ") + Theme.FormatRelativePast(_profile.LastUsedAt)
                    : I18n.T("هنوز استفاده نشده", "Never used");
                string metaLine = notePart + typePart + "  •  " + lastPart;

                var metaRect = new Rectangle(textLeft, 41, textWidth, 20);
                TextRenderer.DrawText(g, metaLine, fSub, metaRect, Theme.TextMuted,
                    (rtl ? (TextFormatFlags.Right | TextFormatFlags.RightToLeft) : TextFormatFlags.Left) |
                    TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

                // Divider line above quota section
                int divLeft = rtl ? 16 : 24;
                int divRight = rtl ? (Width - 24) : (Width - 16);
                using (var divPen = new Pen(Theme.Divider))
                {
                    g.DrawLine(divPen, divLeft, 70, divRight, 70);
                }

                // Bottom section: Dual Quota Progress Bars + Models pill
                _modelsPillRect = Rectangle.Empty;
                QuotaBucket fiveHour = FindBucket(_profile.Quota, "5h");
                QuotaBucket weekly = FindBucket(_profile.Quota, "weekly");

                if (_profile.Quota == null || (fiveHour == null && weekly == null))
                {
                    string hint = hasEmail
                        ? I18n.T("سهمیه هنوز همگام‌سازی نشده — روی دکمهٔ به‌روزرسانی (↻) همین کارت بزنید.",
                                 "Quota not synced yet — click the refresh button (↻) on this card.")
                        : I18n.T("ابتدا روی این پروفایل سوییچ کنید و وارد اکانت گوگل خود در Antigravity شوید.",
                                 "Switch to this profile and sign in with your Google account in Antigravity.");
                    TextRenderer.DrawText(g, hint, fSub, new Rectangle(divLeft, 80, divRight - divLeft, 30),
                        Theme.TextMuted, (rtl ? (TextFormatFlags.Right | TextFormatFlags.RightToLeft) : TextFormatFlags.Left) |
                        TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                }
                else
                {
                    int modelCount = QuotaService.GetDistinctBaseModels(_profile.Quota.AvailableModels).Count;
                    int barsLeft = divLeft;
                    int barsRight = divRight;

                    if (modelCount > 0)
                    {
                        string pillText = I18n.ModelsCount(modelCount);
                        Size ps = TextRenderer.MeasureText(pillText, fBadge);
                        int pw = ps.Width + 18;
                        int px = rtl ? divLeft : (divRight - pw);
                        _modelsPillRect = new Rectangle(px, 84, pw, 26);

                        Color pillBg = _hoverZone == 3 ? Theme.BgCardHover : Theme.BgSurface;
                        Color pillBorder = _hoverZone == 3 ? Theme.AccentCyan : Theme.Border;
                        using (GraphicsPath pp = Theme.CreateRoundRect(new RectangleF(_modelsPillRect.X, _modelsPillRect.Y, _modelsPillRect.Width, _modelsPillRect.Height), 13))
                        {
                            using (var pb = new SolidBrush(pillBg)) g.FillPath(pb, pp);
                            using (var ppen = new Pen(pillBorder)) g.DrawPath(ppen, pp);
                        }
                        TextRenderer.DrawText(g, pillText, fBadge, _modelsPillRect, Theme.AccentCyan,
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | (rtl ? TextFormatFlags.RightToLeft : TextFormatFlags.Default));

                        if (rtl) barsLeft = _modelsPillRect.Right + 16;
                        else barsRight = _modelsPillRect.Left - 16;
                    }

                    int totalBarsW = Math.Max(180, barsRight - barsLeft);
                    int gap = 20;
                    bool hasBoth = (fiveHour != null && weekly != null);
                    int barW = hasBoth ? ((totalBarsW - gap) / 2) : totalBarsW;

                    if (fiveHour != null)
                    {
                        Rectangle r5 = (!hasBoth || !rtl)
                            ? new Rectangle(barsLeft, 78, barW, 38)
                            : new Rectangle(barsRight - barW, 78, barW, 38);
                        DrawQuotaBar(g, r5, I18n.T("سقف ۵ ساعته", "5h Limit"), fiveHour, rtl);
                    }
                    if (weekly != null)
                    {
                        Rectangle rw = (!hasBoth || rtl)
                            ? new Rectangle(barsLeft, 78, barW, 38)
                            : new Rectangle(barsRight - barW, 78, barW, 38);
                        DrawQuotaBar(g, rw, I18n.T("سقف هفتگی", "Weekly Limit"), weekly, rtl);
                    }
                }
            }
        }

        private void DrawQuotaBar(Graphics g, Rectangle bounds, string title, QuotaBucket bucket, bool rtl)
        {
            bool invalid = bucket == null || double.IsNaN(bucket.RemainingFraction) || double.IsInfinity(bucket.RemainingFraction) || bucket.RemainingFraction < 0;
            double frac = invalid ? 0 : Math.Max(0, Math.Min(1, bucket.RemainingFraction));
            int pct = invalid ? -1 : (int)Math.Round(frac * 100.0);
            Color fill = invalid ? Theme.TextMuted : Theme.QuotaColor(frac);
            string pctText = invalid ? "—" : (pct + "%");
            string resetText = bucket != null ? Theme.FormatCountdown(bucket.ResetTime) : "";
            string combinedTitle = string.IsNullOrEmpty(resetText) ? title : (title + " • " + resetText);

            using (Font fLabel = Theme.CreateFont(8.1f, FontStyle.Regular))
            using (Font fPct = Theme.CreateMonoFont(8.5f, FontStyle.Bold))
            {
                if (rtl)
                {
                    TextRenderer.DrawText(g, pctText, fPct, new Rectangle(bounds.X, bounds.Y, 46, 17),
                        fill, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                    TextRenderer.DrawText(g, combinedTitle, fLabel, new Rectangle(bounds.X + 48, bounds.Y, Math.Max(20, bounds.Width - 48), 17),
                        Theme.TextSecondary, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.RightToLeft | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                }
                else
                {
                    TextRenderer.DrawText(g, combinedTitle, fLabel, new Rectangle(bounds.X, bounds.Y, Math.Max(20, bounds.Width - 48), 17),
                        Theme.TextSecondary, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                    TextRenderer.DrawText(g, pctText, fPct, new Rectangle(bounds.Right - 46, bounds.Y, 46, 17),
                        fill, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                }
            }

            var trackRect = new RectangleF(bounds.X, bounds.Y + 23, bounds.Width, 7);
            using (GraphicsPath tp = Theme.CreateRoundRect(trackRect, 3.5f))
            using (var tb = new SolidBrush(Theme.BgTrack))
            {
                g.FillPath(tb, tp);
            }

            float fillW = (float)(bounds.Width * frac);
            if (fillW > 1f)
            {
                float drawW = Math.Max(7f, fillW);
                float fillX = rtl ? (bounds.Right - drawW) : bounds.X;
                var fillRect = new RectangleF(fillX, bounds.Y + 23, drawW, 7);
                using (GraphicsPath fp = Theme.CreateRoundRect(fillRect, 3.5f))
                using (var fb = new SolidBrush(fill))
                {
                    g.FillPath(fb, fp);
                }
            }
        }

        private static void DrawRefreshButton(Graphics g, Rectangle rect, bool isHovered, bool isSyncing, bool isEnabled)
        {
            var rf = new RectangleF(rect.X, rect.Y, rect.Width, rect.Height);
            bool hovered = isHovered && isEnabled && !isSyncing;
            Color fill = isSyncing ? Theme.VersionBadgeBg : (hovered ? Theme.BgCardHover : Theme.BgSurface);
            Color border = isSyncing ? Theme.AccentCyan : (hovered ? Theme.BorderStrong : Theme.Border);
            Color fg = isSyncing ? Theme.AccentCyan : (hovered ? Theme.TextPrimary : Theme.TextSecondary);
            if (!isSyncing && !isEnabled)
            {
                border = Theme.Border;
                fg = Theme.TextMuted;
            }

            using (GraphicsPath path = Theme.CreateRoundRect(rf, 8))
            {
                using (var b = new SolidBrush(fill)) g.FillPath(b, path);
                using (var p = new Pen(border, 1f)) g.DrawPath(p, path);
            }

            if (isSyncing)
            {
                using (Font f = Theme.CreateMonoFont(9.5f, FontStyle.Bold))
                {
                    TextRenderer.DrawText(g, "…", f, rect, fg,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
                }
                return;
            }

            // Crisp vector circular refresh arrow
            float cx = rect.X + rect.Width / 2f;
            float cy = rect.Y + rect.Height / 2f;
            float r = 6.2f;
            using (var pen = new Pen(fg, 1.65f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                g.DrawArc(pen, cx - r, cy - r, r * 2f, r * 2f, -45f, 285f);

                // Arrow head at top-right (-45 deg)
                double ang = -45.0 * Math.PI / 180.0;
                float ax = cx + (float)(Math.Cos(ang) * r);
                float ay = cy + (float)(Math.Sin(ang) * r);
                g.DrawLine(pen, ax, ay, ax - 4.2f, ay - 0.5f);
                g.DrawLine(pen, ax, ay, ax + 0.4f, ay - 4.2f);
            }
        }

        private static void DrawActionButton(Graphics g, Rectangle rect, string text, Color fill, Color hoverFill, Color border, Color textColor, bool isHovered)
        {
            var rf = new RectangleF(rect.X, rect.Y, rect.Width, rect.Height);
            using (GraphicsPath path = Theme.CreateRoundRect(rf, 8))
            {
                using (var b = new SolidBrush(isHovered ? hoverFill : fill)) g.FillPath(b, path);
                using (var p = new Pen(border, 1f)) g.DrawPath(p, path);
            }
            using (Font f = Theme.CreateFont(8.8f, FontStyle.Bold))
            {
                TextRenderer.DrawText(g, text, f, rect, textColor,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                    (I18n.IsRtl ? TextFormatFlags.RightToLeft : TextFormatFlags.Default) | TextFormatFlags.SingleLine);
            }
        }

        private static QuotaBucket FindBucket(QuotaSnapshot q, string window)
        {
            if (q == null || q.Groups == null) return null;
            foreach (QuotaGroup grp in q.Groups)
            {
                if (grp == null || grp.Buckets == null) continue;
                foreach (QuotaBucket b in grp.Buckets)
                {
                    if (b != null && string.Equals(b.Window, window, StringComparison.OrdinalIgnoreCase))
                        return b;
                }
            }
            return null;
        }

        private static string GetAvatarInitial(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return "?";
            string trimmed = text.Trim();
            if (trimmed.Length >= 2 && char.IsSurrogatePair(trimmed, 0))
            {
                return trimmed.Substring(0, 2);
            }
            char ch = trimmed[0];
            return char.IsLetterOrDigit(ch) ? char.ToUpperInvariant(ch).ToString() : "A";
        }
    }
}
