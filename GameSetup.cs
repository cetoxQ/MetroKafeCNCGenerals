using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace MetroKafe.GeneralsLauncher
{
    /// <summary>
    /// Eski MetroKafeLauncherLan/CnCOnline/GOnline.bat dosyalarının yaptığı her şey:
    /// registry, CD-Key fix, Belgeler bağlantıları, ön gereksinimler, Radmin VPN ve oyunu başlatma.
    /// </summary>
    class GameSetup
    {
        readonly GameContext ctx;
        readonly Action<string> report;
        readonly CancellationToken cancel;
        LauncherConfig Cfg => ctx.Config;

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
            ctx.Log.Write($"=== {mode} hazırlanıyor ({ctx.Root}) ===");
            if (Cfg.ApplyRegistry) Step("Registry kayıtları yazılıyor", ApplyRegistry);
            if (Cfg.RunCdKeyFixer) Step("CD-Key düzeltiliyor", RunCdKeyFixer);
            if (Cfg.LinkDocuments) Step("Belgeler bağlantıları kuruluyor", LinkDocuments);
            if (mode == PlayMode.GenOnline)
            {
                Step("GenOnline verisi bağlanıyor", LinkGenOnline);
                if (Cfg.InstallPrerequisites) Step("Ön gereksinimler kontrol ediliyor", InstallPrerequisites);
            }
            if (mode == PlayMode.CncOnline && Cfg.UseRadmin) Step("Radmin VPN hazırlanıyor", StartRadmin);
        }

        public void PrepareAll()
        {
            Prepare(PlayMode.Lan);
            Step("GenOnline verisi bağlanıyor", LinkGenOnline);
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

        const string ZhKey = @"SOFTWARE\Electronic Arts\EA Games\Command and Conquer Generals Zero Hour";
        const string GenKey = @"SOFTWARE\Electronic Arts\EA Games\Generals";

        public void ApplyRegistry()
        {
            // 1) MetroKafeReg.reg içindeki eski kök yolu bu klasörle değiştirip içe aktar (CD-Key'ler dahil)
            if (File.Exists(ctx.RegFile) && !string.IsNullOrWhiteSpace(Cfg.RegOriginalRoot))
            {
                string text = File.ReadAllText(ctx.RegFile);
                string from = Cfg.RegOriginalRoot.TrimEnd('\\').Replace(@"\", @"\\");
                string to = ctx.Root.Replace(@"\", @"\\");
                text = Regex.Replace(text, Regex.Escape(from), to.Replace("$", "$$"), RegexOptions.IgnoreCase);

                string tmp = Path.Combine(Path.GetTempPath(), "MetroKafeReg_" + Guid.NewGuid().ToString("N") + ".reg");
                File.WriteAllText(tmp, text, Encoding.Unicode);
                try
                {
                    int code = RunHidden("reg.exe", $"import \"{tmp}\"", 30000);
                    if (code != 0) ctx.Log.Write("reg import çıkış kodu: " + code);
                }
                finally { TryDelete(tmp); }
            }

            // 2) Asıl önemli değerleri doğrudan yaz (reg dosyası yoksa/eskiyse de oyun çalışsın)
            using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32))
            {
                using (var k = hklm.CreateSubKey(ZhKey))
                {
                    k.SetValue("InstallPath", ctx.ZhDir + "\\");
                    SetIfMissing(k, "Language", "english");
                    SetIfMissing(k, "UserDataLeafName", GameContext.ZhDataName);
                    SetIfMissing(k, "Version", 0x00010004, RegistryValueKind.DWord);
                    SetIfMissing(k, "MapPackVersion", 0x00010000, RegistryValueKind.DWord);
                }
                if (Directory.Exists(ctx.GenDir))
                {
                    using (var k = hklm.CreateSubKey(GenKey))
                    {
                        k.SetValue("InstallPath", ctx.GenDir + "\\");
                        SetIfMissing(k, "Language", "english");
                        SetIfMissing(k, "Version", 0x00010008, RegistryValueKind.DWord);
                        SetIfMissing(k, "MapPackVersion", 0x00010000, RegistryValueKind.DWord);
                    }
                }
            }
        }

        static void SetIfMissing(RegistryKey k, string name, object value, RegistryValueKind kind = RegistryValueKind.String)
        {
            if (k.GetValue(name) == null) k.SetValue(name, value, kind);
        }

        public bool RegistryOk()
        {
            try
            {
                using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32))
                using (var k = hklm.OpenSubKey(ZhKey))
                {
                    string p = k?.GetValue("InstallPath") as string;
                    return p != null && p.TrimEnd('\\').Equals(ctx.ZhDir, StringComparison.OrdinalIgnoreCase);
                }
            }
            catch { return false; }
        }

        // ------------------------------------------------------------------ CD-Key

        public void RunCdKeyFixer()
        {
            if (!File.Exists(ctx.CdKeyFixer)) { Status("CDKeyFixer.exe bulunamadı, atlanıyor"); return; }
            RunHidden(ctx.CdKeyFixer, "-silent", 60000);
            RunHidden(ctx.CdKeyFixer, "-silentzh", 60000);
        }

        // ------------------------------------------------------------------ klasör bağlantıları

        public void LinkDocuments()
        {
            string docs = ctx.DocumentsDir;
            MakeJunction(Path.Combine(docs, GameContext.GenDataName), ctx.GenDataSource);
            MakeJunction(Path.Combine(docs, GameContext.ZhDataName), ctx.ZhDataSource);
        }

        public void LinkGenOnline()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            MakeJunction(Path.Combine(local, "genonline"), Path.Combine(ctx.Root, "genonline"));
        }

        public bool DocumentsLinked() =>
            IsJunction(Path.Combine(ctx.DocumentsDir, GameContext.ZhDataName)) &&
            IsJunction(Path.Combine(ctx.DocumentsDir, GameContext.GenDataName));

        public static bool IsJunction(string path) =>
            Directory.Exists(path) && new DirectoryInfo(path).Attributes.HasFlag(FileAttributes.ReparsePoint);

        void MakeJunction(string link, string target)
        {
            if (!Directory.Exists(target)) { Status("Kaynak klasör yok, atlanıyor: " + target); return; }

            if (Directory.Exists(link))
            {
                if (IsJunction(link))
                {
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

        // ------------------------------------------------------------------ ön gereksinimler

        public class Prerequisite
        {
            public string Name;
            public bool Installed;
            public string Installer; // null ise kurulum dosyası yok
            public string Args;
        }

        public List<Prerequisite> GetPrerequisites()
        {
            var list = new List<Prerequisite>();

            // windowsdesktop-runtime-<sürüm>-win-x86.exe dosyalarından gereken sürümleri çıkar
            foreach (var file in Directory.GetFiles(ctx.Root, "windowsdesktop-runtime-*-win-x86.exe"))
            {
                var m = Regex.Match(Path.GetFileName(file), @"runtime-(\d+\.\d+\.\d+)-win-x86", RegexOptions.IgnoreCase);
                if (!m.Success) continue;
                var ver = new Version(m.Groups[1].Value);
                list.Add(new Prerequisite
                {
                    Name = $".NET Desktop Runtime {ver} (x86)",
                    Installed = DotNetDesktopX86Installed(ver),
                    Installer = file,
                    Args = "/install /quiet /norestart"
                });
            }

            string vc = Path.Combine(ctx.Root, "VC_redist.x86.exe");
            list.Add(new Prerequisite
            {
                Name = "Visual C++ 2015-2022 (x86)",
                Installed = VcRedistX86Installed(),
                Installer = File.Exists(vc) ? vc : null,
                Args = "/install /quiet /norestart"
            });
            return list;
        }

        public void InstallPrerequisites()
        {
            foreach (var p in GetPrerequisites().Where(p => !p.Installed))
            {
                if (p.Installer == null) { Status(p.Name + " kurulum dosyası yok"); continue; }
                Status(p.Name + " kuruluyor (birkaç dakika sürebilir)...");
                int code = RunHidden(p.Installer, p.Args, 10 * 60 * 1000);
                if (code == 0 || code == 1638 || code == 3010) Status(p.Name + " kuruldu");
                else Status($"UYARI: {p.Name} kurulumu hata kodu {code}");
            }
        }

        // Aynı ana sürümde, istenen sürüm veya daha yenisi kurulu mu?
        static bool DotNetDesktopX86Installed(Version required)
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                "dotnet", "shared", "Microsoft.WindowsDesktop.App");
            if (!Directory.Exists(dir)) return false;
            foreach (var d in Directory.GetDirectories(dir))
            {
                if (Version.TryParse(Path.GetFileName(d), out var v) && v.Major == required.Major && v >= required)
                    return true;
            }
            return false;
        }

        static bool VcRedistX86Installed()
        {
            try
            {
                using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32))
                using (var k = hklm.OpenSubKey(@"SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x86"))
                    return k != null && Convert.ToInt32(k.GetValue("Installed", 0)) == 1;
            }
            catch { return false; }
        }

        // ------------------------------------------------------------------ Radmin VPN

        public static string RadminGui => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Radmin VPN", "RvRvpnGui.exe");

        public string RadminInstaller => Directory.GetFiles(ctx.Root, "Radmin_VPN_*.exe").FirstOrDefault();

        public void StartRadmin()
        {
            if (!File.Exists(RadminGui))
            {
                string inst = RadminInstaller;
                if (inst == null) { Status("Radmin VPN kurulu değil ve kurulum dosyası yok"); return; }
                Status("Radmin VPN kuruluyor...");
                RunHidden(inst, "/VERYSILENT /NORESTART", 5 * 60 * 1000);
            }
            if (!File.Exists(RadminGui)) { Status("Radmin VPN bulunamadı"); return; }
            if (Process.GetProcessesByName("RvRvpnGui").Length == 0)
            {
                Process.Start(new ProcessStartInfo(RadminGui) { WorkingDirectory = Path.GetDirectoryName(RadminGui), UseShellExecute = true });
                System.Threading.Thread.Sleep(3000);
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

        static void TryDelete(string path)
        {
            try { File.Delete(path); } catch { }
        }
    }
}
