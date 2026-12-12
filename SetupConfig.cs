using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace MetroKafe.GeneralsLauncher
{
    /// <summary>Bir satırın hangi oyun modlarında uygulanacağı.</summary>
    [Flags]
    enum ModeMask { None = 0, Lan = 1, Cnc = 2, Go = 4, All = 7 }

    static class Modes
    {
        public static ModeMask Of(PlayMode m) =>
            m == PlayMode.Lan ? ModeMask.Lan : m == PlayMode.CncOnline ? ModeMask.Cnc : ModeMask.Go;

        public static string ToText(ModeMask m)
        {
            var parts = new List<string>();
            if (m.HasFlag(ModeMask.Lan)) parts.Add("LAN");
            if (m.HasFlag(ModeMask.Cnc)) parts.Add("CNC");
            if (m.HasFlag(ModeMask.Go)) parts.Add("GO");
            return parts.Count == 0 ? "-" : string.Join(",", parts);
        }

        public static string ToFriendly(ModeMask m)
        {
            var parts = new List<string>();
            if (m.HasFlag(ModeMask.Lan)) parts.Add("LAN");
            if (m.HasFlag(ModeMask.Cnc)) parts.Add("C&C:Online");
            if (m.HasFlag(ModeMask.Go)) parts.Add("Generals:Online");
            return parts.Count == 0 ? "hiçbir mod" : string.Join(" / ", parts);
        }

        public static ModeMask Parse(string s)
        {
            var m = ModeMask.None;
            foreach (var p in (s ?? "").Split(',', ' ', ';'))
            {
                switch (p.Trim().ToUpperInvariant())
                {
                    case "LAN": m |= ModeMask.Lan; break;
                    case "CNC": m |= ModeMask.Cnc; break;
                    case "GO": m |= ModeMask.Go; break;
                    case "HEPSI": case "ALL": m |= ModeMask.All; break;
                }
            }
            return m;
        }
    }

    class RegEntry
    {
        public string Hive = "HKLM";        // HKLM / HKCU
        public string Key = "";             // örn. SOFTWARE\WOW6432Node\Electronic Arts\...
        public string Name = "";            // "@" = (Varsayılan)
        public string Type = "SZ";          // SZ / EXPAND_SZ / DWORD
        public string Value = "";
        public ModeMask Modes = ModeMask.All;
        public RegEntry Clone() => (RegEntry)MemberwiseClone();
    }

    class LinkEntry
    {
        public string Link = "";            // bağlantının oluşacağı yer
        public string Target = "";          // gerçek klasör
        public ModeMask Modes = ModeMask.All;
        public LinkEntry Clone() => (LinkEntry)MemberwiseClone();
    }

    class CommandEntry
    {
        public string Name = "";
        public string File = "";
        public string Args = "";
        public bool Wait = true;            // bitmesini bekle (en çok 60 sn)
        public int Delay;                   // sonrasında beklenecek saniye
        public ModeMask Modes = ModeMask.All;
        public CommandEntry Clone() => (CommandEntry)MemberwiseClone();
    }

    class PrereqEntry
    {
        public const string CheckFolder = "klasor", CheckFile = "dosya", CheckRegistry = "registry", CheckAlways = "her-zaman";

        public string Name = "";
        public string File = "";
        public string Args = "";
        public string CheckType = CheckFolder;
        public string CheckValue = "";
        public ModeMask Modes = ModeMask.All;
        public PrereqEntry Clone() => (PrereqEntry)MemberwiseClone();
    }

    /// <summary>
    /// "Kurulumu şimdi uygula" ve "Ön gereksinimler" ayarları. MetroKafeLauncher.ini içinde
    /// [Registry], [Baglantilar], [Komutlar], [OnGereksinimler] bölümlerinde, alanlar "|" ile ayrılmış satırlar olarak durur.
    /// </summary>
    class SetupConfig
    {
        public List<RegEntry> Registry = new List<RegEntry>();
        public List<LinkEntry> Links = new List<LinkEntry>();
        public List<CommandEntry> Commands = new List<CommandEntry>();
        public List<PrereqEntry> Prerequisites = new List<PrereqEntry>();

        const string SecReg = "Registry", SecLinks = "Baglantilar", SecCmds = "Komutlar", SecPre = "OnGereksinimler";

        public SetupConfig Clone() => new SetupConfig
        {
            Registry = Registry.Select(e => e.Clone()).ToList(),
            Links = Links.Select(e => e.Clone()).ToList(),
            Commands = Commands.Select(e => e.Clone()).ToList(),
            Prerequisites = Prerequisites.Select(e => e.Clone()).ToList(),
        };

        // ------------------------------------------------------------------ ini

        public static SetupConfig Load(Dictionary<string, List<KeyValuePair<string, string>>> sections, GameContext ctx, LauncherConfig cfg, out bool migrated)
        {
            var s = new SetupConfig();
            migrated = false;

            if (sections.TryGetValue(SecReg, out var reg))
                foreach (var f in Fields(reg))
                    s.Registry.Add(new RegEntry { Hive = F(f, 0, "HKLM"), Key = F(f, 1), Name = F(f, 2), Type = F(f, 3, "SZ").ToUpperInvariant(), Value = F(f, 4), Modes = ModesField(f, 5) });
            else { s.Registry = DefaultRegistry(ctx, cfg); migrated = true; }

            if (sections.TryGetValue(SecLinks, out var links))
                foreach (var f in Fields(links))
                    s.Links.Add(new LinkEntry { Link = F(f, 0), Target = F(f, 1), Modes = ModesField(f, 2) });
            else { s.Links = DefaultLinks(); migrated = true; }

            if (sections.TryGetValue(SecCmds, out var cmds))
                foreach (var f in Fields(cmds))
                    s.Commands.Add(new CommandEntry { Name = F(f, 0), File = F(f, 1), Args = F(f, 2), Wait = !F(f, 3, "evet").StartsWith("h", StringComparison.OrdinalIgnoreCase), Delay = int.TryParse(F(f, 4), out int d) ? d : 0, Modes = ModesField(f, 5) });
            else { s.Commands = DefaultCommands(); migrated = true; }

            if (sections.TryGetValue(SecPre, out var pre))
                foreach (var f in Fields(pre))
                    s.Prerequisites.Add(new PrereqEntry { Name = F(f, 0), File = F(f, 1), Args = F(f, 2), CheckType = F(f, 3, PrereqEntry.CheckFolder).ToLowerInvariant(), CheckValue = F(f, 4), Modes = ModesField(f, 5) });
            else { s.Prerequisites = DefaultPrerequisites(ctx); migrated = true; }

            return s;
        }

        static IEnumerable<string[]> Fields(List<KeyValuePair<string, string>> lines) =>
            lines.Select(kv => kv.Value.Split('|').Select(p => p.Trim()).ToArray());

        static string F(string[] f, int i, string def = "") => i < f.Length && f[i].Length > 0 ? f[i] : def;
        static ModeMask ModesField(string[] f, int i) => i < f.Length ? Modes.Parse(f[i]) : ModeMask.All;
        static string Clean(string s) => (s ?? "").Replace("|", "/").Replace("\r", "").Replace("\n", " ").Trim();

        public void Write(StringBuilder sb)
        {
            sb.AppendLine();
            sb.AppendLine("; ---------------------------------------------------------------------------");
            sb.AppendLine("; Yollarda .\\ = launcher'ın bulunduğu klasör. Değişkenler: %BELGELER% %OYUN% %LOCALAPPDATA%");
            sb.AppendLine(";   %APPDATA% %USERPROFILE% %PROGRAMFILES% %PROGRAMFILES(X86)% ve tüm Windows ortam değişkenleri.");
            sb.AppendLine("; Modlar: LAN, CNC (C&C:Online), GO (Generals:Online) — virgülle ayırın, '-' = hiçbiri.");
            sb.AppendLine("; ---------------------------------------------------------------------------");

            sb.AppendLine();
            sb.AppendLine("; Kayit = Kök (HKLM/HKCU) | Anahtar | Değer adı (@ = varsayılan) | Tür (SZ/EXPAND_SZ/DWORD) | Değer | Modlar");
            sb.AppendLine("[" + SecReg + "]");
            foreach (var e in Registry)
                sb.AppendLine($"Kayit={Clean(e.Hive)}|{Clean(e.Key)}|{Clean(e.Name)}|{Clean(e.Type)}|{Clean(e.Value)}|{Modes.ToText(e.Modes)}");

            sb.AppendLine();
            sb.AppendLine("; Baglanti = Bağlantının oluşacağı yer | Hedef klasör | Modlar   (mklink /J)");
            sb.AppendLine("[" + SecLinks + "]");
            foreach (var e in Links)
                sb.AppendLine($"Baglanti={Clean(e.Link)}|{Clean(e.Target)}|{Modes.ToText(e.Modes)}");

            sb.AppendLine();
            sb.AppendLine("; Komut = Ad | Program | Parametreler | Bekle (evet/hayir) | Sonra bekle (sn) | Modlar");
            sb.AppendLine(";   Beklenmeyen komut, program zaten çalışıyorsa tekrar başlatılmaz.");
            sb.AppendLine("[" + SecCmds + "]");
            foreach (var e in Commands)
                sb.AppendLine($"Komut={Clean(e.Name)}|{Clean(e.File)}|{Clean(e.Args)}|{(e.Wait ? "evet" : "hayir")}|{e.Delay}|{Modes.ToText(e.Modes)}");

            sb.AppendLine();
            sb.AppendLine("; Kurulum = Ad | Kurulum dosyası | Parametreler | Kontrol (klasor/dosya/registry/her-zaman) | Kontrol değeri | Modlar");
            sb.AppendLine(";   klasor/dosya: yol (son parçada * kullanılabilir, örn. ...\\9.0.*)");
            sb.AppendLine(";   registry: HKLM\\Anahtar\\DeğerAdı=beklenen  (=beklenen yazılmazsa değerin varlığı yeterli)");
            sb.AppendLine("[" + SecPre + "]");
            foreach (var e in Prerequisites)
                sb.AppendLine($"Kurulum={Clean(e.Name)}|{Clean(e.File)}|{Clean(e.Args)}|{Clean(e.CheckType)}|{Clean(e.CheckValue)}|{Modes.ToText(e.Modes)}");
        }

        // ------------------------------------------------------------------ varsayılanlar

        const string EaKey = @"SOFTWARE\WOW6432Node\Electronic Arts\EA Games";

        /// <summary>MetroKafeReg.reg varsa onu aktarır (CD-Key'ler dahil), yoksa temel kayıtları döndürür.</summary>
        public static List<RegEntry> DefaultRegistry(GameContext ctx, LauncherConfig cfg)
        {
            var imported = ImportRegFile(ctx.RegFile, cfg?.RegOriginalRoot);
            if (imported.Count > 0) return imported;

            string zh = EaKey + @"\Command and Conquer Generals Zero Hour", gen = EaKey + @"\Generals";
            return new List<RegEntry>
            {
                new RegEntry { Key = zh, Name = "Language", Value = "english" },
                new RegEntry { Key = zh, Name = "UserDataLeafName", Value = GameContext.ZhDataName },
                new RegEntry { Key = zh, Name = "Version", Type = "DWORD", Value = "0x00010004" },
                new RegEntry { Key = zh, Name = "MapPackVersion", Type = "DWORD", Value = "0x00010000" },
                new RegEntry { Key = zh, Name = "InstallPath", Value = @".\Command and Conquer Generals Zero Hour\" },
                new RegEntry { Key = gen, Name = "Language", Value = "english" },
                new RegEntry { Key = gen, Name = "InstallPath", Value = @".\Command and Conquer Generals\" },
                new RegEntry { Key = gen, Name = "MapPackVersion", Type = "DWORD", Value = "0x00010000" },
                new RegEntry { Key = gen, Name = "Version", Type = "DWORD", Value = "0x00010008" },
            };
        }

        /// <summary>
        /// .reg dosyasını satırlara çevirir. Eski kurulumdan kalan "Uninstall" kayıtları alınmaz;
        /// eski kök yol (Z:\...) ".\" ile değiştirilir.
        /// </summary>
        public static List<RegEntry> ImportRegFile(string path, string originalRoot)
        {
            var list = new List<RegEntry>();
            if (!File.Exists(path)) return list;
            string hive = null, key = null;
            string root = (originalRoot ?? "").TrimEnd('\\');

            foreach (var raw in File.ReadAllLines(path)) // BOM'dan UTF-16'yı kendisi tanır
            {
                string line = raw.Trim();
                if (line.StartsWith("[") && line.EndsWith("]"))
                {
                    string full = line.Substring(1, line.Length - 2);
                    int slash = full.IndexOf('\\');
                    string h = slash < 0 ? full : full.Substring(0, slash);
                    hive = h.Equals("HKEY_LOCAL_MACHINE", StringComparison.OrdinalIgnoreCase) ? "HKLM"
                         : h.Equals("HKEY_CURRENT_USER", StringComparison.OrdinalIgnoreCase) ? "HKCU" : null;
                    key = slash < 0 ? "" : full.Substring(slash + 1);
                    if (key.IndexOf(@"\Uninstall\", StringComparison.OrdinalIgnoreCase) >= 0) hive = null;
                    continue;
                }
                if (hive == null || line.Length == 0 || line.StartsWith(";")) continue;

                var m = Regex.Match(line, "^(@|\"(?<name>(?:[^\"\\\\]|\\\\.)*)\")=(?<val>.*)$");
                if (!m.Success) continue;
                var e = new RegEntry { Hive = hive, Key = key, Name = m.Groups[1].Value == "@" ? "@" : Unescape(m.Groups["name"].Value) };
                string val = m.Groups["val"].Value.Trim();
                if (val.StartsWith("dword:", StringComparison.OrdinalIgnoreCase))
                {
                    e.Type = "DWORD";
                    e.Value = "0x" + val.Substring(6).Trim().ToUpperInvariant();
                }
                else if (val.StartsWith("\"") && val.EndsWith("\"") && val.Length >= 2)
                {
                    e.Value = Unescape(val.Substring(1, val.Length - 2));
                    if (root.Length > 0 && e.Value.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                        e.Value = "." + e.Value.Substring(root.Length);
                }
                else continue; // hex: vb. türler desteklenmiyor
                list.Add(e);
            }
            return list;
        }

        static string Unescape(string s) => s.Replace("\\\\", "\u0001").Replace("\\\"", "\"").Replace("\u0001", "\\");

        public static List<LinkEntry> DefaultLinks() => new List<LinkEntry>
        {
            new LinkEntry { Link = @"%BELGELER%\" + GameContext.GenDataName, Target = @".\gamepath\" + GameContext.GenDataName },
            new LinkEntry { Link = @"%BELGELER%\" + GameContext.ZhDataName, Target = @".\gamepath\" + GameContext.ZhDataName },
            new LinkEntry { Link = @"%LOCALAPPDATA%\genonline", Target = @".\genonline", Modes = ModeMask.Go },
        };

        public static List<CommandEntry> DefaultCommands() => new List<CommandEntry>
        {
            new CommandEntry { Name = "CD-Key Fixer (Generals)", File = @".\fix\CDKeyFixer.exe", Args = "-silent" },
            new CommandEntry { Name = "CD-Key Fixer (Zero Hour)", File = @".\fix\CDKeyFixer.exe", Args = "-silentzh" },
            new CommandEntry { Name = "Radmin VPN", File = @"%PROGRAMFILES(X86)%\Radmin VPN\RvRvpnGui.exe", Wait = false, Delay = 3, Modes = ModeMask.Cnc },
        };

        /// <summary>Oyun klasöründeki kurulum dosyalarına bakarak listeyi oluşturur.</summary>
        public static List<PrereqEntry> DefaultPrerequisites(GameContext ctx)
        {
            var list = new List<PrereqEntry>();
            string[] files = Directory.Exists(ctx.Root) ? Directory.GetFiles(ctx.Root, "*.exe") : new string[0];

            foreach (var f in files.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                var m = Regex.Match(Path.GetFileName(f), @"^windowsdesktop-runtime-(\d+)\.(\d+)\.(\d+)-win-x86\.exe$", RegexOptions.IgnoreCase);
                if (!m.Success) continue;
                string ver = $"{m.Groups[1].Value}.{m.Groups[2].Value}.{m.Groups[3].Value}";
                list.Add(new PrereqEntry
                {
                    Name = $".NET Desktop Runtime {ver} (x86)",
                    File = @".\" + Path.GetFileName(f),
                    Args = "/install /quiet /norestart",
                    CheckType = PrereqEntry.CheckFolder,
                    CheckValue = $@"%PROGRAMFILES(X86)%\dotnet\shared\Microsoft.WindowsDesktop.App\{m.Groups[1].Value}.{m.Groups[2].Value}.*",
                    Modes = ModeMask.Go
                });
            }

            list.Add(new PrereqEntry
            {
                Name = "Visual C++ 2015-2022 (x86)",
                File = @".\VC_redist.x86.exe",
                Args = "/install /quiet /norestart",
                CheckType = PrereqEntry.CheckRegistry,
                CheckValue = @"HKLM\SOFTWARE\WOW6432Node\Microsoft\VisualStudio\14.0\VC\Runtimes\x86\Installed=1",
                Modes = ModeMask.Go
            });

            string radmin = files.Select(Path.GetFileName).FirstOrDefault(n => n.StartsWith("Radmin_VPN_", StringComparison.OrdinalIgnoreCase));
            list.Add(new PrereqEntry
            {
                Name = "Radmin VPN",
                File = @".\" + (radmin ?? "Radmin_VPN.exe"),
                Args = "/VERYSILENT /NORESTART",
                CheckType = PrereqEntry.CheckFile,
                CheckValue = @"%PROGRAMFILES(X86)%\Radmin VPN\RvRvpnGui.exe",
                Modes = ModeMask.Cnc
            });
            return list;
        }
    }
}
