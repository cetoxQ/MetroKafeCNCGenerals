using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;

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
            Config = LauncherConfig.Load(ConfigPath, this, out bool migrated);
            Log.Enabled = Config.EnableLog;
            Log.Trim(Logger.MaxLines);
            if (migrated)
            {
                try { SaveConfig(); Log.Write("Kurulum ayarları ini dosyasına aktarıldı"); }
                catch (Exception ex) { Log.Write("Ayarlar kaydedilemedi: " + ex.Message); }
            }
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
        public string RegFile => Path.Combine(Root, "MetroKafeReg.reg");
        public string HashFile => Path.Combine(Root, "MetroKafeHash.md5");

        public static Version AppVersion
        {
            get
            {
                var v = Assembly.GetExecutingAssembly().GetName().Version;
                return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
            }
        }

        public string DocumentsDir => string.IsNullOrWhiteSpace(Config?.DocumentsPath)
            ? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
            : Config.DocumentsPath.Trim();

        /// <summary>Kurulum ayarlarında kullanılabilen değişkenler (editörde de listelenir).</summary>
        public IEnumerable<(string name, string value, string desc)> Variables()
        {
            yield return (@".\", Root + @"\", "Launcher'ın bulunduğu klasör (yolun başında)");
            yield return ("%OYUN%", Root, "Launcher'ın bulunduğu klasör");
            yield return ("%BELGELER%", DocumentsDir, "Belgeler klasörü (Sistem sayfasından değiştirilebilir)");
            yield return ("%LOCALAPPDATA%", Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Yerel uygulama verileri");
            yield return ("%APPDATA%", Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Dolaşım uygulama verileri");
            yield return ("%USERPROFILE%", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Kullanıcı klasörü");
            yield return ("%PROGRAMFILES%", Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Program Files (64 bit)");
            yield return ("%PROGRAMFILES(X86)%", Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Program Files (x86)");
            yield return ("%WINDIR%", Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Windows klasörü");
        }

        /// <summary>".\" ve %DEĞİŞKEN% ifadelerini gerçek yola çevirir.</summary>
        public string Expand(string s)
        {
            if (string.IsNullOrEmpty(s)) return s ?? "";
            string r = s.Trim();
            if (r == ".") r = Root;
            else if (r.StartsWith(@".\")) r = Root + r.Substring(1);
            r = Regex.Replace(r, "%BELGELER%", _ => DocumentsDir, RegexOptions.IgnoreCase);
            r = Regex.Replace(r, "%OYUN%", _ => Root, RegexOptions.IgnoreCase);
            // 64 bit Program Files: launcher 64 bit çalıştığı için ProgramFiles zaten doğru, yine de garanti et
            r = Regex.Replace(r, "%PROGRAMFILES%", _ => Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), RegexOptions.IgnoreCase);
            return Environment.ExpandEnvironmentVariables(r);
        }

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

    /// <summary>
    /// Launcher'ın tek ayar dosyası (MetroKafeLauncher.ini).
    /// [Launcher] bölümündeki public alanlar otomatik okunup yazılır; kurulum listeleri ayrı bölümlerdedir.
    /// </summary>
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
        public bool LinkDocuments = true;
        public bool InstallPrerequisites = true;
        public bool RunCommands = true;

        // Ön gereksinim kurulum dosyaları eksikse açılışta indir; kaynak: github-resmi / github / resmi
        public bool DownloadPrereqs = true;
        public string DownloadSource = PrereqDownloader.SourceBoth;

        // Oyun ayarları
        public bool ApplyToGenerals = true;

        // Yollar
        public string DocumentsPath = "";
        public string RegOriginalRoot = @"Z:\Command and Conquer - Generals"; // yalnızca .reg aktarımında kullanılır

        // Günlük
        public bool EnableLog = true;

        // Güncelleme
        public bool AutoCheckUpdates = true;
        public string UpdateRepo = "cetoxQ/MetroKafeCNCGenerals";
        public string LastUpdateCheck = "";

        /// <summary>Registry, bağlantı, komut ve ön gereksinim listeleri.</summary>
        public SetupConfig Setup { get; set; } = new SetupConfig();

        public static LauncherConfig Load(string path, GameContext ctx, out bool migrated)
        {
            var cfg = new LauncherConfig();
            var sections = new Dictionary<string, List<KeyValuePair<string, string>>>(StringComparer.OrdinalIgnoreCase);
            if (File.Exists(path))
            {
                try { sections = IniSections.Read(path); }
                catch { /* bozuk dosyada varsayılanlarla devam */ }
            }

            if (sections.TryGetValue("Launcher", out var launcher))
            {
                var keys = new HashSet<string>(launcher.Select(kv => kv.Key), StringComparer.OrdinalIgnoreCase);
                foreach (var kv in launcher)
                {
                    var f = typeof(LauncherConfig).GetField(kv.Key, BindingFlags.Public | BindingFlags.Instance);
                    if (f == null) continue;
                    if (f.FieldType == typeof(bool)) f.SetValue(cfg, kv.Value == "1" || kv.Value.Equals("true", StringComparison.OrdinalIgnoreCase));
                    else f.SetValue(cfg, kv.Value);
                }
                // v1.1 → v1.2: CD-Key Fixer seçeneği artık genel "komutlar" seçeneği
                if (!keys.Contains("RunCommands"))
                {
                    var old = launcher.FirstOrDefault(kv => kv.Key.Equals("RunCdKeyFixer", StringComparison.OrdinalIgnoreCase));
                    if (old.Key != null) cfg.RunCommands = old.Value == "1";
                }
            }

            cfg.Setup = SetupConfig.Load(sections, ctx, cfg, out migrated);
            return cfg;
        }

        public void Save(string path)
        {
            var sb = new StringBuilder();
            sb.AppendLine("; MetroKafe Generals Launcher ayarları");
            sb.AppendLine("; Launcher içinden (Ayarlar) düzenlenmesi önerilir; elle düzenlerken satır biçimini koruyun.");
            sb.AppendLine();
            sb.AppendLine("[Launcher]");
            foreach (var f in typeof(LauncherConfig).GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                object v = f.GetValue(this);
                sb.Append(f.Name).Append('=').AppendLine(v is bool b ? (b ? "1" : "0") : Convert.ToString(v, CultureInfo.InvariantCulture));
            }
            Setup.Write(sb);
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }
    }

    /// <summary>Basit ini okuyucu: aynı anahtar bir bölümde birden çok kez geçebilir.</summary>
    static class IniSections
    {
        public static Dictionary<string, List<KeyValuePair<string, string>>> Read(string path)
        {
            var result = new Dictionary<string, List<KeyValuePair<string, string>>>(StringComparer.OrdinalIgnoreCase);
            List<KeyValuePair<string, string>> current = null;
            foreach (var raw in File.ReadAllLines(path, Encoding.UTF8))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith(";") || line.StartsWith("#")) continue;
                if (line.StartsWith("[") && line.EndsWith("]"))
                {
                    string name = line.Substring(1, line.Length - 2).Trim();
                    if (!result.TryGetValue(name, out current)) result[name] = current = new List<KeyValuePair<string, string>>();
                    continue;
                }
                int eq = line.IndexOf('=');
                if (eq <= 0 || current == null) continue;
                current.Add(new KeyValuePair<string, string>(line.Substring(0, eq).Trim(), line.Substring(eq + 1).Trim()));
            }
            return result;
        }
    }

    class Logger
    {
        public const int MaxLines = 500;
        readonly string path;
        readonly object gate = new object();
        public bool Enabled { get; set; } = true;

        public Logger(string path) { this.path = path; }

        public void Write(string message)
        {
            if (!Enabled) return;
            lock (gate)
            {
                try { File.AppendAllText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}\r\n", Encoding.UTF8); }
                catch { /* log yazılamazsa sessiz geç */ }
            }
        }

        /// <summary>Dosyayı son <paramref name="maxLines"/> satıra indirir.</summary>
        public void Trim(int maxLines)
        {
            lock (gate)
            {
                try
                {
                    if (!File.Exists(path) || new FileInfo(path).Length < maxLines * 40) return;
                    var lines = File.ReadAllLines(path, Encoding.UTF8);
                    if (lines.Length > maxLines)
                        File.WriteAllLines(path, lines.Skip(lines.Length - maxLines), new UTF8Encoding(false));
                }
                catch { }
            }
        }
    }
}
