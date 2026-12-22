using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AntigravitySwitcher
{
    internal static class Theme
    {
        public static string CurrentMode = "dark";
        public static bool IsDark = true;

        // Mutable semantic palette switched live between Dark and Light modes
        public static Color BgWindow = Color.FromArgb(11, 15, 25);
        public static Color BgHeader = Color.FromArgb(15, 21, 35);
        public static Color BgCard = Color.FromArgb(20, 27, 43);
        public static Color BgCardHover = Color.FromArgb(26, 35, 56);
        public static Color BgCardActive = Color.FromArgb(21, 34, 58);
        public static Color BgCardActiveHover = Color.FromArgb(25, 40, 68);
        public static Color BgSurface = Color.FromArgb(28, 37, 56);
        public static Color BgTrack = Color.FromArgb(37, 48, 70);
        public static Color BgInput = Color.FromArgb(15, 21, 34);
        public static Color BgDock = Color.FromArgb(15, 21, 35);
        public static Color BgDisabled = Color.FromArgb(24, 30, 44);

        public static Color Border = Color.FromArgb(39, 51, 74);
        public static Color BorderStrong = Color.FromArgb(56, 72, 102);
        public static Color BorderActive = Color.FromArgb(59, 130, 246);
        public static Color Divider = Color.FromArgb(40, 255, 255, 255);

        public static Color TextPrimary = Color.FromArgb(248, 250, 252);
        public static Color TextSecondary = Color.FromArgb(156, 173, 196);
        public static Color TextMuted = Color.FromArgb(100, 116, 139);

        public static Color AccentBlue = Color.FromArgb(59, 130, 246);
        public static Color AccentBlueHover = Color.FromArgb(37, 99, 235);
        public static Color AccentGreen = Color.FromArgb(16, 185, 129);
        public static Color AccentGreenHover = Color.FromArgb(5, 150, 105);
        public static Color AccentGreenBg = Color.FromArgb(16, 48, 42);
        public static Color PrimaryGreenFill = Color.FromArgb(4, 120, 87);
        public static Color PrimaryGreenHover = Color.FromArgb(6, 95, 70);
        public static Color AccentCyan = Color.FromArgb(34, 211, 238);
        public static Color AccentAmber = Color.FromArgb(245, 158, 11);
        public static Color AccentAmberBg = Color.FromArgb(54, 38, 14);
        public static Color AccentRed = Color.FromArgb(239, 68, 68);
        public static Color AccentRedBg = Color.FromArgb(59, 21, 27);
        public static Color AccentIndigo = Color.FromArgb(99, 102, 241);
        public static Color VersionBadgeBg = Color.FromArgb(20, 42, 58);
        public static Color VersionBadgeBorder = Color.FromArgb(75, 34, 211, 238);
        public static Color StatusRunningBorder = Color.FromArgb(45, 16, 185, 129);
        public static Color PrivacyActiveHover = Color.FromArgb(72, 50, 18);

        public static readonly string[] PaletteHexes = new string[]
        {
            "#3B82F6", "#10B981", "#8B5CF6", "#F97316", "#06B6D4", "#EF4444", "#64748B"
        };

        public static string NormalizeMode(string mode)
        {
            if (string.IsNullOrWhiteSpace(mode)) return "dark";
            string m = mode.Trim().ToLowerInvariant();
            if (m == "light" || m == "system" || m == "dark") return m;
            return "dark";
        }

        public static bool DetectSystemIsDark()
        {
            try
            {
                using (Microsoft.Win32.RegistryKey key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    if (key != null)
                    {
                        object val = key.GetValue("AppsUseLightTheme");
                        if (val != null)
                        {
                            return Convert.ToInt32(val) == 0;
                        }
                    }
                }
            }
            catch
            {
            }
            return true;
        }

        public static void ApplyMode(string mode)
        {
            CurrentMode = NormalizeMode(mode);
            IsDark = (CurrentMode == "system") ? DetectSystemIsDark() : (CurrentMode == "dark");

            if (IsDark)
            {
                BgWindow = Color.FromArgb(11, 15, 25);
                BgHeader = Color.FromArgb(15, 21, 35);
                BgCard = Color.FromArgb(20, 27, 43);
                BgCardHover = Color.FromArgb(26, 35, 56);
                BgCardActive = Color.FromArgb(21, 34, 58);
                BgCardActiveHover = Color.FromArgb(25, 40, 68);
                BgSurface = Color.FromArgb(28, 37, 56);
                BgTrack = Color.FromArgb(37, 48, 70);
                BgInput = Color.FromArgb(15, 21, 34);
                BgDock = Color.FromArgb(15, 21, 35);
                BgDisabled = Color.FromArgb(24, 30, 44);

                Border = Color.FromArgb(39, 51, 74);
                BorderStrong = Color.FromArgb(56, 72, 102);
                BorderActive = Color.FromArgb(59, 130, 246);
                Divider = Color.FromArgb(40, 255, 255, 255);

                TextPrimary = Color.FromArgb(248, 250, 252);
                TextSecondary = Color.FromArgb(156, 173, 196);
                TextMuted = Color.FromArgb(100, 116, 139);

                AccentBlue = Color.FromArgb(59, 130, 246);
                AccentBlueHover = Color.FromArgb(37, 99, 235);
                AccentGreen = Color.FromArgb(16, 185, 129);
                AccentGreenHover = Color.FromArgb(5, 150, 105);
                AccentGreenBg = Color.FromArgb(16, 48, 42);
                PrimaryGreenFill = Color.FromArgb(4, 120, 87);
                PrimaryGreenHover = Color.FromArgb(6, 95, 70);
                AccentCyan = Color.FromArgb(34, 211, 238);
                AccentAmber = Color.FromArgb(245, 158, 11);
                AccentAmberBg = Color.FromArgb(54, 38, 14);
                AccentRed = Color.FromArgb(239, 68, 68);
                AccentRedBg = Color.FromArgb(59, 21, 27);
                AccentIndigo = Color.FromArgb(99, 102, 241);
                VersionBadgeBg = Color.FromArgb(20, 42, 58);
                VersionBadgeBorder = Color.FromArgb(75, 34, 211, 238);
                StatusRunningBorder = Color.FromArgb(45, 16, 185, 129);
                PrivacyActiveHover = Color.FromArgb(72, 50, 18);
            }
            else
            {
                BgWindow = Color.FromArgb(241, 245, 249);
                BgHeader = Color.FromArgb(255, 255, 255);
                BgCard = Color.FromArgb(255, 255, 255);
                BgCardHover = Color.FromArgb(248, 250, 252);
                BgCardActive = Color.FromArgb(239, 246, 255);
                BgCardActiveHover = Color.FromArgb(224, 238, 255);
                BgSurface = Color.FromArgb(241, 245, 249);
                BgTrack = Color.FromArgb(226, 232, 240);
                BgInput = Color.FromArgb(255, 255, 255);
                BgDock = Color.FromArgb(255, 255, 255);
                BgDisabled = Color.FromArgb(226, 232, 240);

                Border = Color.FromArgb(218, 226, 236);
                BorderStrong = Color.FromArgb(190, 203, 220);
                BorderActive = Color.FromArgb(37, 99, 235);
                Divider = Color.FromArgb(226, 232, 240);

                TextPrimary = Color.FromArgb(15, 23, 42);
                TextSecondary = Color.FromArgb(71, 85, 105);
                TextMuted = Color.FromArgb(100, 116, 139);

                AccentBlue = Color.FromArgb(37, 99, 235);
                AccentBlueHover = Color.FromArgb(29, 78, 216);
                AccentGreen = Color.FromArgb(5, 150, 105);
                AccentGreenHover = Color.FromArgb(4, 120, 87);
                AccentGreenBg = Color.FromArgb(220, 252, 231);
                PrimaryGreenFill = Color.FromArgb(4, 120, 87);
                PrimaryGreenHover = Color.FromArgb(6, 95, 70);
                AccentCyan = Color.FromArgb(8, 145, 178);
                AccentAmber = Color.FromArgb(217, 119, 6);
                AccentAmberBg = Color.FromArgb(254, 243, 199);
                AccentRed = Color.FromArgb(220, 38, 38);
                AccentRedBg = Color.FromArgb(254, 226, 226);
                AccentIndigo = Color.FromArgb(79, 70, 229);
                VersionBadgeBg = Color.FromArgb(236, 254, 255);
                VersionBadgeBorder = Color.FromArgb(100, 8, 145, 178);
                StatusRunningBorder = Color.FromArgb(90, 5, 150, 105);
                PrivacyActiveHover = Color.FromArgb(253, 230, 138);
            }
        }

        private static readonly object FontsLock = new object();
        private static readonly Dictionary<string, Font> FontCache = new Dictionary<string, Font>(StringComparer.OrdinalIgnoreCase);
        private static bool _fontsInitialized;
        private static string _uiFontFamily = "Segoe UI";
        private static readonly PrivateFontCollection _pfc = new PrivateFontCollection();
        private static readonly List<IntPtr> _fontHandles = new List<IntPtr>();

        [DllImport("gdi32.dll")]
        private static extern IntPtr AddFontMemResourceEx(IntPtr pbFont, uint cbFont, IntPtr pdv, [In] ref uint pcFonts);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        public static string UiFontFamily
        {
            get
            {
                EnsureFontsLoaded();
                return _uiFontFamily;
            }
        }

        /// <summary>
        /// Returns a cached process-lifetime Font for control/menu assignments (NEVER dispose it).
        /// Use CreateFont when the caller owns and disposes the Font via using(...).
        /// </summary>
        public static Font GetCachedFont(float size, FontStyle style)
        {
            EnsureFontsLoaded();
            string key = _uiFontFamily + "|" + size.ToString("0.###", CultureInfo.InvariantCulture) + "|" + ((int)style);
            lock (FontsLock)
            {
                Font cached;
                if (FontCache.TryGetValue(key, out cached)) return cached;
                Font created = CreateFont(size, style);
                FontCache[key] = created;
                return created;
            }
        }

        /// <summary>
        /// Returns a cached process-lifetime mono/Latin UI Font for control/menu assignments (NEVER dispose it).
        /// Use CreateMonoFont when the caller owns and disposes the Font via using(...).
        /// </summary>
        public static Font GetCachedMonoFont(float size, FontStyle style)
        {
            string key = "MONO|" + size.ToString("0.###", CultureInfo.InvariantCulture) + "|" + ((int)style);
            lock (FontsLock)
            {
                Font cached;
                if (FontCache.TryGetValue(key, out cached)) return cached;
                Font created = CreateMonoFont(size, style);
                FontCache[key] = created;
                return created;
            }
        }

        public static Font CreateFont(float size, FontStyle style)
        {
            EnsureFontsLoaded();
            try
            {
                return new Font(_uiFontFamily, size, style, GraphicsUnit.Point);
            }
            catch
            {
                return new Font("Segoe UI", size, style, GraphicsUnit.Point);
            }
        }

        public static Font CreateMonoFont(float size, FontStyle style)
        {
            try
            {
                return new Font("Segoe UI", size, style, GraphicsUnit.Point);
            }
            catch
            {
                return CreateFont(size, style);
            }
        }

        public static void EnsureFontsLoaded()
        {
            lock (FontsLock)
            {
                if (_fontsInitialized) return;
                _fontsInitialized = true;

                try
                {
                    // 1. Try loading embedded Vazirmatn TTF resources into process memory (both GDI and GDI+)
                    string[] resourceNames = new string[]
                    {
                        "Vazirmatn-Regular.ttf",
                        "Vazirmatn-Medium.ttf",
                        "Vazirmatn-SemiBold.ttf",
                        "Vazirmatn-Bold.ttf"
                    };

                    Assembly asm = Assembly.GetExecutingAssembly();
                    bool loadedAny = false;
                    foreach (string res in resourceNames)
                    {
                        using (Stream stream = asm.GetManifestResourceStream(res))
                        {
                            if (stream == null) continue;
                            byte[] data = new byte[stream.Length];
                            int read = 0;
                            while (read < data.Length)
                            {
                                int n = stream.Read(data, read, data.Length - read);
                                if (n <= 0) break;
                                read += n;
                            }
                            if (data.Length == 0) continue;

                            IntPtr mem = Marshal.AllocCoTaskMem(data.Length);
                            try
                            {
                                Marshal.Copy(data, 0, mem, data.Length);
                                uint dummy = 0;
                                IntPtr handle = AddFontMemResourceEx(mem, (uint)data.Length, IntPtr.Zero, ref dummy);
                                if (handle != IntPtr.Zero)
                                {
                                    _fontHandles.Add(handle);
                                }
                                _pfc.AddMemoryFont(mem, data.Length);
                                loadedAny = true;
                                // Intentionally keep mem allocated for lifetime of process for GDI+ PrivateFontCollection
                            }
                            catch
                            {
                                Marshal.FreeCoTaskMem(mem);
                            }
                        }
                    }

                    if (loadedAny && _pfc.Families.Length > 0)
                    {
                        _uiFontFamily = _pfc.Families[0].Name;
                        return;
                    }
                }
                catch
                {
                }

                // 2. Fallback to system-installed Vazirmatn (or Segoe UI)
                try
                {
                    using (var installed = new InstalledFontCollection())
                    {
                        foreach (FontFamily fam in installed.Families)
                        {
                            if (string.Equals(fam.Name, "Vazirmatn", StringComparison.OrdinalIgnoreCase) ||
                                fam.Name.StartsWith("Vazir", StringComparison.OrdinalIgnoreCase))
                            {
                                _uiFontFamily = fam.Name;
                                return;
                            }
                        }
                    }
                }
                catch
                {
                }

                _uiFontFamily = "Segoe UI";
            }
        }

        public static void ApplyDarkTitleBar(Form form)
        {
            if (form == null || !form.IsHandleCreated) return;
            try
            {
                int useDark = IsDark ? 1 : 0;
                // Windows 11 / Windows 10 20H1+ (attr 20)
                int hr = DwmSetWindowAttribute(form.Handle, 20, ref useDark, Marshal.SizeOf(typeof(int)));
                if (hr != 0)
                {
                    // Older Windows 10 1809/1903/1909 (attr 19)
                    DwmSetWindowAttribute(form.Handle, 19, ref useDark, Marshal.SizeOf(typeof(int)));
                }
            }
            catch
            {
            }
        }

        public static void EnableDoubleBuffering(Control control)
        {
            if (control == null) return;
            try
            {
                PropertyInfo pi = typeof(Control).GetProperty("DoubleBuffered", BindingFlags.Instance | BindingFlags.NonPublic);
                if (pi != null) pi.SetValue(control, true, null);
            }
            catch
            {
            }
        }

        public static GraphicsPath CreateRoundRect(RectangleF bounds, float radius)
        {
            var path = new GraphicsPath();
            float d = radius * 2f;
            if (d > bounds.Width) d = bounds.Width;
            if (d > bounds.Height) d = bounds.Height;
            if (d <= 0f)
            {
                path.AddRectangle(bounds);
                return path;
            }

            path.AddArc(bounds.Left, bounds.Top, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Top, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.Left, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static Color ParseHex(string hex, Color fallback)
        {
            if (string.IsNullOrWhiteSpace(hex)) return fallback;
            try
            {
                return ColorTranslator.FromHtml(hex.Trim());
            }
            catch
            {
                return fallback;
            }
        }

        public static Color QuotaColor(double fraction)
        {
            if (fraction <= 0.15) return AccentRed;
            if (fraction <= 0.40) return AccentAmber;
            return AccentGreen;
        }

        public static string MaskEmail(string email)
        {
            if (string.IsNullOrWhiteSpace(email)) return "";
            string trimmed = email.Trim();
            int at = trimmed.IndexOf('@');
            if (at <= 0)
            {
                if (trimmed.Length <= 2) return "••";
                int cut = (trimmed.Length >= 2 && char.IsSurrogatePair(trimmed, 0)) ? 2 : (char.IsHighSurrogate(trimmed[1]) ? 1 : 2);
                return trimmed.Substring(0, cut) + "••••";
            }
            string local = trimmed.Substring(0, at);
            string domain = trimmed.Substring(at);
            int pLen = local.Length <= 2 ? 1 : 2;
            if (local.Length > pLen && char.IsHighSurrogate(local[pLen - 1])) pLen = (pLen == 1) ? 2 : 1;
            string prefix = local.Substring(0, Math.Min(pLen, local.Length));
            return prefix + "••••" + domain;
        }

        public static string FormatCountdown(string isoUtc)
        {
            if (string.IsNullOrWhiteSpace(isoUtc)) return "";
            DateTime resetUtc;
            if (!DateTime.TryParse(isoUtc, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out resetUtc))
                return "";

            TimeSpan diff = resetUtc - DateTime.UtcNow;
            if (diff.TotalSeconds <= 0) return I18n.T("آمادهٔ ریست", "Resetting soon");
            if (diff.TotalDays >= 1)
            {
                int days = (int)Math.Floor(diff.TotalDays);
                int hours = diff.Hours;
                if (I18n.IsEnglish)
                    return hours > 0 ? ("Resets in " + days + "d " + hours + "h") : ("Resets in " + days + "d");
                return hours > 0 ? ("ریست تا " + days + " روز و " + hours + " ساعت") : ("ریست تا " + days + " روز");
            }
            if (diff.TotalHours >= 1)
            {
                int hours = (int)Math.Floor(diff.TotalHours);
                int mins = diff.Minutes;
                if (I18n.IsEnglish)
                    return mins > 0 ? ("Resets in " + hours + "h " + mins + "m") : ("Resets in " + hours + "h");
                return mins > 0 ? ("ریست تا " + hours + " ساعت و " + mins + " دقیقه") : ("ریست تا " + hours + " ساعت");
            }
            int m = Math.Max(1, Math.Min(59, (int)Math.Ceiling(diff.TotalMinutes)));
            return I18n.IsEnglish ? ("Resets in " + m + "m") : ("ریست تا " + m + " دقیقه");
        }

        public static string FormatRelativePast(string isoUtc)
        {
            if (string.IsNullOrWhiteSpace(isoUtc)) return I18n.T("استفاده‌نشده", "Never");
            DateTime dtUtc;
            if (!DateTime.TryParse(isoUtc, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out dtUtc))
                return "";

            DateTime nowUtc = DateTime.UtcNow;
            DateTime nowLocalDate = nowUtc.ToLocalTime().Date;
            DateTime local = dtUtc.ToLocalTime();
            TimeSpan diff = nowUtc - dtUtc;
            if (diff.TotalSeconds < -60) return local.ToString("yyyy/MM/dd HH:mm", CultureInfo.InvariantCulture);
            if (diff.TotalMinutes < 1) return I18n.T("همین الان", "Just now");
            if (diff.TotalMinutes < 60)
            {
                int mins = (int)diff.TotalMinutes;
                return I18n.IsEnglish ? (mins + "m ago") : (mins + " دقیقه پیش");
            }
            if (diff.TotalHours < 24 && local.Date == nowLocalDate)
                return I18n.T("امروز ", "Today ") + local.ToString("HH:mm", CultureInfo.InvariantCulture);
            if ((nowLocalDate - local.Date).TotalDays == 1)
                return I18n.T("دیروز ", "Yesterday ") + local.ToString("HH:mm", CultureInfo.InvariantCulture);
            return local.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture);
        }

        public static Bitmap CreateAppEmblem(int size)
        {
            try
            {
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app-icon-preview.png"))
                {
                    if (s != null)
                    {
                        using (var raw = Image.FromStream(s))
                        {
                            var scaled = new Bitmap(size, size);
                            using (Graphics g = Graphics.FromImage(scaled))
                            {
                                g.SmoothingMode = SmoothingMode.AntiAlias;
                                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                                g.Clear(Color.Transparent);
                                g.DrawImage(raw, new Rectangle(0, 0, size, size));
                            }
                            return scaled;
                        }
                    }
                }
            }
            catch
            {
            }

            var bmp = new Bitmap(size, size);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                var rect = new RectangleF(1, 1, size - 2, size - 2);
                using (GraphicsPath path = CreateRoundRect(rect, size * 0.24f))
                using (var brush = new LinearGradientBrush(rect, Color.FromArgb(16, 185, 129), Color.FromArgb(29, 78, 216), 45f))
                {
                    g.FillPath(brush, path);
                }
            }
            return bmp;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        public static Icon LoadAppIcon()
        {
            try
            {
                Icon exeIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (exeIcon != null) return exeIcon;
            }
            catch
            {
            }
            try
            {
                using (Bitmap emblem = CreateAppEmblem(64))
                {
                    IntPtr hIcon = emblem.GetHicon();
                    try
                    {
                        using (Icon temp = Icon.FromHandle(hIcon))
                        {
                            return (Icon)temp.Clone();
                        }
                    }
                    finally
                    {
                        DestroyIcon(hIcon);
                    }
                }
            }
            catch
            {
                return (Icon)SystemIcons.Application.Clone();
            }
        }

        public static ContextMenuStrip CreateDarkMenu()
        {
            var menu = new ContextMenuStrip
            {
                RightToLeft = I18n.IsRtl ? RightToLeft.Yes : RightToLeft.No,
                ShowImageMargin = true,
                ImageScalingSize = new Size(16, 16),
                Font = GetCachedFont(9f, FontStyle.Regular),
                BackColor = BgCard,
                ForeColor = TextPrimary,
                Renderer = new ToolStripProfessionalRenderer(new DarkMenuColorTable())
            };
            return menu;
        }

        public static Bitmap CreateVectorIconBitmap(SelectIcon icon, Color color, int size)
        {
            var bmp = new Bitmap(size, size);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                DrawSelectIcon(g, icon, new RectangleF(1, 1, size - 2, size - 2), color);
            }
            return bmp;
        }

        public static void DrawSelectIcon(Graphics g, SelectIcon icon, RectangleF bounds, Color color)
        {
            if (icon == SelectIcon.FlagIR || icon == SelectIcon.FlagGB)
            {
                DrawCountryFlag(g, icon, bounds);
                return;
            }

            float cx = bounds.X + bounds.Width / 2f;
            float cy = bounds.Y + bounds.Height / 2f;
            float r = Math.Min(bounds.Width, bounds.Height) * 0.36f;

            if (icon == SelectIcon.Moon)
            {
                using (var gp = new GraphicsPath())
                {
                    float d = r * 2.0f;
                    gp.AddEllipse(cx - r, cy - r, d, d);
                    using (var clipRegion = new Region(gp))
                    using (var cut = new GraphicsPath())
                    {
                        cut.AddEllipse(cx - r * 0.15f, cy - r * 1.1f, d * 0.85f, d * 0.85f);
                        clipRegion.Exclude(cut);
                        using (var b = new SolidBrush(color))
                        {
                            g.FillRegion(b, clipRegion);
                        }
                    }
                }
                return;
            }

            using (var pen = new Pen(color, 1.55f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;

                if (icon == SelectIcon.Sun)
                {
                    float cr = r * 0.56f;
                    g.DrawEllipse(pen, cx - cr, cy - cr, cr * 2f, cr * 2f);
                    for (int i = 0; i < 8; i++)
                    {
                        double ang = i * (Math.PI / 4.0);
                        float x1 = cx + (float)(Math.Cos(ang) * (r * 0.82f));
                        float y1 = cy + (float)(Math.Sin(ang) * (r * 0.82f));
                        float x2 = cx + (float)(Math.Cos(ang) * (r * 1.15f));
                        float y2 = cy + (float)(Math.Sin(ang) * (r * 1.15f));
                        g.DrawLine(pen, x1, y1, x2, y2);
                    }
                }
                else if (icon == SelectIcon.Monitor)
                {
                    var scr = new RectangleF(cx - r * 1.1f, cy - r * 0.85f, r * 2.2f, r * 1.45f);
                    using (GraphicsPath sp = CreateRoundRect(scr, 2f))
                    {
                        g.DrawPath(pen, sp);
                    }
                    g.DrawLine(pen, cx, scr.Bottom, cx, cy + r * 0.95f);
                    g.DrawLine(pen, cx - r * 0.55f, cy + r * 0.95f, cx + r * 0.55f, cy + r * 0.95f);
                }
                else if (icon == SelectIcon.Globe)
                {
                    g.DrawEllipse(pen, cx - r, cy - r, r * 2f, r * 2f);
                    g.DrawEllipse(pen, cx - r * 0.45f, cy - r, r * 0.9f, r * 2f);
                    g.DrawLine(pen, cx - r, cy, cx + r, cy);
                }
            }
        }

        private static void DrawCountryFlag(Graphics g, SelectIcon icon, RectangleF bounds)
        {
            // Keep clean 3:2 flag aspect ratio centered inside bounds
            float fw = bounds.Width;
            float fh = fw * (2f / 3f);
            if (fh > bounds.Height)
            {
                fh = bounds.Height;
                fw = fh * 1.5f;
            }
            float fx = bounds.X + (bounds.Width - fw) / 2f;
            float fy = bounds.Y + (bounds.Height - fh) / 2f;
            var rect = new RectangleF(fx, fy, fw, fh);

            using (GraphicsPath clip = CreateRoundRect(rect, 2f))
            {
                GraphicsState state = g.Save();
                g.SetClip(clip);

                if (icon == SelectIcon.FlagIR)
                {
                    float stripeH = fh / 3f;
                    using (var gBrush = new SolidBrush(Color.FromArgb(35, 159, 64)))
                    using (var wBrush = new SolidBrush(Color.White))
                    using (var rBrush = new SolidBrush(Color.FromArgb(218, 0, 0)))
                    {
                        g.FillRectangle(gBrush, fx, fy, fw, stripeH + 0.5f);
                        g.FillRectangle(wBrush, fx, fy + stripeH, fw, stripeH + 0.5f);
                        g.FillRectangle(rBrush, fx, fy + stripeH * 2f, fw, stripeH + 0.5f);

                        // Subtle centered red emblem mark
                        float cx = fx + fw / 2f;
                        float cy = fy + fh / 2f;
                        float er = Math.Max(1.4f, stripeH * 0.42f);
                        g.FillEllipse(rBrush, cx - er * 0.72f, cy - er * 0.72f, er * 1.44f, er * 1.44f);
                        using (var cut = new SolidBrush(Color.White))
                        {
                            g.FillEllipse(cut, cx - er * 0.36f, cy - er * 0.62f, er * 0.72f, er * 0.92f);
                        }
                        g.FillRectangle(rBrush, cx - 0.55f, cy - er * 0.85f, 1.1f, er * 1.7f);
                    }
                }
                else // SelectIcon.FlagGB (Union Jack)
                {
                    using (var blue = new SolidBrush(Color.FromArgb(1, 33, 105)))
                    using (var whitePen = new Pen(Color.White, Math.Max(2.2f, fh * 0.22f)))
                    using (var redDiagPen = new Pen(Color.FromArgb(200, 16, 46), Math.Max(1.1f, fh * 0.11f)))
                    using (var whiteCross = new Pen(Color.White, Math.Max(3.2f, fh * 0.30f)))
                    using (var redCross = new Pen(Color.FromArgb(200, 16, 46), Math.Max(1.8f, fh * 0.17f)))
                    {
                        g.FillRectangle(blue, rect);

                        // Diagonals
                        g.DrawLine(whitePen, fx, fy, fx + fw, fy + fh);
                        g.DrawLine(whitePen, fx + fw, fy, fx, fy + fh);
                        g.DrawLine(redDiagPen, fx, fy, fx + fw, fy + fh);
                        g.DrawLine(redDiagPen, fx + fw, fy, fx, fy + fh);

                        // Central cross
                        float midX = fx + fw / 2f;
                        float midY = fy + fh / 2f;
                        g.DrawLine(whiteCross, midX, fy, midX, fy + fh);
                        g.DrawLine(whiteCross, fx, midY, fx + fw, midY);
                        g.DrawLine(redCross, midX, fy, midX, fy + fh);
                        g.DrawLine(redCross, fx, midY, fx + fw, midY);
                    }
                }

                g.Restore(state);
                using (var border = new Pen(Theme.IsDark ? Color.FromArgb(90, 255, 255, 255) : Color.FromArgb(70, 15, 23, 42), 0.9f))
                {
                    g.DrawPath(border, clip);
                }
            }
        }
    }

    internal enum SelectIcon
    {
        None,
        Moon,
        Sun,
        Monitor,
        Globe,
        FlagIR,
        FlagGB
    }

    internal sealed class NoHScrollPanel : Panel
    {
        private const int SB_HORZ = 0;

        [DllImport("user32.dll")]
        private static extern bool ShowScrollBar(IntPtr hWnd, int wBar, bool bShow);

        public NoHScrollPanel()
        {
            AutoScroll = true;
            Theme.EnableDoubleBuffering(this);
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            // WM_NCCALCSIZE (0x83), WM_SIZE (0x05), WM_PAINT (0x0F), WM_VSCROLL (0x115)
            if (IsHandleCreated && (m.Msg == 0x83 || m.Msg == 0x05 || m.Msg == 0x0F || m.Msg == 0x115 || m.Msg == 0x20A))
            {
                if (HorizontalScroll.Visible)
                {
                    ShowScrollBar(Handle, SB_HORZ, false);
                }
            }
        }

        protected override void OnLayout(LayoutEventArgs levent)
        {
            base.OnLayout(levent);
            if (IsHandleCreated)
            {
                ShowScrollBar(Handle, SB_HORZ, false);
            }
        }
    }

    internal sealed class ModernSelectBox : Control
    {
        private bool _hover;
        private SelectIcon _icon = SelectIcon.None;
        private Color _iconColor = Theme.AccentCyan;

        public SelectIcon IconKind { get { return _icon; } set { _icon = value; Invalidate(); } }
        public Color IconColor { get { return _iconColor; } set { _iconColor = value; Invalidate(); } }

        public ModernSelectBox()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor |
                     ControlStyles.Selectable, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            TabStop = true;
            AccessibleRole = AccessibleRole.ComboBox;
            Font = Theme.GetCachedFont(8.4f, FontStyle.Bold);
            Size = new Size(106, 32);
        }

        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter || e.KeyCode == Keys.Down)
            {
                e.Handled = true;
                OnClick(EventArgs.Empty);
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
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Color bg = _hover ? Theme.BgCardHover : Theme.BgSurface;
            Color border = Focused ? Theme.AccentBlue : (_hover ? Theme.BorderStrong : Theme.Border);

            var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath path = Theme.CreateRoundRect(rect, 9))
            {
                using (var b = new SolidBrush(bg)) g.FillPath(b, path);
                using (var p = new Pen(border, Focused ? 1.5f : 1f)) g.DrawPath(p, path);
            }

            // Trailing chevron on the right side
            float chevX = Width - 16f;
            float chevY = Height / 2f - 1.5f;
            using (var pen = new Pen(Theme.TextMuted, 1.5f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                g.DrawLine(pen, chevX - 3.5f, chevY - 1.5f, chevX, chevY + 2f);
                g.DrawLine(pen, chevX, chevY + 2f, chevX + 3.5f, chevY - 1.5f);
            }

            // Leading icon on the left side
            int textLeft = 10;
            if (_icon != SelectIcon.None)
            {
                bool isFlag = (_icon == SelectIcon.FlagIR || _icon == SelectIcon.FlagGB);
                float iw = isFlag ? 19f : 16f;
                float ih = isFlag ? 13f : 16f;
                Theme.DrawSelectIcon(g, _icon, new RectangleF(9, (Height - ih) / 2f, iw, ih), _iconColor);
                textLeft = isFlag ? 31 : 29;
            }

            var textRect = new Rectangle(textLeft, 0, Width - textLeft - 22, Height);
            TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                                    TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
            if (I18n.IsRtl) flags |= TextFormatFlags.RightToLeft;

            TextRenderer.DrawText(g, Text, Font, textRect, Theme.TextPrimary, flags | TextFormatFlags.NoPrefix);
        }
    }

    internal sealed class DarkMenuColorTable : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground { get { return Theme.BgCard; } }
        public override Color MenuBorder { get { return Theme.BorderStrong; } }
        public override Color MenuItemBorder { get { return Theme.BgCardHover; } }
        public override Color MenuItemSelected { get { return Theme.BgCardHover; } }
        public override Color MenuItemSelectedGradientBegin { get { return Theme.BgCardHover; } }
        public override Color MenuItemSelectedGradientEnd { get { return Theme.BgCardHover; } }
        public override Color SeparatorDark { get { return Theme.Border; } }
        public override Color SeparatorLight { get { return Theme.Border; } }
        public override Color ImageMarginGradientBegin { get { return Theme.BgCard; } }
        public override Color ImageMarginGradientMiddle { get { return Theme.BgCard; } }
        public override Color ImageMarginGradientEnd { get { return Theme.BgCard; } }
    }

    internal sealed class ModernButton : Control, IButtonControl
    {
        private bool _hover;
        private bool _press;
        private bool _isDefault;
        private DialogResult _dialogResult = DialogResult.None;
        private Color _back = Theme.BgSurface;
        private Color _backHover = Theme.BgCardHover;
        private Color _fore = Theme.TextPrimary;
        private Color _borderColor = Theme.Border;
        private int _radius = 8;
        private bool _isRtl = true;

        public DialogResult DialogResult { get { return _dialogResult; } set { _dialogResult = value; } }
        public void NotifyDefault(bool value) { _isDefault = value; Invalidate(); }
        public void PerformClick() { if (Enabled && CanSelect) OnClick(EventArgs.Empty); }

        public Color FillColor { get { return _back; } set { _back = value; Invalidate(); } }
        public Color HoverFillColor { get { return _backHover; } set { _backHover = value; Invalidate(); } }
        public Color TextColor { get { return _fore; } set { _fore = value; Invalidate(); } }
        public Color BorderColor { get { return _borderColor; } set { _borderColor = value; Invalidate(); } }
        public int CornerRadius { get { return _radius; } set { _radius = value; Invalidate(); } }
        public bool RtlText { get { return _isRtl; } set { _isRtl = value; Invalidate(); } }

        public ModernButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor | ControlStyles.Selectable, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            TabStop = true;
            AccessibleRole = AccessibleRole.PushButton;
            Font = Theme.GetCachedFont(9f, FontStyle.Bold);
            Size = new Size(120, 34);
        }

        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
            {
                e.Handled = true;
                PerformClick();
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
            _press = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                _press = true;
                Invalidate();
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            _press = false;
            Invalidate();
            base.OnMouseUp(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Color fill = !Enabled
                ? Theme.BgDisabled
                : (_press ? _backHover : (_hover ? _backHover : _back));
            Color text = Enabled ? _fore : Theme.TextMuted;
            Color border = !Enabled ? Theme.Border : (_hover ? (Theme.IsDark ? ControlPaint.Light(_borderColor, 0.12f) : ControlPaint.Dark(_borderColor, 0.08f)) : _borderColor);

            using (GraphicsPath path = Theme.CreateRoundRect(rect, _radius))
            {
                using (var brush = new SolidBrush(fill))
                {
                    g.FillPath(brush, path);
                }
                if (border.A > 0 || (Enabled && (Focused || _isDefault)))
                {
                    Color drawBorder = (Enabled && Focused) ? Theme.AccentCyan : border;
                    using (var pen = new Pen(drawBorder, (Enabled && (Focused || _isDefault)) ? 1.6f : 1f))
                    {
                        g.DrawPath(pen, path);
                    }
                }
            }

            TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                                    TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
            if (_isRtl) flags |= TextFormatFlags.RightToLeft;

            TextRenderer.DrawText(g, Text, Font, ClientRectangle, text, flags | TextFormatFlags.NoPrefix);
        }
    }

    internal sealed class ModernToggle : Control
    {
        private sealed class ToggleAccessibleObject : ControlAccessibleObject
        {
            private readonly ModernToggle _owner;
            public ToggleAccessibleObject(ModernToggle owner) : base(owner) { _owner = owner; }
            public override AccessibleStates State
            {
                get
                {
                    AccessibleStates st = base.State;
                    if (_owner._checked) st |= AccessibleStates.Checked;
                    return st;
                }
            }
        }

        protected override AccessibleObject CreateAccessibilityInstance()
        {
            return new ToggleAccessibleObject(this);
        }
        private bool _checked;
        public event EventHandler CheckedChanged;

        public bool Checked
        {
            get { return _checked; }
            set
            {
                if (_checked == value) return;
                _checked = value;
                Invalidate();
                if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty);
            }
        }

        public ModernToggle()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor |
                     ControlStyles.Selectable, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            TabStop = true;
            AccessibleRole = AccessibleRole.CheckButton;
            Size = new Size(38, 20);
        }

        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
            {
                e.Handled = true;
                Checked = !Checked;
            }
            base.OnKeyDown(e);
        }

        protected override void OnClick(EventArgs e)
        {
            Checked = !Checked;
            base.OnClick(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            var trackRect = new RectangleF(1, 1, Width - 2, Height - 2);
            Color trackColor = _checked ? Theme.AccentBlue : Theme.BgTrack;
            using (GraphicsPath path = Theme.CreateRoundRect(trackRect, trackRect.Height / 2f))
            {
                using (var brush = new SolidBrush(trackColor))
                {
                    g.FillPath(brush, path);
                }
                if (Focused)
                {
                    using (var focusPen = new Pen(Theme.AccentCyan, 1.4f))
                    {
                        g.DrawPath(focusPen, path);
                    }
                }
            }

            float knobSize = Height - 6;
            float knobX = _checked ? (Width - knobSize - 3) : 3;
            using (var brush = new SolidBrush(Color.White))
            {
                g.FillEllipse(brush, knobX, 3, knobSize, knobSize);
            }
            if (!Theme.IsDark && !_checked)
            {
                using (var pen = new Pen(Theme.BorderStrong, 1f))
                {
                    g.DrawEllipse(pen, knobX, 3, knobSize, knobSize);
                }
            }
        }
    }

    internal sealed class UpdateStatusButton : Control
    {
        private bool _hover;
        private Color _dotColor = Theme.TextMuted;
        private Color _borderColor = Theme.Border;
        private Color _fillColor = Theme.BgSurface;
        private Color _textColor = Theme.TextSecondary;
        private bool _rtlText;

        public Color DotColor { get { return _dotColor; } set { _dotColor = value; Invalidate(); } }
        public Color BorderColor { get { return _borderColor; } set { _borderColor = value; Invalidate(); } }
        public Color FillColor { get { return _fillColor; } set { _fillColor = value; Invalidate(); } }
        public Color TextColor { get { return _textColor; } set { _textColor = value; Invalidate(); } }
        public bool RtlText { get { return _rtlText; } set { _rtlText = value; Invalidate(); } }

        public UpdateStatusButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor |
                     ControlStyles.Selectable, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            TabStop = true;
            AccessibleRole = AccessibleRole.PushButton;
            Font = Theme.GetCachedFont(9.0f, FontStyle.Bold);
            Size = new Size(140, 32);
        }

        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
            {
                e.Handled = true;
                if (Enabled) OnClick(EventArgs.Empty);
            }
            base.OnKeyDown(e);
        }
        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Color bg = !Enabled
                ? Theme.BgDisabled
                : (_hover
                    ? (_fillColor == Theme.BgSurface
                        ? Theme.BgCardHover
                        : (Theme.IsDark ? ControlPaint.Light(_fillColor, 0.08f) : ControlPaint.Dark(_fillColor, 0.04f)))
                    : _fillColor);
            Color border = Focused ? Theme.AccentCyan : (_hover && Enabled ? Theme.BorderStrong : _borderColor);
            Color fg = Enabled ? _textColor : Theme.TextMuted;

            var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath path = Theme.CreateRoundRect(rect, 9))
            {
                using (var b = new SolidBrush(bg)) g.FillPath(b, path);
                using (var p = new Pen(border, Focused ? 1.5f : 1f)) g.DrawPath(p, path);
            }

            // Status indicator light dot (right in RTL, left in LTR) with subtle glow halo
            float dotSize = 8f;
            float haloSize = 14f;
            float dotCx = _rtlText ? (Width - 14f) : 14f;
            float dotCy = Height / 2f;
            using (var halo = new SolidBrush(Color.FromArgb(62, _dotColor.R, _dotColor.G, _dotColor.B)))
            {
                g.FillEllipse(halo, dotCx - haloSize / 2f, dotCy - haloSize / 2f, haloSize, haloSize);
            }
            using (var core = new SolidBrush(_dotColor))
            {
                g.FillEllipse(core, dotCx - dotSize / 2f, dotCy - dotSize / 2f, dotSize, dotSize);
            }

            Rectangle textRect = _rtlText
                ? new Rectangle(8, 0, Width - 32, Height)
                : new Rectangle(24, 0, Width - 32, Height);
            TextFormatFlags tf = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                                 TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            if (_rtlText) tf |= TextFormatFlags.RightToLeft;
            TextRenderer.DrawText(g, Text, Font, textRect, fg, tf);
        }
    }
}
