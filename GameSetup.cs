using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.Win32;

namespace MetroKafe.GeneralsLauncher
{
    /// <summary>
    /// Eski MetroKafeLauncherLan/CnCOnline/GOnline.bat dosyalarının yaptığı her şey. Ne yapılacağı
    /// MetroKafeLauncher.ini'deki listelerden (SetupConfig) gelir: registry, klasör bağlantıları,
    /// ön gereksinimler, komutlar; ardından oyun başlatılır.
    /// </summary>
    class GameSetup
    {
        readonly GameContext ctx;
        readonly Action<string> report;
        readonly CancellationToken cancel;
        LauncherConfig Cfg => ctx.Config;
        SetupConfig Setup => ctx.Config.Setup;

        const int MaxBackups = 3;

        public GameSetup(GameContext ctx, Action<string> report = null, CancellationToken cancel = default)
        {
            this.ctx = ctx;
            this.report = report ?? (_ => { });
            this.cancel = cancel;
        }

        void Status(string text)
        {
            ctx.Log.Write(text);
            report(text);
        }

        // ------------------------------------------------------------------ akış

        public void Prepare(PlayMode mode)
        {
            var m = Modes.Of(mode);
            ctx.Log.Write($"=== {mode} hazırlanıyor ({ctx.Root}) ===");
            if (Cfg.ApplyRegistry) Step("Registry kayıtları yazılıyor", () => ApplyRegistry(m));
            if (Cfg.LinkDocuments) Step("Klasör bağlantıları kuruluyor", () => ApplyLinks(m));
            if (Cfg.InstallPrerequisites) Step("Ön gereksinimler kontrol ediliyor", () => InstallPrerequisites(m));
            if (Cfg.RunCommands) RunCommands(m, includeBackground: true);
        }

        /// <summary>"Kurulumu şimdi uygula": tüm modların registry, bağlantı ve kurulum komutları (arka plan programları hariç).</summary>
        public void PrepareAll()
        {
            Step("Registry kayıtları yazılıyor", () => ApplyRegistry(ModeMask.All));
            Step("Klasör bağlantıları kuruluyor", () => ApplyLinks(ModeMask.All));
            RunCommands(ModeMask.All, includeBackground: false);
        }

        void Step(string title, Action action)
        {
            cancel.ThrowIfCancellationRequested();
            Status(title + "...");
            try { action(); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { Status($"UYARI: {title} başarısız - {ex.Message}"); }
        }

        /// <summary>Bu klasörden çalışan oyun süreci (generals.exe, game.dat, genonline...) varsa döndürür.</summary>
        public Process FindRunningGame()
        {
            int self = Process.GetCurrentProcess().Id;
            string prefix = ctx.Root + "\\";
            foreach (var p in Process.GetProcesses())
            {
                if (p.Id == self) continue;
                try
                {
                    string file = p.MainModule?.FileName;
                    if (file != null && file.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                        !file.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) &&
                        !Path.GetFileName(file).StartsWith("MetroKafe", StringComparison.OrdinalIgnoreCase))
                        return p;
                }
                catch { /* erişilemeyen sistem süreçleri */ }
            }
            return null;
        }

        public void Launch(PlayMode mode)
        {
            cancel.ThrowIfCancellationRequested();
            string exe = mode == PlayMode.GenOnline ? ctx.GenOnlineExe : ctx.ZhExe;
            if (!File.Exists(exe)) throw new FileNotFoundException("Oyun dosyası bulunamadı:\n" + exe);

            string args = mode == PlayMode.GenOnline ? "" : BuildGameArgs(Cfg);
            Status("Oyun başlatılıyor " + args);
            Process.Start(new ProcessStartInfo(exe, args)
            {
                WorkingDirectory = Path.GetDirectoryName(exe),
                UseShellExecute = true
            });
        }

        public static string BuildGameArgs(LauncherConfig cfg)
        {
            var a = new List<string>();
            if (cfg.QuickStart) a.Add("-quickstart");
            if (cfg.Windowed) a.Add("-win");
            if (cfg.NoShellMap) a.Add("-noshellmap");
            if (!string.IsNullOrWhiteSpace(cfg.ExtraArgs)) a.Add(cfg.ExtraArgs.Trim());
            return string.Join(" ", a);
        }

