using System;
using System.IO;
using System.Reflection;
using System.Text;
using System.Web.Script.Serialization;

namespace AntigravitySwitcher
{
    internal static class PluginInstaller
    {
        public const string PluginDirName = "account-switcher";

        public static string GetPluginDir()
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (string.IsNullOrWhiteSpace(home))
                throw new InvalidOperationException("UserProfile directory is unavailable.");
            return GetPluginDirForHome(home);
        }

        public static string GetPluginDirForHome(string userProfileDir)
        {
            return Path.Combine(userProfileDir, ".gemini", "config", "plugins", PluginDirName);
        }

        public static bool IsInstalled()
        {
            string manifest = Path.Combine(GetPluginDir(), "plugin.json");
            return File.Exists(manifest);
        }

        public static void Install(string switcherExePath)
        {
            InstallTo(switcherExePath, GetPluginDir());
        }

        public static void InstallTo(string switcherExePath, string pluginDir)
        {
            if (string.IsNullOrWhiteSpace(switcherExePath) || !File.Exists(switcherExePath))
                throw new FileNotFoundException(I18n.T("فایل اجرایی Antigravity Switcher.exe پیدا نشد.", "Antigravity Switcher.exe was not found."));
            string exeNormalized = Path.GetFullPath(switcherExePath);
            if (!string.Equals(Path.GetFileName(exeNormalized), "Antigravity Switcher.exe", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(I18n.T(
                    "برای نصب پلاگین داخل Antigravity، نام فایل اجرایی باید «Antigravity Switcher.exe» باشد.",
                    "To install the Antigravity plugin, the executable must be named \"Antigravity Switcher.exe\"."
                ));
            }
            if (ProfileStore.ContainsReparsePointInAncestors(pluginDir) ||
                (Directory.Exists(pluginDir) && ProfileStore.ContainsReparsePoint(pluginDir)))
            {
                throw new InvalidOperationException("Refusing to write into a symbolic link or junction plugin directory.");
            }

            string assetsDir = Path.Combine(pluginDir, "assets");
            string skillDir = Path.Combine(pluginDir, "skills", "account-switcher");

            Directory.CreateDirectory(pluginDir);
            Directory.CreateDirectory(assetsDir);
            Directory.CreateDirectory(skillDir);

            // 1. Copy embedded plugin resources (write plugin.json LAST so IsInstalled() only turns true on complete install)
            WriteEmbeddedResource("plugin.logo.svg", Path.Combine(assetsDir, "logo.svg"));
            WriteEmbeddedResource("plugin.mcp_server.js", Path.Combine(pluginDir, "mcp_server.js"));
            WriteEmbeddedResource("plugin.SKILL.md", Path.Combine(skillDir, "SKILL.md"));

            var serializer = new JavaScriptSerializer();

            // 2. Write mcp_config.json with forward-slashed full path to mcp_server.js
            string mcpServerPath = Path.Combine(pluginDir, "mcp_server.js").Replace('\\', '/');
            string mcpConfigJson = "{\n" +
                "  \"mcpServers\": {\n" +
                "    \"account-switcher\": {\n" +
                "      \"command\": \"node\",\n" +
                "      \"args\": [\n" +
                "        " + serializer.Serialize(mcpServerPath) + "\n" +
                "      ]\n" +
                "    }\n" +
                "  }\n" +
                "}\n";
            WriteUtf8NoBomAtomic(Path.Combine(pluginDir, "mcp_config.json"), mcpConfigJson);

            // 3. Write launcher-config.json pointing to this standalone .exe
            string launcherCfg = "{\n" +
                "  \"switcherExePath\": " + serializer.Serialize(exeNormalized) + "\n" +
                "}\n";
            WriteUtf8NoBomAtomic(Path.Combine(pluginDir, "launcher-config.json"), launcherCfg);

            // 4. Write plugin.json last as commit marker
            WriteEmbeddedResource("plugin.plugin.json", Path.Combine(pluginDir, "plugin.json"));
        }

        public static void Uninstall()
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (string.IsNullOrWhiteSpace(home))
                throw new InvalidOperationException("UserProfile directory is unavailable.");
            UninstallFrom(GetPluginDirForHome(home), Path.Combine(home, ".gemini", "config", "plugins"));
        }

        public static void UninstallFrom(string pluginDir, string expectedPluginsRoot)
        {
            if (string.IsNullOrWhiteSpace(pluginDir) || string.IsNullOrWhiteSpace(expectedPluginsRoot))
                throw new InvalidOperationException("Unexpected plugin directory path.");
            if (!Directory.Exists(pluginDir)) return;

            // Real safety invariant: target must be strictly <expectedPluginsRoot>\account-switcher and contain no reparse points
            string rootAbs = Path.GetFullPath(expectedPluginsRoot);
            string rootWithSep = rootAbs.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
                ? rootAbs
                : rootAbs + Path.DirectorySeparatorChar;
            string expectedFull = Path.Combine(rootWithSep, PluginDirName);
            string fullTarget = Path.GetFullPath(pluginDir).TrimEnd(Path.DirectorySeparatorChar);
            if (!string.Equals(fullTarget, expectedFull, StringComparison.OrdinalIgnoreCase) ||
                !fullTarget.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Unexpected plugin directory path.");
            }
            if (ProfileStore.ContainsReparsePointInAncestors(fullTarget) || ProfileStore.ContainsReparsePoint(fullTarget))
            {
                throw new InvalidOperationException("Refusing to delete a symbolic link or junction plugin directory.");
            }
            Directory.Delete(fullTarget, true);
        }

        private static void WriteEmbeddedResource(string resourceName, string destPath)
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream s = asm.GetManifestResourceStream(resourceName))
            {
                if (s == null)
                    throw new InvalidOperationException("Embedded plugin resource missing: " + resourceName);

                using (var sr = new StreamReader(s, Encoding.UTF8))
                {
                    string content = sr.ReadToEnd();
                    WriteUtf8NoBomAtomic(destPath, content);
                }
            }
        }

        private static void WriteUtf8NoBomAtomic(string path, string content)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var sw = new StreamWriter(fs, new UTF8Encoding(false)))
                {
                    sw.Write(content);
                    sw.Flush();
                    fs.Flush(true);
                }
                for (int attempt = 0; ; attempt++)
                {
                    try
                    {
                        if (File.Exists(path))
                        {
                            File.Replace(tmp, path, null, true);
                        }
                        else
                        {
                            File.Move(tmp, path);
                        }
                        break;
                    }
                    catch (IOException)
                    {
                        if (attempt >= 4) throw;
                        System.Threading.Thread.Sleep(50 * (attempt + 1));
                    }
                    catch (UnauthorizedAccessException)
                    {
                        if (attempt >= 4) throw;
                        System.Threading.Thread.Sleep(50 * (attempt + 1));
                    }
                }
            }
            catch
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                throw;
            }
        }
    }
}
