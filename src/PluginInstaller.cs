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
            return GetPluginDirForHome(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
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

            string assetsDir = Path.Combine(pluginDir, "assets");
            string skillDir = Path.Combine(pluginDir, "skills", "account-switcher");

            Directory.CreateDirectory(pluginDir);
            Directory.CreateDirectory(assetsDir);
            Directory.CreateDirectory(skillDir);

            // 1. Copy embedded plugin resources (standalone even if .exe is moved)
            WriteEmbeddedResource("plugin.plugin.json", Path.Combine(pluginDir, "plugin.json"));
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
            string exeNormalized = Path.GetFullPath(switcherExePath);
            string launcherCfg = "{\n" +
                "  \"switcherExePath\": " + serializer.Serialize(exeNormalized) + "\n" +
                "}\n";
            WriteUtf8NoBomAtomic(Path.Combine(pluginDir, "launcher-config.json"), launcherCfg);
        }

        public static void Uninstall()
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            UninstallFrom(GetPluginDirForHome(home), Path.Combine(home, ".gemini", "config", "plugins"));
        }

        public static void UninstallFrom(string pluginDir, string expectedPluginsRoot)
        {
            if (string.IsNullOrWhiteSpace(pluginDir) || string.IsNullOrWhiteSpace(expectedPluginsRoot))
                throw new InvalidOperationException("Unexpected plugin directory path.");
            if (!Directory.Exists(pluginDir)) return;

            // Real safety invariant: target must be strictly <expectedPluginsRoot>\account-switcher and not a reparse point
            string fullRoot = Path.GetFullPath(expectedPluginsRoot).TrimEnd(Path.DirectorySeparatorChar);
            string expectedFull = Path.Combine(fullRoot, PluginDirName);
            string fullTarget = Path.GetFullPath(pluginDir).TrimEnd(Path.DirectorySeparatorChar);
            if (!string.Equals(fullTarget, expectedFull, StringComparison.OrdinalIgnoreCase) ||
                !fullTarget.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Unexpected plugin directory path.");
            }
            FileAttributes attrs = File.GetAttributes(fullTarget);
            if ((attrs & FileAttributes.ReparsePoint) != 0)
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
                File.WriteAllText(tmp, content, new UTF8Encoding(false));
                if (File.Exists(path))
                {
                    File.Replace(tmp, path, null, true);
                }
                else
                {
                    File.Move(tmp, path);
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