        // ------------------------------------------------------------------ registry

        static RegistryKey OpenHive(string hive)
        {
            var h = hive.Equals("HKCU", StringComparison.OrdinalIgnoreCase) || hive.Equals("HKEY_CURRENT_USER", StringComparison.OrdinalIgnoreCase)
                ? RegistryHive.CurrentUser : RegistryHive.LocalMachine;
            // Anahtar yolları .reg dosyasındaki gibi açık yazılır (WOW6432Node dahil), bu yüzden 64 bit görünüm
            return RegistryKey.OpenBaseKey(h, Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default);
        }

        static string ValueName(RegEntry e) => e.Name == "@" ? "" : e.Name;

        object ExpectedValue(RegEntry e, out RegistryValueKind kind)
        {
            switch ((e.Type ?? "SZ").ToUpperInvariant())
            {
                case "DWORD":
                    kind = RegistryValueKind.DWord;
                    return unchecked((int)ParseDword(e.Value));
                case "EXPAND_SZ":
                    kind = RegistryValueKind.ExpandString;
                    return ctx.Expand(e.Value);
                default:
                    kind = RegistryValueKind.String;
                    return ctx.Expand(e.Value);
            }
        }

        static uint ParseDword(string s)
        {
            s = (s ?? "").Trim();
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                return uint.Parse(s.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return uint.Parse(s, CultureInfo.InvariantCulture);
        }

        public void ApplyRegistry(ModeMask mode)
        {
            int ok = 0;
            foreach (var e in Setup.Registry.Where(e => (e.Modes & mode) != 0))
            {
                cancel.ThrowIfCancellationRequested();
                try
                {
                    object v = ExpectedValue(e, out var kind);
                    using (var hive = OpenHive(e.Hive))
                    using (var k = hive.CreateSubKey(e.Key))
                        k.SetValue(ValueName(e), v, kind);
                    ok++;
                }
                catch (Exception ex) { Status($"UYARI: registry yazılamadı ({e.Key}\\{e.Name}) - {ex.Message}"); }
            }
            ctx.Log.Write($"Registry: {ok} değer yazıldı");
        }

        /// <summary>true = beklenen değerde, false = farklı/eksik, null = okunamadı/geçersiz.</summary>
        public bool? RegistryStatus(RegEntry e)
        {
            try
            {
                object expected = ExpectedValue(e, out var kind);
                using (var hive = OpenHive(e.Hive))
                using (var k = hive.OpenSubKey(e.Key))
                {
                    object actual = k?.GetValue(ValueName(e), null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                    if (actual == null) return false;
                    if (kind == RegistryValueKind.DWord) return Convert.ToInt32(actual) == (int)expected;
                    return string.Equals(Convert.ToString(actual), (string)expected, StringComparison.OrdinalIgnoreCase);
                }
            }
            catch { return null; }
        }

        // ------------------------------------------------------------------ klasör bağlantıları

        public void ApplyLinks(ModeMask mode)
        {
            foreach (var e in Setup.Links.Where(e => (e.Modes & mode) != 0))
            {
                cancel.ThrowIfCancellationRequested();
                try { MakeJunction(ctx.Expand(e.Link), ctx.Expand(e.Target)); }
                catch (Exception ex) { Status($"UYARI: bağlantı kurulamadı ({e.Link}) - {ex.Message}"); }
            }
        }

        public bool LinkStatus(LinkEntry e)
        {
            string link = ctx.Expand(e.Link), target = ctx.Expand(e.Target);
            return IsJunction(link) && SamePath(Junction.GetTarget(link), target);
        }

        static bool SamePath(string a, string b) =>
            a != null && b != null && string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

        public static bool IsJunction(string path) =>
            Directory.Exists(path) && new DirectoryInfo(path).Attributes.HasFlag(FileAttributes.ReparsePoint);

        void MakeJunction(string link, string target)
        {
            if (string.IsNullOrWhiteSpace(link) || string.IsNullOrWhiteSpace(target)) return;
            if (!Directory.Exists(target)) { Status("Hedef klasör yok, atlanıyor: " + target); return; }

            if (Directory.Exists(link))
            {
                if (IsJunction(link))
                {
                    if (SamePath(Junction.GetTarget(link), target)) return; // zaten doğru
                    Directory.Delete(link); // yalnızca bağlantıyı siler, hedefe dokunmaz
                }
                else
                {
                    // Gerçek klasör varsa silmek yerine yedekle
                    string backup = link + ".backup-" + DateTime.Now.ToString("yyyy.MM.dd-HH-mm-ss");
                    Directory.Move(link, backup);
                    Status("Mevcut klasör yedeklendi: " + Path.GetFileName(backup));
                    PruneBackups(link);
                }
            }

            Directory.CreateDirectory(Path.GetDirectoryName(link));
            int code = RunHidden("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"", 15000);
            if (code != 0 || !Directory.Exists(link)) throw new IOException("Bağlantı oluşturulamadı: " + link);
        }

        // Yalnızca son MaxBackups yedeği tut; tarih damgası ada gömülü olduğu için ada göre sıralamak yeterli
        void PruneBackups(string link)
        {
            var old = Directory.GetDirectories(Path.GetDirectoryName(link), Path.GetFileName(link) + ".backup-*")
                .OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase)
                .Skip(MaxBackups);
            foreach (var dir in old)
            {
                try
                {
                    if (IsJunction(dir)) Directory.Delete(dir);
                    else Directory.Delete(dir, true);
                    ctx.Log.Write("Eski yedek silindi: " + dir);
                }
                catch (Exception ex) { ctx.Log.Write("Yedek silinemedi: " + dir + " - " + ex.Message); }
            }
        }

        // ------------------------------------------------------------------ ön gereksinimler

        public bool PrereqInstalled(PrereqEntry e)
        {
            try
            {
                switch ((e.CheckType ?? "").ToLowerInvariant())
                {
                    case PrereqEntry.CheckAlways: return false;
                    case PrereqEntry.CheckFile: return PathExists(ctx.Expand(e.CheckValue), file: true);
                    case PrereqEntry.CheckRegistry: return RegistryCheck(e.CheckValue);
                    case PrereqEntry.CheckVersion: return VersionCheck(e);
                    default: return PathExists(ctx.Expand(e.CheckValue), file: false);
                }
            }
            catch { return false; }
        }

        // Son parçada * / ? joker karakteri olabilir (örn. ...\Microsoft.WindowsDesktop.App\9.0.*)
        static bool PathExists(string path, bool file)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            string name = Path.GetFileName(path.TrimEnd('\\'));
            if (name.IndexOfAny(new[] { '*', '?' }) < 0) return file ? File.Exists(path) : Directory.Exists(path);
            string dir = Path.GetDirectoryName(path.TrimEnd('\\'));
            if (!Directory.Exists(dir)) return false;
            return file ? Directory.GetFiles(dir, name).Length > 0 : Directory.GetDirectories(dir, name).Length > 0;
        }

        // Biçim: HKLM\Anahtar\DeğerAdı=beklenen  (beklenen yoksa değerin varlığı yeterli)
        bool RegistryCheck(string spec)
        {
            if (string.IsNullOrWhiteSpace(spec)) return false;
            string expected = null;
            int eq = spec.IndexOf('=');
            if (eq >= 0) { expected = spec.Substring(eq + 1).Trim(); spec = spec.Substring(0, eq).Trim(); }
            int first = spec.IndexOf('\\'), last = spec.LastIndexOf('\\');
            if (first < 0 || last <= first) return false;
            string hive = spec.Substring(0, first), key = spec.Substring(first + 1, last - first - 1), name = spec.Substring(last + 1);
            using (var h = OpenHive(hive))
            using (var k = h.OpenSubKey(key))
            {
                object v = k?.GetValue(name == "@" ? "" : name);
                if (v == null) return false;
                return expected == null || string.Equals(Convert.ToString(v, CultureInfo.InvariantCulture), ctx.Expand(expected), StringComparison.OrdinalIgnoreCase);
            }
        }

        // Kurulu sürüm (registry değeri ya da dosya sürümü) kurulum dosyasının sürümünden eski değilse kurulu sayılır.
        // Kurulum dosyası yoksa ya da sürümü okunamıyorsa kurulu sürümün var olması yeterli.
        bool VersionCheck(PrereqEntry e)
        {
            Version installed = InstalledVersion(e.CheckValue);
            if (installed == null) return false;
            string file = ctx.Expand(e.File);
            Version offered = File.Exists(file) ? ParseVersion(FileVersionInfo.GetVersionInfo(file).ProductVersion) : null;
            return offered == null || installed >= offered;
        }

        public Version InstalledVersion(string spec)
        {
            if (string.IsNullOrWhiteSpace(spec)) return null;
            if (!spec.StartsWith("HK", StringComparison.OrdinalIgnoreCase))
            {
                string path = ctx.Expand(spec);
                return File.Exists(path) ? ParseVersion(FileVersionInfo.GetVersionInfo(path).ProductVersion) : null;
            }
            int first = spec.IndexOf('\\'), last = spec.LastIndexOf('\\');
            if (first < 0 || last <= first) return null;
            using (var h = OpenHive(spec.Substring(0, first)))
            using (var k = h.OpenSubKey(spec.Substring(first + 1, last - first - 1)))
            {
                string name = spec.Substring(last + 1);
                return ParseVersion(Convert.ToString(k?.GetValue(name == "@" ? "" : name), CultureInfo.InvariantCulture));
            }
        }

        // "v14.51.36247.00", "14.52.37025.0", "10.0.10 (abc)" → Version
        static Version ParseVersion(string s)
        {
            var m = System.Text.RegularExpressions.Regex.Match(s ?? "", @"\d+(\.\d+){1,3}");
            return m.Success && Version.TryParse(m.Value, out var v) ? v : null;
        }

        public void InstallPrerequisites(ModeMask mode)
        {
            foreach (var p in Setup.Prerequisites.Where(p => (p.Modes & mode) != 0))
            {
                cancel.ThrowIfCancellationRequested();
                if (PrereqInstalled(p)) { ctx.Log.Write(p.Name + " zaten kurulu, atlandı"); continue; }
                string file = ctx.Expand(p.File);
                if (!File.Exists(file) && Cfg.DownloadPrereqs && PrereqDownloader.HasSource(ctx, p))
                {
                    string err = PrereqDownloader.Instance.Download(ctx, p, cancel, report); // ilerleme yalnızca ekrana; sonuç günlüğe
                    if (err != null) { Status($"UYARI: {p.Name} indirilemedi ({err})"); continue; }
                }
                if (!File.Exists(file)) { Status($"UYARI: {p.Name} kurulum dosyası yok ({p.File})"); continue; }
                Status(p.Name + " kuruluyor (birkaç dakika sürebilir)...");
                int code = RunHidden(file, ctx.Expand(p.Args), 10 * 60 * 1000);
                if (code == 0 || code == 1638 || code == 3010) Status(p.Name + " kuruldu");
                else Status($"UYARI: {p.Name} kurulumu hata kodu {code}");
            }
        }

        // ------------------------------------------------------------------ komutlar

        /// <param name="includeBackground">false ise beklenmeyen (arka planda açık kalan) programlar çalıştırılmaz.</param>
        public void RunCommands(ModeMask mode, bool includeBackground)
        {
            foreach (var c in Setup.Commands.Where(c => (c.Modes & mode) != 0 && (c.Wait || includeBackground)))
                Step(c.Name, () => RunCommand(c));
        }

        void RunCommand(CommandEntry c)
        {
            string file = ctx.Expand(c.File);
            if (!File.Exists(file)) { Status($"UYARI: {c.Name} bulunamadı ({c.File})"); return; }
            string args = ctx.Expand(c.Args);

            if (c.Wait)
            {
                int code = RunHidden(file, args, 60000);
                if (code != 0) ctx.Log.Write($"{c.Name} çıkış kodu: {code}");
            }
            else
            {
                if (IsRunning(file)) return; // zaten açık
                Process.Start(new ProcessStartInfo(file, args) { WorkingDirectory = Path.GetDirectoryName(file), UseShellExecute = true });
            }

            for (int i = 0; i < c.Delay * 4; i++)
            {
                cancel.ThrowIfCancellationRequested();
                Thread.Sleep(250);
            }
        }

        static bool IsRunning(string file)
        {
            foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(file)))
            {
                try { if (string.Equals(p.MainModule?.FileName, file, StringComparison.OrdinalIgnoreCase)) return true; }
                catch { return true; } // yolu okunamıyorsa aynı adlı süreç var kabul et
            }
            return false;
        }

