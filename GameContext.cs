using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security.Principal;
using System.Text;

namespace MetroKafe.GeneralsLauncher
{
    enum PlayMode { Lan, CncOnline, GenOnline }

    /// <summary>Oyun klasörüne bağlı tüm yollar ve ayarlar.</summary>
    class GameContext
    {
        public const string GenDataName = "Command and Conquer Generals Data";
        public const string ZhDataName = "Command and Conquer Generals Zero Hour Data";

        public string Root { get; }
        public LauncherConfig Config { get; }
        public Logger Log { get; }

        public GameContext(string root)
        {
            Root = Path.GetFullPath(root).TrimEnd('\\');
            Log = new Logger(Path.Combine(Root, "MetroKafeLauncher.log"));
            Config = LauncherConfig.Load(ConfigPath);
        }

        public string ConfigPath => Path.Combine(Root, "MetroKafeLauncher.ini");
        public string GameName => Path.GetFileName(Root);
        public string ZhDir => Path.Combine(Root, "Command and Conquer Generals Zero Hour");
        public string GenDir => Path.Combine(Root, "Command and Conquer Generals");
        public string ZhExe => Path.Combine(ZhDir, "generals.exe");
        public string GenOnlineExe => Path.Combine(Root, "genonline", "genonline_launcher.exe");
        public string GamePathDir => Path.Combine(Root, "gamepath");
        public string ZhDataSource => Path.Combine(GamePathDir, ZhDataName);
        public string GenDataSource => Path.Combine(GamePathDir, GenDataName);
        public string ZhOptionsIni => Path.Combine(ZhDataSource, "Options.ini");
        public string GenOptionsIni => Path.Combine(GenDataSource, "Options.ini");
        public string ZhNetworkIni => Path.Combine(ZhDataSource, "Network.ini");

        public static Version AppVersion
        {
            get
            {
                var v = Assembly.GetExecutingAssembly().GetName().Version;
                return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
            }
        }
        public string CdKeyFixer => Path.Combine(Root, "fix", "CDKeyFixer.exe");
        public string RegFile => Path.Combine(Root, "MetroKafeReg.reg");
        public string HashFile => Path.Combine(Root, "MetroKafeHash.md5");

        public string DocumentsDir => string.IsNullOrWhiteSpace(Config.DocumentsPath)
            ? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
            : Config.DocumentsPath.Trim();

        public static bool IsAdmin
        {
            get
            {
                using (var id = WindowsIdentity.GetCurrent())
                    return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
            }
        }

        public void SaveConfig() => Config.Save(ConfigPath);
    }

    /// <summary>Launcher'ın kendi ayarları (MetroKafeLauncher.ini). Public alanlar otomatik okunup yazılır.</summary>
    class LauncherConfig
    {
        // Başlatma
        public bool QuickStart = false;
        public bool Windowed = false;
        public bool NoShellMap = false;
        public string ExtraArgs = "";
        public bool CloseAfterLaunch = true;

        // Hazırlık adımları
        public bool ApplyRegistry = true;
        public bool RunCdKeyFixer = true;
        public bool LinkDocuments = true;
        public bool InstallPrerequisites = true;
        public bool UseRadmin = true;

        // Oyun ayarları
        public bool ApplyToGenerals = true;

        // Yollar
        public string DocumentsPath = "";
        public string RegOriginalRoot = @"Z:\Command and Conquer - Generals";

        // Güncelleme
        public bool AutoCheckUpdates = true;
        public string UpdateRepo = "cetoxQ/MetroKafeCNCGenerals";
        public string LastUpdateCheck = "";

        public static LauncherConfig Load(string path)
        {
            var cfg = new LauncherConfig();
            if (!File.Exists(path)) return cfg;
            try
            {
                foreach (var raw in File.ReadAllLines(path, Encoding.UTF8))
                {
                    int eq = raw.IndexOf('=');
                    if (eq <= 0 || raw.TrimStart().StartsWith(";") || raw.TrimStart().StartsWith("[")) continue;
                    var f = typeof(LauncherConfig).GetField(raw.Substring(0, eq).Trim(), BindingFlags.Public | BindingFlags.Instance);
                    if (f == null) continue;
                    string v = raw.Substring(eq + 1).Trim();
                    if (f.FieldType == typeof(bool)) f.SetValue(cfg, v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase));
                    else f.SetValue(cfg, v);
                }
            }
            catch { /* bozuk dosyada varsayılanlarla devam */ }
            return cfg;
        }

        public void Save(string path)
        {
            var sb = new StringBuilder();
            sb.AppendLine("; MetroKafe Generals Launcher ayarları - launcher içinden düzenleyin");
            sb.AppendLine("[Launcher]");
            foreach (var f in typeof(LauncherConfig).GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                object v = f.GetValue(this);
                sb.Append(f.Name).Append('=').AppendLine(v is bool b ? (b ? "1" : "0") : Convert.ToString(v, CultureInfo.InvariantCulture));
            }
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }
    }

    class Logger
    {
        readonly string path;
        readonly object gate = new object();
        public Logger(string path) { this.path = path; }

        public void Write(string message)
        {
            lock (gate)
            {
                try { File.AppendAllText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}\r\n", Encoding.UTF8); }
                catch { /* log yazılamazsa sessiz geç */ }
            }
        }
    }
}
