using System;
using System.IO;
using System.Reflection;
using System.Text;

namespace AntigravitySwitcher
{
    internal static class PluginInstaller
    {
        public const string PluginDirName = "account-switcher";

        public static string GetPluginDir()
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(home, ".gemini", "config", "plugins", PluginDirName);
        }

        public static bool IsInstalled()
        {
            string manifest = Path.Combine(GetPluginDir(), "plugin.json");
            return File.Exists(manifest);
        }

        public static void Install(string switcherExePath)
        {
            if (string.IsNullOrWhiteSpace(switcherExePath) || !File.Exists(switcherExePath))
                throw new FileNotFoundException(I18n.T("فایل اجرایی Antigravity Switcher.exe پیدا نشد.", "Antigravity Switcher.exe was not found."));

            string pluginDir = GetPluginDir();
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

            // 2. Write mcp_config.json with forward-slashed full path to mcp_server.js
            string mcpServerPath = Path.Combine(pluginDir, "mcp_server.js").Replace('\\', '/');
            string mcpConfigJson = "{\n" +
                "  \"mcpServers\": {\n" +
                "    \"account-switcher\": {\n" +
                "      \"command\": \"node\",\n" +
                "      \"args\": [\n" +
                "        \"" + EscapeJsonString(mcpServerPath) + "\"\n" +
                "      ]\n" +
                "    }\n" +
                "  }\n" +
                "}\n";
            WriteUtf8NoBomAtomic(Path.Combine(pluginDir, "mcp_config.json"), mcpConfigJson);

            // 3. Write launcher-config.json pointing to this standalone .exe
            string exeNormalized = Path.GetFullPath(switcherExePath);
            string launcherCfg = "{\n" +
                "  \"switcherExePath\": \"" + EscapeJsonString(exeNormalized) + "\"\n" +
                "}\n";
            WriteUtf8NoBomAtomic(Path.Combine(pluginDir, "launcher-config.json"), launcherCfg);
        }

        public static void Uninstall()
        {
            string pluginDir = GetPluginDir();
            if (!Directory.Exists(pluginDir)) return;

            // Safety check: only delete the exact global plugin directory
            string fullTarget = Path.GetFullPath(pluginDir).TrimEnd(Path.DirectorySeparatorChar);
            string expectedFull = Path.GetFullPath(GetPluginDir()).TrimEnd(Path.DirectorySeparatorChar);
            if (!string.Equals(fullTarget, expectedFull, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Unexpected plugin directory path.");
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

        private static string EscapeJsonString(string value)
        {
            return (value ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");
        }
    }
}