        // ------------------------------------------------------------------ geri alma

        /// <summary>Listedeki bağlantıları ve registry değerlerini kaldırır. Hedef klasörlere ve kurulumlara dokunmaz.</summary>
        public void Undo()
        {
            foreach (var e in Setup.Links)
            {
                string link = ctx.Expand(e.Link);
                try
                {
                    if (IsJunction(link)) { Directory.Delete(link); Status("Bağlantı kaldırıldı: " + link); }
                }
                catch (Exception ex) { Status($"UYARI: {link} kaldırılamadı - {ex.Message}"); }
            }

            foreach (var e in Setup.Registry)
            {
                try
                {
                    using (var hive = OpenHive(e.Hive))
                    {
                        using (var k = hive.OpenSubKey(e.Key, writable: true))
                            k?.DeleteValue(ValueName(e), throwOnMissingValue: false);
                        DeleteEmptyKeys(hive, e.Key);
                    }
                }
                catch (Exception ex) { Status($"UYARI: {e.Key}\\{e.Name} silinemedi - {ex.Message}"); }
            }
            Status("Kurulum geri alındı");
        }

        // Değeri ve alt anahtarı kalmayan anahtarları yukarı doğru siler (SOFTWARE ve WOW6432Node'a kadar)
        static void DeleteEmptyKeys(RegistryKey hive, string key)
        {
            string path = key;
            while (path.Count(ch => ch == '\\') >= 2)
            {
                string leaf = path.Substring(path.LastIndexOf('\\') + 1);
                if (leaf.Equals("WOW6432Node", StringComparison.OrdinalIgnoreCase)) break;
                using (var k = hive.OpenSubKey(path))
                {
                    if (k == null) { path = path.Substring(0, path.LastIndexOf('\\')); continue; }
                    if (k.ValueCount > 0 || k.SubKeyCount > 0) break;
                }
                hive.DeleteSubKey(path, throwOnMissingSubKey: false);
                path = path.Substring(0, path.LastIndexOf('\\'));
            }
        }

