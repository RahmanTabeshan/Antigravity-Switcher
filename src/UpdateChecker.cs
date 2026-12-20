using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Web.Script.Serialization;

namespace AntigravitySwitcher
{
    internal sealed class UpdateInfo
    {
        public string CurrentVersion { get; set; }
        public string LatestVersion { get; set; }
        public bool IsUpdateAvailable { get; set; }
        public string ReleaseTitle { get; set; }
        public string ReleaseNotes { get; set; }
        public string ReleasePageUrl { get; set; }
        public string SetupDownloadUrl { get; set; }
        public long SetupSizeBytes { get; set; }
        public string PortableDownloadUrl { get; set; }
        public long PortableSizeBytes { get; set; }

        public UpdateInfo()
        {
            CurrentVersion = "";
            LatestVersion = "";
            ReleaseTitle = "";
            ReleaseNotes = "";
            ReleasePageUrl = "";
            SetupDownloadUrl = "";
            PortableDownloadUrl = "";
        }
    }

    internal static class UpdateChecker
    {
        public const string ReleasesPageUrl = "https://github.com/RahmanTabeshan/Antigravity-Switcher/releases";
        private const string LatestReleaseApiUrl = "https://api.github.com/repos/RahmanTabeshan/Antigravity-Switcher/releases/latest";
        private const string TrustedRepoPathPrefix = "/RahmanTabeshan/Antigravity-Switcher/";
        private const int MaxReleaseNotesLength = 2500;

