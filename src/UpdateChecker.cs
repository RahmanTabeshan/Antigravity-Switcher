using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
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
        public string ChecksumsSigDownloadUrl { get; set; }
        public long ChecksumsSigSizeBytes { get; set; }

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
            ChecksumsSigDownloadUrl = "";
        }
    }

    internal static class UpdateChecker
    {
        public const string ReleasesPageUrl = "https://github.com/RahmanTabeshan/Antigravity-Switcher/releases";
        private const string LatestReleaseApiUrl = "https://api.github.com/repos/RahmanTabeshan/Antigravity-Switcher/releases/latest";
        private const string TrustedRepoPathPrefix = "/RahmanTabeshan/Antigravity-Switcher/";
        private const string WinTrustActionGenericVerifyV2 = "{00AAC56B-CD44-11d0-8CC2-00C04FC295EE}";
        private const int MaxReleaseNotesLength = 2500;
        private const long MaxDownloadBytes = 50L * 1024L * 1024L;
        internal const long MaxChecksumsBytes = 64L * 1024L;
        internal const long MaxSignatureBytes = 4096L;
        // RSA-3072 public key matching the maintainer's offline release signing key (SHA256SUMS.txt.sig)
        internal const string PinnedReleasePublicKeyXml = "<RSAKeyValue><Modulus>1VHYwYydWsZeWocGR2Ss0yBNJhow/EPthXCpnOkextSnSLGNo67PXwqTYWbK4mB/dr1OSvZdkpI/GKw4n0XsHHDm+lTClXz2v40cj3PwkqrIG3Q1G1chttoniJMxa56lJaUxVdhwyu31WBwULImmVcU3tN8iYxIgrC30Wp3Y/iWVShxhCsVHxpc+JbW6j9WXo91GI3toVfqAPY/PhmpHceIzOr9KZ/rVq57oAMDOrEBSsLuGUg6HOBg1upisxQDcD4se3EbujBCRLMqkWdhi/o8MW5teS8DQd0rP2rG15YpImzdLrrTHtZIv8nSV8wMdf2xpQ/GXFdvsL5+cYh11GIFhHfGIRp9xOokZrc2ESGqsgtW0nSlGMDhiJ/UWRxkR1t2io4jCes4TxfwA1yvxV7LuXh3tQfjKwnGVTAOu8ROGH5U37ov6GivIRtb4563KdSGBUZlNPxeuN1XZDclgRMj3JmmdKEN0qSsDrzBxS4zqMPoeAHxb9urWq+w1zCmR</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>";

        private static readonly HashSet<string> TrustedCdnHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "github.com",
            "objects.githubusercontent.com",
            "release-assets.githubusercontent.com",
            "github-releases.githubusercontent.com"
        };

        private static readonly object ActiveReqLock = new object();
        private static HttpWebRequest _activeDownloadReq;

        public static void AbortActiveDownload()
        {
            lock (ActiveReqLock)
            {
                if (_activeDownloadReq != null)
                {
                    try { _activeDownloadReq.Abort(); } catch { }
                }
            }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WINTRUST_FILE_INFO
        {
            public uint cbStruct;
            [MarshalAs(UnmanagedType.LPWStr)]
            public string pcwszFilePath;
            public IntPtr hFile;
            public IntPtr pgKnownSubject;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WINTRUST_DATA
        {
            public uint cbStruct;
            public IntPtr pPolicyCallbackData;
            public IntPtr pSIPClientData;
            public uint dwUIChoice;
            public uint fdwRevocationChecks;
            public uint dwUnionChoice;
            public IntPtr pFileInfo;
            public uint dwStateAction;
            public IntPtr hWVTStateData;
            [MarshalAs(UnmanagedType.LPWStr)]
            public string pwszURLReference;
            public uint dwProvFlags;
            public uint dwUIContext;
        }

        [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false, CharSet = CharSet.Unicode)]
        private static extern int WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid pgActionID, IntPtr pWVTData);

        /// <summary>
        /// Checks Authenticode signature status silently via WinVerifyTrust.
        /// Note: community builds are currently unsigned, so callers log status without
        /// breaking valid SHA-256-verified releases until a code-signing cert is configured.
        /// </summary>
        internal static bool HasTrustedAuthenticodeSignature(string filePath, out int winTrustResult)
        {
            winTrustResult = -1;
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return false;
            IntPtr pFileInfo = IntPtr.Zero;
            IntPtr pWvtData = IntPtr.Zero;
            bool fileInfoMarshaled = false;
            bool wvtDataMarshaled = false;
            try
            {
                var fileInfo = new WINTRUST_FILE_INFO
                {
                    cbStruct = (uint)Marshal.SizeOf(typeof(WINTRUST_FILE_INFO)),
                    pcwszFilePath = filePath,
                    hFile = IntPtr.Zero,
                    pgKnownSubject = IntPtr.Zero
                };
                pFileInfo = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WINTRUST_FILE_INFO)));
                Marshal.StructureToPtr(fileInfo, pFileInfo, false);
                fileInfoMarshaled = true;

                var wvtData = new WINTRUST_DATA
                {
                    cbStruct = (uint)Marshal.SizeOf(typeof(WINTRUST_DATA)),
                    dwUIChoice = 2,          // WTD_UI_NONE
                    fdwRevocationChecks = 1, // WTD_REVOKE_WHOLECHAIN
                    dwUnionChoice = 1,       // WTD_CHOICE_FILE
                    pFileInfo = pFileInfo,
                    dwStateAction = 0,       // WTD_STATEACTION_IGNORE
                    dwProvFlags = 0x1000     // WTD_CACHE_ONLY_URL_RETRIEVAL (offline whole-chain revocation check)
                };
                pWvtData = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WINTRUST_DATA)));
                Marshal.StructureToPtr(wvtData, pWvtData, false);
                wvtDataMarshaled = true;

                winTrustResult = WinVerifyTrust(IntPtr.Zero, new Guid(WinTrustActionGenericVerifyV2), pWvtData);
                return winTrustResult == 0;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (wvtDataMarshaled) Marshal.DestroyStructure(pWvtData, typeof(WINTRUST_DATA));
                if (pWvtData != IntPtr.Zero) Marshal.FreeHGlobal(pWvtData);
                if (fileInfoMarshaled) Marshal.DestroyStructure(pFileInfo, typeof(WINTRUST_FILE_INFO));
                if (pFileInfo != IntPtr.Zero) Marshal.FreeHGlobal(pFileInfo);
            }
        }

        private static bool HasCleanHttpsAuthority(Uri uri)
        {
            if (uri == null) return false;
            if (!string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase)) return false;
            if (!uri.IsDefaultPort) return false;
            if (!string.IsNullOrEmpty(uri.UserInfo)) return false;
            string rawPath = uri.AbsolutePath ?? "";
            if (rawPath.IndexOf('\\') >= 0) return false;
            string decoded;
            try { decoded = Uri.UnescapeDataString(rawPath); } catch { return false; }
            if (decoded.IndexOf('\\') >= 0 || decoded.IndexOf('\0') >= 0 ||
                decoded.IndexOf("/../", StringComparison.Ordinal) >= 0 ||
                decoded.EndsWith("/..", StringComparison.Ordinal) ||
                rawPath.IndexOf("%2f", StringComparison.OrdinalIgnoreCase) >= 0 ||
                rawPath.IndexOf("%5c", StringComparison.OrdinalIgnoreCase) >= 0 ||
                rawPath.IndexOf("%00", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;
            return true;
        }

        public static bool IsTrustedReleaseUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return false;
            Uri uri;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out uri)) return false;
            if (!HasCleanHttpsAuthority(uri)) return false;
            if (!string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase)) return false;
            return uri.AbsolutePath.StartsWith(TrustedRepoPathPrefix, StringComparison.OrdinalIgnoreCase);
        }

        internal static bool IsTrustedDownloadHost(Uri uri)
        {
            if (!HasCleanHttpsAuthority(uri)) return false;
            string host = uri.Host ?? "";
            if (string.Equals(host, "github.com", StringComparison.OrdinalIgnoreCase))
            {
                return uri.AbsolutePath.StartsWith(TrustedRepoPathPrefix, StringComparison.OrdinalIgnoreCase);
            }
            return TrustedCdnHosts.Contains(host);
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
                // Prefer TLS 1.2 (3072) and TLS 1.3 (12288) when supported, removing legacy SSL3/TLS1.0.
                SecurityProtocolType tls12 = (SecurityProtocolType)3072;
                SecurityProtocolType tls13 = (SecurityProtocolType)12288;
                try
                {
                    ServicePointManager.SecurityProtocol = tls12 | tls13;
                }
                catch
                {
                    ServicePointManager.SecurityProtocol = tls12;
                }
            }
            catch (Exception ex)
            {
                Program.LogStep("EnsureTls12 failed: " + ex.GetType().Name);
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

                Uri currentUri = new Uri(LatestReleaseApiUrl);
                HttpWebResponse resp = null;
                try
                {
                    const int MaxRedirects = 5;
                    for (int hop = 0; hop <= MaxRedirects; hop++)
                    {
                        if (!IsTrustedApiResponseUri(currentUri))
                        {
                            errorMessage = I18n.T("پاسخ از سرور غیرمجاز دریافت شد.", "Unexpected redirect host when checking for updates.");
                            return null;
                        }
                        var req = (HttpWebRequest)WebRequest.Create(currentUri);
                        req.Method = "GET";
                        req.Accept = "application/vnd.github+json";
                        req.UserAgent = "Antigravity-Switcher/" + NormalizeVersionString(currentVersion);
                        req.Timeout = 10000;
                        req.ReadWriteTimeout = 10000;
                        req.AllowAutoRedirect = false;
                        req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;

                        try
                        {
                            resp = (HttpWebResponse)req.GetResponse();
                        }
                        catch (WebException wex)
                        {
                            var wexResp = wex.Response as HttpWebResponse;
                            if (wexResp != null && (int)wexResp.StatusCode == 308)
                            {
                                // .NET 4.x treats HTTP 308 as ProtocolError even with AllowAutoRedirect = false
                                resp = wexResp;
                            }
                            else
                            {
                                if (wex.Response != null)
                                {
                                    try { wex.Response.Close(); } catch { }
                                }
                                throw;
                            }
                        }
                        int status = (int)resp.StatusCode;
                        if (status == 301 || status == 302 || status == 303 || status == 307 || status == 308)
                        {
                            string location = resp.Headers["Location"];
                            resp.Close();
                            resp = null;
                            if (string.IsNullOrWhiteSpace(location) || hop == MaxRedirects)
                            {
                                errorMessage = I18n.T("مسیر تغییر‌یافتهٔ GitHub API نامعتبر است.", "Invalid or excessive redirects from GitHub API.");
                                return null;
                            }
                            Uri nextUri;
                            if (!Uri.TryCreate(currentUri, location, out nextUri))
                            {
                                errorMessage = I18n.T("نشانی تغییرمسیر GitHub API نامعتبر است.", "Malformed redirect URL from GitHub API.");
                                return null;
                            }
                            currentUri = nextUri;
                            continue;
                        }
                        break;
                    }

                    if (resp == null || resp.StatusCode != HttpStatusCode.OK)
                    {
                        errorMessage = I18n.T("پاسخ نامعتبر از سرور GitHub دریافت شد.", "Unexpected HTTP response from GitHub.");
                        return null;
                    }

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
                finally
                {
                    if (resp != null)
                    {
                        try { resp.Close(); } catch { }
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

        internal static bool VerifyDetachedRsaSignature(byte[] data, string base64Signature, string publicKeyXml)
        {
            if (data == null || data.Length == 0) return false;
            if (string.IsNullOrWhiteSpace(base64Signature) || string.IsNullOrWhiteSpace(publicKeyXml)) return false;
            string cleanSig = base64Signature.Trim();
            if (cleanSig.Length == 0 || cleanSig.Length > MaxSignatureBytes) return false;

            try
            {
                byte[] sigBytes = Convert.FromBase64String(cleanSig);
                string sha256Oid = CryptoConfig.MapNameToOID("SHA256");
                if (string.IsNullOrEmpty(sha256Oid)) return false;

                // PROV_RSA_AES (24) + CreateEphemeralKey avoids touching the user RSA key store on .NET 4.0
                var csp = new CspParameters(24)
                {
                    Flags = CspProviderFlags.CreateEphemeralKey | CspProviderFlags.NoPrompt
                };
                using (var rsa = new RSACryptoServiceProvider(csp))
                {
                    rsa.PersistKeyInCsp = false;
                    rsa.FromXmlString(publicKeyXml);
                    if (!rsa.PublicOnly || rsa.KeySize < 2048) return false;
                    if (sigBytes.Length != rsa.KeySize / 8) return false;
                    if (!string.Equals(Convert.ToBase64String(sigBytes), cleanSig, StringComparison.Ordinal)) return false;
                    return rsa.VerifyData(data, sha256Oid, sigBytes);
                }
            }
            catch
            {
                return false;
            }
        }

        internal static bool IsTrustedApiResponseUri(Uri uri)
        {
            if (!HasCleanHttpsAuthority(uri)) return false;
            return string.Equals(uri.Host, "api.github.com", StringComparison.OrdinalIgnoreCase);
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
                string decoded = Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
                if (decoded.Length > 0 && decoded[0] == '\uFEFF') decoded = decoded.Substring(1);
                text = decoded;
                return true;
            }
        }

        public static void CleanupStaleTempDirs()
        {
            try
            {
                string root = GetUpdateStagingRoot();
                if (!Directory.Exists(root) || ProfileStore.ContainsReparsePointInAncestors(root) || ProfileStore.ContainsReparsePoint(root)) return;
                DateTime cutoff = DateTime.UtcNow.AddHours(-1);
                foreach (string sub in Directory.GetDirectories(root))
                {
                    try
                    {
                        if (Directory.GetLastWriteTimeUtc(sub) < cutoff && !ProfileStore.ContainsReparsePoint(sub))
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

        private static string GetUpdateStagingRoot()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrWhiteSpace(local))
            {
                return Path.Combine(Path.Combine(local, "AntigravitySwitcher"), "updates");
            }
            return Path.Combine(Path.GetTempPath(), "AntigravitySwitcherUpdate");
        }

        private static bool GetBool(Dictionary<string, object> dict, string key)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null) return false;
            if (dict[key] is bool) return (bool)dict[key];
            bool b;
            return bool.TryParse(Convert.ToString(dict[key], CultureInfo.InvariantCulture), out b) && b;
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
                if (json.Length > 0 && json[0] == '\uFEFF') json = json.Substring(1);
                var serializer = new JavaScriptSerializer { MaxJsonLength = 1024 * 1024 };
                var root = serializer.DeserializeObject(json) as Dictionary<string, object>;
                if (root == null)
                {
                    errorMessage = I18n.T("ساختار اطلاعات آپدیت معتبر نیست.", "Invalid release metadata received from GitHub.");
                    return null;
                }

                if (GetBool(root, "draft") || GetBool(root, "prerelease"))
                {
                    errorMessage = I18n.T("آخرین نسخهٔ منتشرشده آزمایشی یا پیش‌نویس است.", "Latest release is a draft or prerelease.");
                    return null;
                }

                string tagName = GetString(root, "tag_name").Trim();
                if (!Regex.IsMatch(tagName, @"^v?[0-9]+\.[0-9]+\.[0-9]+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                {
                    errorMessage = I18n.T("شمارهٔ نسخه در اطلاعات انتشار معتبر نیست.", "Release tag version was missing or invalid.");
                    return null;
                }
                string latestVer = NormalizeVersionString(tagName);

                string htmlUrl = GetString(root, "html_url");
                string body = GetString(root, "body").Trim();
                if (body.Length > MaxReleaseNotesLength)
                {
                    int cut = MaxReleaseNotesLength;
                    if (cut > 0 && char.IsHighSurrogate(body[cut - 1])) cut--;
                    body = body.Substring(0, cut).TrimEnd() + "\r\n...";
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

                string expectedSetup = "Antigravity-Switcher-Setup-" + latestVer + ".exe";
                string expectedPortable = "Antigravity-Switcher-Portable-" + latestVer + ".exe";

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

                        if (string.Equals(name, expectedSetup, StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(info.SetupAssetName))
                        {
                            info.SetupAssetName = name;
                            info.SetupDownloadUrl = url;
                            info.SetupSizeBytes = size;
                        }
                        else if (string.Equals(name, expectedPortable, StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(info.PortableAssetName))
                        {
                            info.PortableAssetName = name;
                            info.PortableDownloadUrl = url;
                            info.PortableSizeBytes = size;
                        }
                        else if (string.Equals(name, "SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(info.ChecksumsDownloadUrl))
                        {
                            info.ChecksumsDownloadUrl = url;
                            info.ChecksumsSizeBytes = size;
                        }
                        else if (string.Equals(name, "SHA256SUMS.txt.sig", StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(info.ChecksumsSigDownloadUrl))
                        {
                            info.ChecksumsSigDownloadUrl = url;
                            info.ChecksumsSigSizeBytes = size;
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
            string trimmed = rawName.Trim();
            if (trimmed == "." || trimmed == "..") return "";
            // Reject any path separators, drive specs, or invalid filename characters before touching Path APIs
            if (trimmed.IndexOf('/') >= 0 || trimmed.IndexOf('\\') >= 0 || trimmed.IndexOf(':') >= 0) return "";
            if (trimmed.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return "";
            if (trimmed.EndsWith(".", StringComparison.Ordinal)) return "";
            return trimmed;
        }

        internal static Dictionary<string, string> ParseSha256Sums(string content)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(content)) return map;
            if (content.Length > 0 && content[0] == '\uFEFF') content = content.Substring(1);
            string[] lines = content.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string rawLine in lines)
            {
                string line = rawLine.Trim();
                if (line.Length < 66) continue;
                int spaceIdx = line.IndexOfAny(new[] { ' ', '\t' });
                if (spaceIdx != 64) continue;
                string hash = line.Substring(0, 64).Trim();
                string rawFileName = line.Substring(spaceIdx).Trim();
                if (rawFileName.StartsWith("*")) rawFileName = rawFileName.Substring(1).Trim();
                string safeName = SanitizeAssetFileName(rawFileName);
                if (!IsHex64(hash) || safeName.Length == 0) continue;
                string normalizedHash = hash.ToLowerInvariant();
                string existing;
                if (map.TryGetValue(safeName, out existing))
                {
                    if (!string.Equals(existing, normalizedHash, StringComparison.Ordinal))
                    {
                        // Conflicting duplicate hash -> refuse ambiguous checksum file
                        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    }
                    continue;
                }
                map[safeName] = normalizedHash;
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
            using (var sha = new SHA256CryptoServiceProvider())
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
            string root = GetUpdateStagingRoot();
            if (ProfileStore.ContainsReparsePointInAncestors(root) || (Directory.Exists(root) && ProfileStore.ContainsReparsePoint(root)))
            {
                throw new InvalidOperationException("Refusing to stage updates under a symbolic link or junction.");
            }
            string dir = Path.Combine(root, Guid.NewGuid().ToString("N"));
            try
            {
                // Restrict staging folder ACL atomically at creation time on .NET 4.0
                using (WindowsIdentity me = WindowsIdentity.GetCurrent())
                {
                    SecurityIdentifier currentUser = me.User;
                    var sec = new DirectorySecurity();
                    sec.SetAccessRuleProtection(true, false);
                    sec.AddAccessRule(new FileSystemAccessRule(currentUser, FileSystemRights.FullControl,
                        InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
                    sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl,
                        InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
                    sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), FileSystemRights.FullControl,
                        InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
                    Directory.CreateDirectory(root);
                    Directory.CreateDirectory(dir, sec);
                }
            }
            catch (Exception ex)
            {
                Program.LogStep("CreateTempUpdateDir ACL setup failed: " + ex.GetType().Name);
                throw;
            }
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
            return DownloadFileWithProgress(url, destPath, expectedSizeBytes, MaxDownloadBytes, onProgress, isCancelled, out errorMessage);
        }

        public static bool DownloadFileWithProgress(
            string url,
            string destPath,
            long expectedSizeBytes,
            long maxAllowedBytes,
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
            if (maxAllowedBytes <= 0 || maxAllowedBytes > MaxDownloadBytes) maxAllowedBytes = MaxDownloadBytes;
            if (expectedSizeBytes > maxAllowedBytes)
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
                        if (isCancelled != null && isCancelled())
                        {
                            errorMessage = I18n.T("دانلود لغو شد.", "Download cancelled.");
                            return false;
                        }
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

                        lock (ActiveReqLock) { _activeDownloadReq = req; }
                        if (isCancelled != null && isCancelled())
                        {
                            lock (ActiveReqLock) { _activeDownloadReq = null; }
                            errorMessage = I18n.T("دانلود لغو شد.", "Download cancelled.");
                            return false;
                        }
                        try
                        {
                            resp = (HttpWebResponse)req.GetResponse();
                        }
                        catch (WebException wex)
                        {
                            var wexResp = wex.Response as HttpWebResponse;
                            if (wexResp != null && (int)wexResp.StatusCode == 308)
                            {
                                // .NET 4.x throws ProtocolError on HTTP 308 when AllowAutoRedirect = false
                                resp = wexResp;
                            }
                            else
                            {
                                if (wex.Response != null)
                                {
                                    try { wex.Response.Close(); } catch { }
                                }
                                lock (ActiveReqLock) { _activeDownloadReq = null; }
                                if (isCancelled != null && isCancelled())
                                {
                                    errorMessage = I18n.T("دانلود لغو شد.", "Download cancelled.");
                                    return false;
                                }
                                throw;
                            }
                        }

                        int status = (int)resp.StatusCode;
                        if (status == 301 || status == 302 || status == 303 || status == 307 || status == 308)
                        {
                            string location = resp.Headers["Location"];
                            resp.Close();
                            resp = null;
                            lock (ActiveReqLock) { _activeDownloadReq = null; }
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

                    if (resp == null || resp.StatusCode != HttpStatusCode.OK)
                    {
                        errorMessage = I18n.T("پاسخ نامعتبر از سرور دانلود دریافت شد.", "Unexpected HTTP status from download server.");
                        return false;
                    }

                    if (resp.ContentLength > 0 && expectedSizeBytes > 0 && resp.ContentLength != expectedSizeBytes)
                    {
                        errorMessage = I18n.T("حجم فایل در پاسخ سرور با مقدار مورد انتظار همخوانی ندارد.", "Server Content-Length did not match expected asset size.");
                        return false;
                    }
                    long total = resp.ContentLength > 0 ? resp.ContentLength : expectedSizeBytes;
                    if (total > maxAllowedBytes)
                    {
                        errorMessage = I18n.T("حجم فایل آپدیت بیش از حد مجاز است.", "Update file size exceeds safety limit.");
                        return false;
                    }

                    long received = 0;
                    using (Stream net = resp.GetResponseStream())
                    using (var fs = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        if (net == null)
                        {
                            errorMessage = I18n.T("جریان دانلود در دسترس نیست.", "Download stream unavailable.");
                            return false;
                        }
                        byte[] buf = new byte[32768];
                        int lastPct = -1;
                        long lastProgressMs = -100;
                        var progSw = Stopwatch.StartNew();
                        int n;
                        while ((n = net.Read(buf, 0, buf.Length)) > 0)
                        {
                            if (isCancelled != null && isCancelled())
                            {
                                errorMessage = I18n.T("دانلود لغو شد.", "Download cancelled.");
                                return false;
                            }
                            received += n;
                            if (received > maxAllowedBytes)
                            {
                                errorMessage = I18n.T("حجم فایل آپدیت بیش از حد مجاز است.", "Update file size exceeds safety limit.");
                                return false;
                            }
                            fs.Write(buf, 0, n);
                            if (onProgress != null)
                            {
                                int pct = total > 0 ? (int)Math.Min(100, (received * 100L) / total) : -1;
                                if (total > 0 ? (pct != lastPct) : (progSw.ElapsedMilliseconds - lastProgressMs >= 50))
                                {
                                    lastPct = pct;
                                    lastProgressMs = progSw.ElapsedMilliseconds;
                                    onProgress(pct, received, total);
                                }
                            }
                        }
                        fs.Flush(true);
                    }

                    if (received <= 0 || (expectedSizeBytes > 0 && received != expectedSizeBytes))
                    {
                        errorMessage = I18n.T("حجم فایل دانلودشده با مقدار مورد انتظار همخوانی ندارد.", "Downloaded file size did not match expected size.");
                        return false;
                    }
                }
                finally
                {
                    lock (ActiveReqLock) { _activeDownloadReq = null; }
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
                if (isCancelled != null && isCancelled())
                {
                    errorMessage = I18n.T("دانلود لغو شد.", "Download cancelled.");
                    return false;
                }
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
            // Pass /RELAUNCH=1 so only interactive in-app upgrades relaunch after /SILENT install.
            var psi = new ProcessStartInfo
            {
                FileName = setupExePath,
                Arguments = "/SILENT /CLOSEAPPLICATIONS /RELAUNCH=1",
                WorkingDirectory = Path.GetDirectoryName(setupExePath),
                UseShellExecute = true
            };
            using (Process.Start(psi)) { }
        }

        internal static string EscapePowerShellSingleQuoted(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            // Windows PowerShell 5.1 treats ASCII ' and Unicode curly quotes U+2018-U+201B as single-quote delimiters
            return value
                .Replace("'", "''")
                .Replace("\u2018", "\u2018\u2018")
                .Replace("\u2019", "\u2019\u2019")
                .Replace("\u201A", "\u201A\u201A")
                .Replace("\u201B", "\u201B\u201B");
        }

        internal static string BuildPortableReplaceScript(int currentPid, string stagedExePath, string targetExePath, string tempDir)
        {
            return BuildPortableReplaceScript(currentPid, stagedExePath, targetExePath, tempDir, null);
        }

        internal static string BuildPortableReplaceScript(int currentPid, string stagedExePath, string targetExePath, string tempDir, string expectedSha256)
        {
            return
                "$ErrorActionPreference = 'Stop'\n" +
                "$parentPid = " + currentPid.ToString(CultureInfo.InvariantCulture) + "\n" +
                "$staged = '" + EscapePowerShellSingleQuoted(stagedExePath) + "'\n" +
                "$target = '" + EscapePowerShellSingleQuoted(targetExePath) + "'\n" +
                "$tmpDir = '" + EscapePowerShellSingleQuoted(tempDir) + "'\n" +
                "$expectedHash = '" + EscapePowerShellSingleQuoted((expectedSha256 ?? "").ToLowerInvariant()) + "'\n" +
                BuildPortableReplaceBody();
        }

        internal static string BuildPortableReplaceScriptFromEnv()
        {
            return
                "$ErrorActionPreference = 'Stop'\n" +
                "$parentPid = [int]$env:AGY_UPD_PID\n" +
                "$staged = $env:AGY_UPD_STAGED\n" +
                "$target = $env:AGY_UPD_TARGET\n" +
                "$tmpDir = $env:AGY_UPD_TMPDIR\n" +
                "$expectedHash = ($env:AGY_UPD_SHA256 + '').ToLowerInvariant()\n" +
                BuildPortableReplaceBody();
        }

        private static string BuildPortableReplaceBody()
        {
            return
                "function Get-AgySha256([string]$path) {\n" +
                "  if (Get-Command Get-FileHash -ErrorAction SilentlyContinue) {\n" +
                "    return (Get-FileHash -LiteralPath $path -Algorithm SHA256 -ErrorAction Stop).Hash.ToLowerInvariant()\n" +
                "  }\n" +
                "  $sha = $null\n" +
                "  $fs = $null\n" +
                "  try {\n" +
                "    $sha = [System.Security.Cryptography.SHA256]::Create()\n" +
                "    $fs = [System.IO.File]::OpenRead($path)\n" +
                "    return ([System.BitConverter]::ToString($sha.ComputeHash($fs))).Replace('-', '').ToLowerInvariant()\n" +
                "  } finally {\n" +
                "    if ($null -ne $fs) { try { $fs.Close() } catch {} }\n" +
                "    if ($null -ne $sha) { try { $sha.Clear() } catch {} }\n" +
                "  }\n" +
                "}\n" +
                "function Test-HasReparsePoint([string]$rootPath) {\n" +
                "  $cur = [System.IO.Path]::GetFullPath($rootPath).TrimEnd('\\','/')\n" +
                "  $drive = ([System.IO.Path]::GetPathRoot($cur)).TrimEnd('\\','/')\n" +
                "  while ($cur -and ($cur -ine $drive)) {\n" +
                "    try { if (([IO.File]::GetAttributes($cur) -band [IO.FileAttributes]::ReparsePoint) -ne 0) { return $true } } catch { return $true }\n" +
                "    $parent = [IO.Path]::GetDirectoryName($cur)\n" +
                "    if (-not $parent -or ($parent -ieq $cur)) { break }\n" +
                "    $cur = $parent.TrimEnd('\\','/')\n" +
                "  }\n" +
                "  $stack = New-Object System.Collections.Stack\n" +
                "  $stack.Push($rootPath)\n" +
                "  while ($stack.Count -gt 0) {\n" +
                "    $d = [string]$stack.Pop()\n" +
                "    try {\n" +
                "      foreach ($f in [IO.Directory]::GetFiles($d)) {\n" +
                "        if (([IO.File]::GetAttributes($f) -band [IO.FileAttributes]::ReparsePoint) -ne 0) { return $true }\n" +
                "      }\n" +
                "      foreach ($sub in [IO.Directory]::GetDirectories($d)) {\n" +
                "        if (([IO.File]::GetAttributes($sub) -band [IO.FileAttributes]::ReparsePoint) -ne 0) { return $true }\n" +
                "        $stack.Push($sub)\n" +
                "      }\n" +
                "    } catch { return $true }\n" +
                "  }\n" +
                "  return $false\n" +
                "}\n" +
                "$bak = $target + '.old'\n" +
                "$newSibling = $target + '.new'\n" +
                "$deadline = (Get-Date).AddSeconds(30)\n" +
                "while ((Get-Date) -lt $deadline) {\n" +
                "  if (-not (Get-Process -Id $parentPid -ErrorAction SilentlyContinue)) { break }\n" +
                "  Start-Sleep -Milliseconds 250\n" +
                "}\n" +
                "$replaced = $false\n" +
                "$hashOk = $false\n" +
                "if ($expectedHash -match '^[0-9a-f]{64}$') {\n" +
                "  try {\n" +
                "    $actual = Get-AgySha256 $staged\n" +
                "    if ($actual -eq $expectedHash) { $hashOk = $true }\n" +
                "  } catch { $hashOk = $false }\n" +
                "}\n" +
                "if ($hashOk) {\n" +
                "  for ($i = 0; $i -lt 12; $i++) {\n" +
                "    try {\n" +
                "      if (-not (Test-Path -LiteralPath $target) -and (Test-Path -LiteralPath $bak)) {\n" +
                "        Move-Item -LiteralPath $bak -Destination $target -Force -ErrorAction SilentlyContinue\n" +
                "      }\n" +
                "      if (Test-Path -LiteralPath $newSibling) { Remove-Item -LiteralPath $newSibling -Force -ErrorAction Stop }\n" +
                "      Copy-Item -LiteralPath $staged -Destination $newSibling -Force -ErrorAction Stop\n" +
                "      $copiedHash = Get-AgySha256 $newSibling\n" +
                "      if ($copiedHash -ne $expectedHash) { throw 'Hash mismatch after staging copy' }\n" +
                "      if ((Test-Path -LiteralPath $target) -and (Test-Path -LiteralPath $bak)) { Remove-Item -LiteralPath $bak -Force -ErrorAction Stop }\n" +
                "      if (Test-Path -LiteralPath $target) { Move-Item -LiteralPath $target -Destination $bak -Force -ErrorAction Stop }\n" +
                "      Move-Item -LiteralPath $newSibling -Destination $target -Force -ErrorAction Stop\n" +
                "      if (-not (Test-Path -LiteralPath $target)) { throw 'Target missing after move' }\n" +
                "      $replaced = $true\n" +
                "      break\n" +
                "    } catch {\n" +
                "      if (Test-Path -LiteralPath $newSibling) { Remove-Item -LiteralPath $newSibling -Force -ErrorAction SilentlyContinue }\n" +
                "      if (-not (Test-Path -LiteralPath $target) -and (Test-Path -LiteralPath $bak)) {\n" +
                "        Move-Item -LiteralPath $bak -Destination $target -Force -ErrorAction SilentlyContinue\n" +
                "      }\n" +
                "      Start-Sleep -Milliseconds 300\n" +
                "    }\n" +
                "  }\n" +
                "}\n" +
                "if (-not $replaced -and -not (Test-Path -LiteralPath $target) -and (Test-Path -LiteralPath $bak)) {\n" +
                "  Move-Item -LiteralPath $bak -Destination $target -Force -ErrorAction SilentlyContinue\n" +
                "}\n" +
                "if (Test-Path -LiteralPath $target) {\n" +
                "  $launched = $false\n" +
                "  $procObj = $null\n" +
                "  try {\n" +
                "    $procObj = Start-Process -FilePath $target -WorkingDirectory (Split-Path -Parent $target) -PassThru -ErrorAction Stop\n" +
                "    if ($null -ne $procObj) { $launched = $true }\n" +
                "  } catch { $launched = $false }\n" +
                "  if ($replaced -and $launched) {\n" +
                "    Start-Sleep -Seconds 1\n" +
                "    try {\n" +
                "      if ((-not ($procObj.HasExited -and $procObj.ExitCode -ne 0)) -and (Test-Path -LiteralPath $bak)) {\n" +
                "        Remove-Item -LiteralPath $bak -Force -ErrorAction SilentlyContinue\n" +
                "      }\n" +
                "    } catch {}\n" +
                "  }\n" +
                "}\n" +
                "if ($tmpDir -and (Test-Path -LiteralPath $tmpDir)) {\n" +
                "  if (-not (Test-HasReparsePoint $tmpDir)) {\n" +
                "    Remove-Item -LiteralPath $tmpDir -Recurse -Force -ErrorAction SilentlyContinue\n" +
                "  }\n" +
                "}\n";
        }

        public static void LaunchPortableSelfReplace(string stagedExePath, string targetExePath, string tempDir, string expectedSha256)
        {
            if (!IsHex64(expectedSha256))
                throw new InvalidOperationException("Refusing to launch portable self-replace without a valid SHA-256 hash.");
            int pid;
            using (Process self = Process.GetCurrentProcess())
            {
                pid = self.Id;
            }
            string script = BuildPortableReplaceScriptFromEnv();
            string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
            string psExe = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
            if (!File.Exists(psExe))
                throw new FileNotFoundException("Windows PowerShell executable was not found.", psExe);
            var envOverrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            envOverrides["AGY_UPD_PID"] = pid.ToString(CultureInfo.InvariantCulture);
            envOverrides["AGY_UPD_STAGED"] = stagedExePath ?? "";
            envOverrides["AGY_UPD_TARGET"] = targetExePath ?? "";
            envOverrides["AGY_UPD_TMPDIR"] = tempDir ?? "";
            envOverrides["AGY_UPD_SHA256"] = expectedSha256.Trim().ToLowerInvariant();
            // Uses CreateProcessW with a clean deduplicated Unicode env block (never crashes on https_proxy/HTTPS_PROXY duplicates)
            NativeProcess.StartDetachedWithCleanEnv(
                psExe,
                "-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand " + encoded,
                Path.GetTempPath(),
                envOverrides
            );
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
            using (Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })) { }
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