        // ------------------------------------------------------------------ araçlar

        public void AddDefenderExclusion()
        {
            string p = ctx.Root.Replace("'", "''");
            RunHidden("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -Command \"Add-MpPreference -ExclusionPath '{p}'\"", 60000);
        }

        public string CreateDesktopShortcut()
        {
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            string lnkPath = Path.Combine(desktop, ctx.GameName + ".lnk");
            string exe = System.Windows.Forms.Application.ExecutablePath;
            string icon = Path.Combine(ctx.Root, "ico.ico");

            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic lnk = shell.CreateShortcut(lnkPath);
            lnk.TargetPath = exe;
            lnk.WorkingDirectory = Path.GetDirectoryName(exe);
            lnk.IconLocation = File.Exists(icon) ? icon : exe;
            lnk.Save();
            return lnkPath;
        }

        // ------------------------------------------------------------------ yardımcı

        /// <summary>Süreci gizli çalıştırır; iptal edilirse beklemeyi bırakır (kurulumu yarıda öldürmez).</summary>
        int RunHidden(string file, string args, int timeoutMs)
        {
            var psi = new ProcessStartInfo(file, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(file.Contains("\\") ? file : Environment.SystemDirectory + "\\" + file))
            };
            using (var p = Process.Start(psi))
            {
                var sw = Stopwatch.StartNew();
                while (!p.WaitForExit(250))
                {
                    cancel.ThrowIfCancellationRequested();
                    if (sw.ElapsedMilliseconds > timeoutMs) return -1;
                }
                return p.ExitCode;
            }
        }
    }
}