        public static bool IsTrustedReleaseUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return false;
            Uri uri;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out uri)) return false;
            if (!string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase)) return false;
            if (!string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase)) return false;
            return uri.AbsolutePath.StartsWith(TrustedRepoPathPrefix, StringComparison.OrdinalIgnoreCase);
        }

        public static string NormalizeVersionString(string version)
        {
            if (string.IsNullOrWhiteSpace(version)) return "";
            string s = version.Trim();
            if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            {
                s = s.Substring(1).Trim();
            }
            int dash = s.IndexOf('-');
            if (dash >= 0) s = s.Substring(0, dash);
            int plus = s.IndexOf('+');
            if (plus >= 0) s = s.Substring(0, plus);
            return s.Trim();
        }

        /// <summary>
        /// Compares two semantic version strings (major.minor.patch).
        /// Returns positive if candidateVersion is newer than currentVersion, 0 if equal, negative if older.
        /// </summary>
        public static int CompareVersions(string currentVersion, string candidateVersion)
        {
            int[] cur = ParseVersionParts(currentVersion);
            int[] cand = ParseVersionParts(candidateVersion);
            for (int i = 0; i < 3; i++)
            {
                if (cand[i] > cur[i]) return 1;
                if (cand[i] < cur[i]) return -1;
            }
            return 0;
        }

        private static int[] ParseVersionParts(string version)
        {
            var parts = new int[] { 0, 0, 0 };
            string norm = NormalizeVersionString(version);
            if (norm.Length == 0) return parts;
            string[] split = norm.Split('.');
            for (int i = 0; i < 3 && i < split.Length; i++)
            {
                int val;
                if (int.TryParse(split[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out val) && val >= 0)
                {
                    parts[i] = val;
                }
            }
            return parts;
        }

        public static UpdateInfo CheckForUpdates(string currentVersion, out string errorMessage)
        {
            errorMessage = null;
            try
            {
                // Enable TLS 1.2 (3072) on .NET Framework 4.0+ without requiring 4.5+ enum symbol at compile time
                try
                {
                    ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
                }
                catch
                {
                }

                var req = (HttpWebRequest)WebRequest.Create(LatestReleaseApiUrl);
                req.Method = "GET";
                req.Accept = "application/vnd.github+json";
                req.UserAgent = "Antigravity-Switcher/" + NormalizeVersionString(currentVersion);
                req.Timeout = 10000;
                req.ReadWriteTimeout = 10000;
                req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;

                using (var resp = (HttpWebResponse)req.GetResponse())
                using (Stream stream = resp.GetResponseStream())
                {
                    if (stream == null)
                    {
                        errorMessage = I18n.T("پاسخ خالی از سرور GitHub دریافت شد.", "Received an empty response from GitHub.");
                        return null;
                    }
                    using (var sr = new StreamReader(stream, Encoding.UTF8))
                    {
                        string json = sr.ReadToEnd();
                        return ParseReleaseJson(json, currentVersion, out errorMessage);
                    }
                }
            }
            catch (WebException wex)
            {
                var httpResp = wex.Response as HttpWebResponse;
                if (httpResp != null)
                {
                    int code = (int)httpResp.StatusCode;
                    httpResp.Close();
                    if (code == 403 || code == 429)
                    {
                        errorMessage = I18n.T(
                            "محدودیت موقت درخواست به GitHub API فعال شده است. چند دقیقه بعد دوباره تلاش کنید.",
                            "GitHub API rate limit reached. Please try again in a few minutes."
                        );
                        return null;
                    }
                    if (code == 404)
                    {
                        errorMessage = I18n.T(
                            "هنوز نسخهٔ منتشرشده‌ای در GitHub پیدا نشد.",
                            "No published release was found on GitHub yet."
                        );
                        return null;
                    }
                    errorMessage = I18n.T(
                        "بررسی آپدیت ناموفق بود (کد HTTP: " + code + ").",
                        "Failed to check for updates (HTTP " + code + ")."
                    );
                    return null;
                }

                errorMessage = I18n.T(
                    "اتصال به GitHub برای بررسی آپدیت برقرار نشد. وضعیت اینترنت یا VPN را بررسی کنید.",
                    "Could not reach GitHub to check for updates. Check your internet connection."
                );
                return null;
            }
            catch (Exception ex)
            {
                errorMessage = I18n.T("خطا در بررسی آپدیت: ", "Update check failed: ") + ex.Message;
                return null;
            }
        }

        internal static UpdateInfo ParseReleaseJson(string json, string currentVersion, out string errorMessage)
        {
            errorMessage = null;
            if (string.IsNullOrWhiteSpace(json))
            {
                errorMessage = I18n.T("پاسخ JSON از GitHub خالی است.", "Empty JSON response from GitHub.");
                return null;
            }

            try
            {
                var serializer = new JavaScriptSerializer { MaxJsonLength = 1024 * 1024 };
                var root = serializer.DeserializeObject(json) as Dictionary<string, object>;
                if (root == null)
                {
                    errorMessage = I18n.T("ساختار اطلاعات آپدیت معتبر نیست.", "Invalid release metadata received from GitHub.");
                    return null;
                }

                string tagName = GetString(root, "tag_name");
                string latestVer = NormalizeVersionString(tagName);
                if (string.IsNullOrEmpty(latestVer))
                {
                    errorMessage = I18n.T("شمارهٔ نسخه در اطلاعات انتشار یافت نشد.", "Release tag version was missing.");
                    return null;
                }

                string htmlUrl = GetString(root, "html_url");
                string body = GetString(root, "body").Trim();
                if (body.Length > MaxReleaseNotesLength)
                {
                    body = body.Substring(0, MaxReleaseNotesLength).TrimEnd() + "\r\n...";
                }

                var info = new UpdateInfo
                {
                    CurrentVersion = NormalizeVersionString(currentVersion),
                    LatestVersion = latestVer,
                    IsUpdateAvailable = CompareVersions(currentVersion, latestVer) > 0,
                    ReleaseTitle = GetString(root, "name"),
                    ReleaseNotes = body.Replace("\r\n", "\n").Replace("\n", Environment.NewLine),
                    ReleasePageUrl = IsTrustedReleaseUrl(htmlUrl) ? htmlUrl : ReleasesPageUrl
                };

                object assetsObj;
                if (root.TryGetValue("assets", out assetsObj) && assetsObj is object[])
                {
                    foreach (object item in (object[])assetsObj)
                    {
                        var asset = item as Dictionary<string, object>;
                        if (asset == null) continue;
                        string name = GetString(asset, "name");
                        string url = GetString(asset, "browser_download_url");
                        long size = GetLong(asset, "size");
                        if (!IsTrustedReleaseUrl(url)) continue;

                        if (name.IndexOf("Setup", StringComparison.OrdinalIgnoreCase) >= 0 &&
                            name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                        {
                            info.SetupDownloadUrl = url;
                            info.SetupSizeBytes = size;
                        }
                        else if (name.IndexOf("Portable", StringComparison.OrdinalIgnoreCase) >= 0 &&
                                 name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                        {
                            info.PortableDownloadUrl = url;
                            info.PortableSizeBytes = size;
                        }
                    }
                }

                return info;
            }
            catch (Exception ex)
            {
                errorMessage = I18n.T("پردازش اطلاعات آپدیت ناموفق بود: ", "Failed to parse release info: ") + ex.Message;
                return null;
            }
        }

        public static string FormatFileSize(long bytes)
        {
            if (bytes <= 0) return "";
            if (bytes >= 1024 * 1024)
            {
                return (bytes / (1024.0 * 1024.0)).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
            }
            return Math.Max(1, bytes / 1024).ToString(CultureInfo.InvariantCulture) + " KB";
        }

        public static void OpenTrustedUrl(string url)
        {
            string target = IsTrustedReleaseUrl(url) ? url.Trim() : ReleasesPageUrl;
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }

        private static string GetString(Dictionary<string, object> dict, string key)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null) return "";
            return Convert.ToString(dict[key], CultureInfo.InvariantCulture);
        }

        private static long GetLong(Dictionary<string, object> dict, string key)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null) return 0;
            long val;
            if (long.TryParse(Convert.ToString(dict[key], CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out val) && val > 0)
            {
                return val;
            }
            return 0;
        }
    }
}
