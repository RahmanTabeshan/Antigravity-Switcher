using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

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
        public string SetupAssetName { get; set; }
        public string SetupDownloadUrl { get; set; }
        public long SetupSizeBytes { get; set; }
        public string PortableAssetName { get; set; }
        public string PortableDownloadUrl { get; set; }
        public long PortableSizeBytes { get; set; }
        public string ChecksumsDownloadUrl { get; set; }
        public long ChecksumsSizeBytes { get; set; }

        public UpdateInfo()
        {
            CurrentVersion = "";
            LatestVersion = "";
            ReleaseTitle = "";
            ReleaseNotes = "";
            ReleasePageUrl = "";
            SetupAssetName = "";
            SetupDownloadUrl = "";
            PortableAssetName = "";
            PortableDownloadUrl = "";
            ChecksumsDownloadUrl = "";
        }
    }

    internal static class UpdateChecker
    {
        public const string ReleasesPageUrl = "https://github.com/RahmanTabeshan/Antigravity-Switcher/releases";
        private const string LatestReleaseApiUrl = "https://api.github.com/repos/RahmanTabeshan/Antigravity-Switcher/releases/latest";
        private const string TrustedRepoPathPrefix = "/RahmanTabeshan/Antigravity-Switcher/";
        private const int MaxReleaseNotesLength = 2500;
        private const long MaxDownloadBytes = 50L * 1024L * 1024L;

        public static bool IsTrustedReleaseUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return false;
            Uri uri;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out uri)) return false;
            if (!string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase)) return false;
            if (!string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase)) return false;
            return uri.AbsolutePath.StartsWith(TrustedRepoPathPrefix, StringComparison.OrdinalIgnoreCase);
        }

        internal static bool IsTrustedDownloadHost(Uri uri)
        {
            if (uri == null) return false;
            if (!string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase)) return false;
            string host = uri.Host ?? "";
            if (string.Equals(host, "github.com", StringComparison.OrdinalIgnoreCase)) return true;
            return host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsInstalledCopy()
        {
            try
            {
                string dir = Path.GetDirectoryName(Application.ExecutablePath);
                if (string.IsNullOrEmpty(dir)) return false;
                return File.Exists(Path.Combine(dir, "unins000.exe"));
            }
            catch
            {
                return false;
            }
        }

        public static bool CanWriteToDirectory(string dirPath)
        {
            if (string.IsNullOrWhiteSpace(dirPath)) return false;
            string probe = Path.Combine(dirPath, ".agy_write_probe_" + Guid.NewGuid().ToString("N"));
            try
            {
                using (var fs = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    fs.WriteByte(0);
                }
                File.Delete(probe);
                return true;
            }
            catch
            {
                try { if (File.Exists(probe)) File.Delete(probe); } catch { }
                return false;
            }
        }

        private static void EnsureTls12()
        {
            try
            {
                // Enable TLS 1.2 (3072) on .NET Framework 4.0+ without requiring 4.5+ enum symbol at compile time
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
            }
            catch
            {
            }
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
                EnsureTls12();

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
                    if (!IsTrustedApiResponseUri(resp.ResponseUri))
                    {
                        errorMessage = I18n.T("پاسخ از سرور غیرمجاز دریافت شد.", "Unexpected redirect host when checking for updates.");
                        return null;
                    }
                    string json;
                    if (!TryReadCappedUtf8(stream, 1024 * 1024, out json))
                    {
                        errorMessage = I18n.T("حجم پاسخ دریافتی از GitHub بیش از حد مجاز است.", "Release metadata response exceeded safety limit.");
                        return null;
                    }
                    return ParseReleaseJson(json, currentVersion, out errorMessage);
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

        internal static bool IsTrustedApiResponseUri(Uri uri)
        {
            if (uri == null) return false;
            return string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase) &&
                   string.Equals(uri.Host, "api.github.com", StringComparison.OrdinalIgnoreCase);
        }

        internal static bool TryReadCappedUtf8(Stream stream, int maxBytes, out string text)
        {
            text = "";
            if (stream == null || maxBytes <= 0) return false;
            using (var ms = new MemoryStream())
            {
                byte[] buf = new byte[4096];
                int total = 0;
                int n;
                while ((n = stream.Read(buf, 0, buf.Length)) > 0)
                {
                    total += n;
                    if (total > maxBytes) return false;
                    ms.Write(buf, 0, n);
                }
                text = Encoding.UTF8.GetString(ms.ToArray());
                return true;
            }
        }

        public static void CleanupStaleTempDirs()
        {
            try
            {
                string root = Path.Combine(Path.GetTempPath(), "AntigravitySwitcherUpdate");
                if (!Directory.Exists(root)) return;
                DateTime cutoff = DateTime.UtcNow.AddHours(-1);
                foreach (string sub in Directory.GetDirectories(root))
                {
                    try
                    {
                        if (Directory.GetLastWriteTimeUtc(sub) < cutoff)
                        {
                            Directory.Delete(sub, true);
                        }
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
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
                        string rawName = GetString(asset, "name");
                        string name = SanitizeAssetFileName(rawName);
                        string url = GetString(asset, "browser_download_url");
                        long size = GetLong(asset, "size");
                        if (string.IsNullOrEmpty(name) || !IsTrustedReleaseUrl(url)) continue;

                        if (name.IndexOf("Setup", StringComparison.OrdinalIgnoreCase) >= 0 &&
                            name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                        {
                            info.SetupAssetName = name;
                            info.SetupDownloadUrl = url;
                            info.SetupSizeBytes = size;
                        }
                        else if (name.IndexOf("Portable", StringComparison.OrdinalIgnoreCase) >= 0 &&
                                 name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                        {
                            info.PortableAssetName = name;
                            info.PortableDownloadUrl = url;
                            info.PortableSizeBytes = size;
                        }
                        else if (string.Equals(name, "SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
                        {
                            info.ChecksumsDownloadUrl = url;
                            info.ChecksumsSizeBytes = size;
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

        internal static string SanitizeAssetFileName(string rawName)
        {
            if (string.IsNullOrWhiteSpace(rawName)) return "";
            string leaf = Path.GetFileName(rawName.Trim());
            if (string.IsNullOrEmpty(leaf) || leaf == "." || leaf == "..") return "";
            if (leaf.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return "";
            return leaf;
        }

        internal static Dictionary<string, string> ParseSha256Sums(string content)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(content)) return map;
            string[] lines = content.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string rawLine in lines)
            {
                string line = rawLine.Trim();
                if (line.Length < 66) continue;
                int spaceIdx = line.IndexOfAny(new[] { ' ', '\t' });
                if (spaceIdx != 64) continue;
                string hash = line.Substring(0, 64).Trim();
                string fileName = line.Substring(spaceIdx).Trim();
                if (fileName.StartsWith("*")) fileName = fileName.Substring(1).Trim();
                if (!IsHex64(hash) || fileName.Length == 0) continue;
                map[Path.GetFileName(fileName)] = hash.ToLowerInvariant();
            }
            return map;
        }

        private static bool IsHex64(string value)
        {
            if (value == null || value.Length != 64) return false;
            for (int i = 0; i < 64; i++)
            {
                char c = value[i];
                bool ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!ok) return false;
            }
            return true;
        }

        internal static string ComputeFileSha256Hex(string filePath)
        {
            using (var sha = SHA256.Create())
            using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                byte[] hash = sha.ComputeHash(fs);
                var sb = new StringBuilder(hash.Length * 2);
                foreach (byte b in hash)
                {
                    sb.Append(b.ToString("x2", CultureInfo.InvariantCulture));
                }
                return sb.ToString();
            }
        }

        internal static bool VerifyFileSha256(string filePath, string expectedHex)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath) || !IsHex64(expectedHex))
                return false;
            string actual = ComputeFileSha256Hex(filePath);
            return string.Equals(actual, expectedHex.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        public static string CreateTempUpdateDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "AntigravitySwitcherUpdate", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        public static bool DownloadFileWithProgress(
            string url,
            string destPath,
            long expectedSizeBytes,
            Action<int, long, long> onProgress,
            Func<bool> isCancelled,
            out string errorMessage)
        {
            errorMessage = null;
            if (!IsTrustedReleaseUrl(url))
            {
                errorMessage = I18n.T("نشانی دانلود نامعتبر یا غیرمعتبر است.", "Untrusted download URL.");
                return false;
            }
            if (expectedSizeBytes > MaxDownloadBytes)
            {
                errorMessage = I18n.T("حجم فایل آپدیت بیش از حد مجاز است.", "Update file size exceeds safety limit.");
                return false;
            }

            string partPath = destPath + ".part";
            try
            {
                EnsureTls12();
                string dir = Path.GetDirectoryName(destPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                Uri currentUri = new Uri(url.Trim());
                HttpWebResponse resp = null;
                try
                {
                    // Follow redirects manually so EVERY intermediate hop is checked against our HTTPS host allowlist
                    const int MaxRedirects = 5;
                    for (int hop = 0; hop <= MaxRedirects; hop++)
                    {
                        if (!IsTrustedDownloadHost(currentUri))
                        {
                            errorMessage = I18n.T("مسیر تغییر‌یافتهٔ دانلود مورد تأیید نیست.", "Download redirected to an untrusted host.");
                            return false;
                        }

                        var req = (HttpWebRequest)WebRequest.Create(currentUri);
                        req.Method = "GET";
                        req.UserAgent = "Antigravity-Switcher/" + NormalizeVersionString(Program.GetAppVersion());
                        req.Timeout = 15000;
                        req.ReadWriteTimeout = 30000;
                        req.AllowAutoRedirect = false;

                        resp = (HttpWebResponse)req.GetResponse();
                        int status = (int)resp.StatusCode;
                        if (status == 301 || status == 302 || status == 303 || status == 307 || status == 308)
                        {
                            string location = resp.Headers["Location"];
                            resp.Close();
                            resp = null;
                            if (string.IsNullOrWhiteSpace(location) || hop == MaxRedirects)
                            {
                                errorMessage = I18n.T("مسیر دانلود نامعتبر است.", "Invalid or excessive download redirects.");
                                return false;
                            }
                            Uri nextUri;
                            if (!Uri.TryCreate(currentUri, location, out nextUri))
                            {
                                errorMessage = I18n.T("نشانی تغییرمسیر دانلود نامعتبر است.", "Malformed download redirect URL.");
                                return false;
                            }
                            currentUri = nextUri;
                            continue;
                        }
                        break;
                    }

                    if (resp == null)
                    {
                        errorMessage = I18n.T("پاسخی از سرور دانلود دریافت نشد.", "No response from download server.");
                        return false;
                    }

                    long total = resp.ContentLength > 0 ? resp.ContentLength : expectedSizeBytes;
                    if (total > MaxDownloadBytes)
                    {
                        errorMessage = I18n.T("حجم فایل آپدیت بیش از حد مجاز است.", "Update file size exceeds safety limit.");
                        return false;
                    }

                    using (Stream net = resp.GetResponseStream())
                    using (var fs = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        if (net == null)
                        {
                            errorMessage = I18n.T("جریان دانلود در دسترس نیست.", "Download stream unavailable.");
                            return false;
                        }
                        byte[] buf = new byte[32768];
                        long received = 0;
                        int lastPct = -1;
                        int n;
                        while ((n = net.Read(buf, 0, buf.Length)) > 0)
                        {
                            if (isCancelled != null && isCancelled())
                            {
                                errorMessage = I18n.T("دانلود لغو شد.", "Download cancelled.");
                                return false;
                            }
                            received += n;
                            if (received > MaxDownloadBytes)
                            {
                                errorMessage = I18n.T("حجم فایل آپدیت بیش از حد مجاز است.", "Update file size exceeds safety limit.");
                                return false;
                            }
                            fs.Write(buf, 0, n);
                            if (onProgress != null)
                            {
                                int pct = total > 0 ? (int)Math.Min(100, (received * 100L) / total) : -1;
                                if (pct != lastPct || total <= 0)
                                {
                                    lastPct = pct;
                                    onProgress(pct, received, total);
                                }
                            }
                        }
                        fs.Flush(true);
                    }
                }
                finally
                {
                    if (resp != null)
                    {
                        try { resp.Close(); } catch { }
                    }
                }

                if (File.Exists(destPath)) File.Delete(destPath);
                File.Move(partPath, destPath);
                return true;
            }
            catch (Exception ex)
            {
                errorMessage = I18n.T("دانلود فایل آپدیت ناموفق بود: ", "Failed to download update: ") + ex.Message;
                return false;
            }
            finally
            {
                try { if (File.Exists(partPath)) File.Delete(partPath); } catch { }
            }
        }

        public static void LaunchSetupInstaller(string setupExePath)
        {
            // AntigravitySwitcher.iss already handles relaunch on silent upgrades via skipifnotsilent.
            var psi = new ProcessStartInfo
            {
                FileName = setupExePath,
                Arguments = "/SILENT /CLOSEAPPLICATIONS",
                WorkingDirectory = Path.GetDirectoryName(setupExePath),
                UseShellExecute = true
            };
            Process.Start(psi);
        }

        internal static string BuildPortableReplaceScript(int currentPid, string stagedExePath, string targetExePath, string tempDir)
        {
            Func<string, string> esc = s => (s ?? "").Replace("'", "''");
            return
                "$ErrorActionPreference = 'SilentlyContinue'\n" +
                "$parentPid = " + currentPid.ToString(CultureInfo.InvariantCulture) + "\n" +
                "$staged = '" + esc(stagedExePath) + "'\n" +
                "$target = '" + esc(targetExePath) + "'\n" +
                "$bak = $target + '.old'\n" +
                "$tmpDir = '" + esc(tempDir) + "'\n" +
                "$deadline = (Get-Date).AddSeconds(30)\n" +
                "while ((Get-Date) -lt $deadline) {\n" +
                "  if (-not (Get-Process -Id $parentPid -ErrorAction SilentlyContinue)) { break }\n" +
                "  Start-Sleep -Milliseconds 250\n" +
                "}\n" +
                "$replaced = $false\n" +
                "for ($i = 0; $i -lt 12; $i++) {\n" +
                "  try {\n" +
                "    if (Test-Path -LiteralPath $bak) { Remove-Item -LiteralPath $bak -Force }\n" +
                "    if (Test-Path -LiteralPath $target) { Move-Item -LiteralPath $target -Destination $bak -Force }\n" +
                "    Copy-Item -LiteralPath $staged -Destination $target -Force\n" +
                "    $replaced = $true\n" +
                "    break\n" +
                "  } catch {\n" +
                "    if (-not (Test-Path -LiteralPath $target) -and (Test-Path -LiteralPath $bak)) {\n" +
                "      Move-Item -LiteralPath $bak -Destination $target -Force\n" +
                "    }\n" +
                "    Start-Sleep -Milliseconds 300\n" +
                "  }\n" +
                "}\n" +
                "if ($replaced) {\n" +
                "  Start-Process -FilePath $target -WorkingDirectory (Split-Path -Parent $target)\n" +
                "  Start-Sleep -Seconds 1\n" +
                "  if (Test-Path -LiteralPath $bak) { Remove-Item -LiteralPath $bak -Force }\n" +
                "} elseif (Test-Path -LiteralPath $target) {\n" +
                "  Start-Process -FilePath $target -WorkingDirectory (Split-Path -Parent $target)\n" +
                "}\n" +
                "if ($tmpDir -and (Test-Path -LiteralPath $tmpDir)) { Remove-Item -LiteralPath $tmpDir -Recurse -Force }\n";
        }

        public static void LaunchPortableSelfReplace(string stagedExePath, string targetExePath, string tempDir)
        {
            int pid = Process.GetCurrentProcess().Id;
            string script = BuildPortableReplaceScript(pid, stagedExePath, targetExePath, tempDir);
            string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = "-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand " + encoded,
                WorkingDirectory = Path.GetTempPath(),
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            Process.Start(psi);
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
