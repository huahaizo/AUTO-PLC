using System;
using System.IO;
using System.Web.Script.Serialization;

namespace AUTO_PLC
{
    internal sealed class AutoPlcSettings
    {
        public string ApiKey { get; set; }
        public string BaseUrl { get; set; }
        public string Model { get; set; }
        public string ProjectPath { get; set; }
        public string OutputFolder { get; set; }
        public string ChatFolder { get; set; }
        public string TiaPortalVersion { get; set; }
        public string TiaPortalInstallDir { get; set; }
        public string TiaPortalPublicApiDir { get; set; }
        public bool StartTiaWithUserInterface { get; set; }

        public AutoPlcSettings()
        {
            BaseUrl = "https://api.deepseek.com";
            Model = "deepseek-v4-pro";
            OutputFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AUTO-PLC");
            ChatFolder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ChatDatabases");
            TiaPortalVersion = "V17";
            TiaPortalInstallDir = string.Empty;
            TiaPortalPublicApiDir = GetDefaultTiaPortalPublicApiDir(TiaPortalVersion);
            StartTiaWithUserInterface = true;
        }

        public static string SettingsPath
        {
            get
            {
                return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "AutoPlcSettings.json");
            }
        }

        public static AutoPlcSettings Load()
        {
            if (!File.Exists(SettingsPath))
            {
                return new AutoPlcSettings();
            }

            var serializer = new JavaScriptSerializer();
            string json = File.ReadAllText(SettingsPath);
            var settings = serializer.Deserialize<AutoPlcSettings>(json);
            settings = settings ?? new AutoPlcSettings();
            if (string.IsNullOrWhiteSpace(settings.OutputFolder))
            {
                settings.OutputFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AUTO-PLC");
            }

            if (string.IsNullOrWhiteSpace(settings.ChatFolder))
            {
                settings.ChatFolder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ChatDatabases");
            }

            settings.EnsureTiaPortalDefaults();
            return settings;
        }

        public void Save()
        {
            EnsureTiaPortalDefaults();
            if (!string.IsNullOrWhiteSpace(OutputFolder))
            {
                Directory.CreateDirectory(OutputFolder);
            }

            if (!string.IsNullOrWhiteSpace(ChatFolder))
            {
                Directory.CreateDirectory(ChatFolder);
            }

            var serializer = new JavaScriptSerializer();
            string json = serializer.Serialize(this);
            File.WriteAllText(SettingsPath, json);
        }

        public void EnsureTiaPortalDefaults()
        {
            if (string.IsNullOrWhiteSpace(TiaPortalVersion))
            {
                TiaPortalVersion = "V17";
            }

            TiaPortalVersion = NormalizeTiaPortalVersion(TiaPortalVersion);
            TiaPortalPublicApiDir = NormalizeTiaPortalPublicApiDir(TiaPortalVersion, TiaPortalPublicApiDir);
        }

        public static string NormalizeTiaPortalVersion(string version)
        {
            string value = string.IsNullOrWhiteSpace(version) ? "V17" : version.Trim().ToUpperInvariant();
            if (!value.StartsWith("V", StringComparison.OrdinalIgnoreCase))
            {
                value = "V" + value;
            }

            return value;
        }

        public static string GetDefaultTiaPortalInstallDir(string version)
        {
            version = NormalizeTiaPortalVersion(version);
            return Path.Combine(
                GetProgramFiles64(),
                "Siemens",
                "Automation",
                "Portal " + version);
        }

        public static string GetDefaultTiaPortalPublicApiDir(string version, string installDir)
        {
            version = NormalizeTiaPortalVersion(version);
            if (string.IsNullOrWhiteSpace(installDir))
            {
                installDir = GetDefaultTiaPortalInstallDir(version);
            }

            return Path.Combine(installDir, "PublicAPI", version);
        }

        public static string GetDefaultTiaPortalPublicApiDir(string version)
        {
            return GetDefaultTiaPortalPublicApiDir(version, GetDefaultTiaPortalInstallDir(version));
        }

        public static string NormalizeTiaPortalPublicApiDir(string version, string publicApiDir)
        {
            version = NormalizeTiaPortalVersion(version);
            if (string.IsNullOrWhiteSpace(publicApiDir))
            {
                return GetDefaultTiaPortalPublicApiDir(version);
            }

            string value = publicApiDir.Trim();
            string directDll = Path.Combine(value, "Siemens.Engineering.dll");
            if (File.Exists(directDll))
            {
                return value;
            }

            string versionDir = Path.Combine(value, version);
            string versionDll = Path.Combine(versionDir, "Siemens.Engineering.dll");
            if (File.Exists(versionDll) ||
                string.Equals(Path.GetFileName(value.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)), "PublicAPI", StringComparison.OrdinalIgnoreCase))
            {
                return versionDir;
            }

            return value;
        }

        private static string GetProgramFiles64()
        {
            string programW6432 = Environment.GetEnvironmentVariable("ProgramW6432");
            if (!string.IsNullOrWhiteSpace(programW6432))
            {
                return programW6432;
            }

            string programFiles = Environment.GetEnvironmentVariable("ProgramFiles");
            if (!string.IsNullOrWhiteSpace(programFiles))
            {
                return programFiles;
            }

            return Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        }
    }
}
