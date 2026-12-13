using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace MetroKafe.GeneralsLauncher
{
    /// <summary>
    /// Registry listesini regedit'in .reg biçimine çevirir ve geri okur.
    /// Mod bilgisi .reg'de olmadığı için yorum satırıyla taşınır:  "; modlar: GO"  —
    /// sonraki değerlere (aynı anahtar içinde, yeni bir "; modlar:" satırına kadar) uygulanır.
    /// </summary>
    static class RegText
    {
        public const string Header = "Windows Registry Editor Version 5.00";

        public class ParseError
        {
            public int Line;
            public string Message;
            public override string ToString() => $"Satır {Line}: {Message}";
        }

        // ------------------------------------------------------------------ yazma

        public static string ToText(IEnumerable<RegEntry> entries)
        {
            var sb = new StringBuilder();
            sb.AppendLine(Header);
            sb.AppendLine();
            sb.AppendLine(@"; .\ = launcher'ın bulunduğu klasör. %BELGELER%, %PROGRAMFILES(X86)% gibi değişkenler kullanılabilir.");
            sb.AppendLine("; Bir değerin yalnızca bazı modlarda yazılması için önüne:  ; modlar: LAN,CNC,GO");

            // Anahtarları ilk görüldükleri sırada grupla
            foreach (var group in entries.GroupBy(e => (Hive(e.Hive), e.Key.Trim('\\')), KeyComparer.Instance))
            {
                sb.AppendLine();
                sb.Append('[').Append(group.Key.Item1).Append('\\').Append(group.Key.Item2).AppendLine("]");
                var mode = ModeMask.All;
                foreach (var e in group)
                {
                    if (e.Modes != mode)
                    {
                        sb.Append("; modlar: ").AppendLine(Modes.ToText(e.Modes));
                        mode = e.Modes;
                    }
                    sb.Append(e.Name == "@" || e.Name == "" ? "@" : Quote(e.Name)).Append('=').AppendLine(FormatValue(e));
                }
            }
            return sb.ToString();
        }

        static string Hive(string h) =>
            h != null && (h.Equals("HKCU", StringComparison.OrdinalIgnoreCase) || h.Equals("HKEY_CURRENT_USER", StringComparison.OrdinalIgnoreCase))
                ? "HKEY_CURRENT_USER" : "HKEY_LOCAL_MACHINE";

        static string Quote(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

        static string FormatValue(RegEntry e)
        {
            switch ((e.Type ?? "SZ").ToUpperInvariant())
            {
                case "DWORD":
                    return "dword:" + (TryParseDword(e.Value, out uint d) ? d.ToString("x8") : "00000000");
                case "EXPAND_SZ":
                    var bytes = Encoding.Unicode.GetBytes((e.Value ?? "") + "\0");
                    return "hex(2):" + string.Join(",", bytes.Select(b => b.ToString("x2")));
                default:
                    return Quote(e.Value ?? "");
            }
        }

        public static bool TryParseDword(string v, out uint result)
        {
            v = (v ?? "").Trim();
            if (v.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                return uint.TryParse(v.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out result);
            return uint.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out result);
        }

        // ------------------------------------------------------------------ okuma

        /// <param name="originalRoot">Değerlerde bu yolla başlayan kısım ".\" yapılır (örn. Z:\Command and Conquer - Generals).</param>
        /// <param name="skipUninstall">Eski kurulum programlarının "Uninstall" anahtarlarını atla.</param>
        public static List<RegEntry> Parse(string text, string originalRoot, out List<ParseError> errors, bool skipUninstall = false)
        {
            var list = new List<RegEntry>();
            errors = new List<ParseError>();
            string root = (originalRoot ?? "").TrimEnd('\\');
            string hive = null, key = null;
            bool skipKey = false;
            var mode = ModeMask.All;

            var lines = (text ?? "").Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                int lineNo = i + 1;
                string line = lines[i].Trim();

                // "\" ile biten satırlar (hex listeleri) bir sonrakiyle birleşir
                while (line.EndsWith("\\") && !line.EndsWith("\"") && i + 1 < lines.Length && Regex.IsMatch(line, @"=hex(\([0-9a-f]+\))?:", RegexOptions.IgnoreCase))
                    line = line.Substring(0, line.Length - 1) + lines[++i].Trim();

                if (line.Length == 0) continue;
                if (line.StartsWith(";"))
                {
                    var m = Regex.Match(line, @"^;\s*modlar\s*:\s*(.*)$", RegexOptions.IgnoreCase);
                    if (m.Success) mode = Modes.Parse(m.Groups[1].Value);
                    continue;
                }
                if (line.Equals(Header, StringComparison.OrdinalIgnoreCase) || line.StartsWith("REGEDIT4", StringComparison.OrdinalIgnoreCase)) continue;

                if (line.StartsWith("["))
                {
                    if (!line.EndsWith("]")) { errors.Add(new ParseError { Line = lineNo, Message = "Anahtar satırı ] ile bitmeli" }); hive = null; continue; }
                    string full = line.Substring(1, line.Length - 2).Trim();
                    if (full.StartsWith("-")) { errors.Add(new ParseError { Line = lineNo, Message = "Anahtar silme ([-...]) desteklenmiyor" }); hive = null; continue; }
                    int slash = full.IndexOf('\\');
                    string h = slash < 0 ? full : full.Substring(0, slash);
                    hive = NormalizeHive(h);
                    key = slash < 0 ? "" : full.Substring(slash + 1).Trim('\\');
                    mode = ModeMask.All;
                    if (hive == null) errors.Add(new ParseError { Line = lineNo, Message = $"Desteklenmeyen kök: {h} (HKEY_LOCAL_MACHINE veya HKEY_CURRENT_USER olmalı)" });
                    else if (key.Length == 0) { errors.Add(new ParseError { Line = lineNo, Message = "Anahtar yolu boş" }); hive = null; }
                    skipKey = skipUninstall && key.IndexOf(@"\Uninstall\", StringComparison.OrdinalIgnoreCase) >= 0;
                    continue;
                }

                if (hive == null)
                {
                    if (key == null) errors.Add(new ParseError { Line = lineNo, Message = "Değerden önce [anahtar] satırı olmalı" });
                    continue; // hatalı anahtarın değerleri atlanır (hata bir kez yazıldı)
                }
                if (skipKey) continue;

                var vm = Regex.Match(line, "^(?:(?<def>@)|\"(?<name>(?:[^\"\\\\]|\\\\.)*)\")\\s*=\\s*(?<val>.*)$");
                if (!vm.Success) { errors.Add(new ParseError { Line = lineNo, Message = "Anlaşılamadı. Biçim: \"Ad\"=\"değer\"  veya  \"Ad\"=dword:00000001" }); continue; }

                var e = new RegEntry { Hive = hive, Key = key, Name = vm.Groups["def"].Success ? "@" : Unescape(vm.Groups["name"].Value), Modes = mode };
                string val = vm.Groups["val"].Value.Trim();

                if (val == "-") { errors.Add(new ParseError { Line = lineNo, Message = "Değer silme (=-) desteklenmiyor" }); continue; }
                if (val.StartsWith("dword:", StringComparison.OrdinalIgnoreCase))
                {
                    string hex = val.Substring(6).Trim();
                    if (!uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint d))
                    { errors.Add(new ParseError { Line = lineNo, Message = "dword: sonrası 8 haneli onaltılık sayı olmalı" }); continue; }
                    e.Type = "DWORD";
                    e.Value = "0x" + d.ToString("X8");
                }
                else if (val.StartsWith("hex(2):", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        var bytes = val.Substring(7).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                            .Select(b => Convert.ToByte(b.Trim(), 16)).ToArray();
                        e.Type = "EXPAND_SZ";
                        e.Value = Encoding.Unicode.GetString(bytes).TrimEnd('\0');
                    }
                    catch { errors.Add(new ParseError { Line = lineNo, Message = "hex(2): değeri okunamadı" }); continue; }
                }
                else if (val.StartsWith("\"") && val.EndsWith("\"") && val.Length >= 2)
                {
                    e.Type = "SZ";
                    e.Value = Unescape(val.Substring(1, val.Length - 2));
                }
                else
                {
                    errors.Add(new ParseError { Line = lineNo, Message = "Desteklenmeyen değer türü (yalnızca metin, dword: ve hex(2): desteklenir)" });
                    continue;
                }

                if (e.Type != "DWORD" && root.Length > 0 && e.Value.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    e.Value = "." + e.Value.Substring(root.Length);

                // Aynı değer iki kez yazılmışsa sonuncusu geçerli (regedit gibi)
                int existing = list.FindIndex(x => Same(x, e));
                if (existing >= 0) list[existing] = e; else list.Add(e);
            }
            return list;
        }

        static string NormalizeHive(string h)
        {
            switch (h.Trim().ToUpperInvariant())
            {
                case "HKEY_LOCAL_MACHINE": case "HKLM": return "HKLM";
                case "HKEY_CURRENT_USER": case "HKCU": return "HKCU";
                default: return null;
            }
        }

        static string Unescape(string s) => s.Replace("\\\\", "\u0001").Replace("\\\"", "\"").Replace("\u0001", "\\");

        public static bool Same(RegEntry a, RegEntry b) =>
            NormalizeHive(a.Hive) == NormalizeHive(b.Hive) &&
            string.Equals(a.Key.Trim('\\'), b.Key.Trim('\\'), StringComparison.OrdinalIgnoreCase) &&
            string.Equals(a.Name == "" ? "@" : a.Name, b.Name == "" ? "@" : b.Name, StringComparison.OrdinalIgnoreCase);

        class KeyComparer : IEqualityComparer<(string, string)>
        {
            public static readonly KeyComparer Instance = new KeyComparer();
            public bool Equals((string, string) a, (string, string) b) =>
                string.Equals(a.Item1, b.Item1, StringComparison.OrdinalIgnoreCase) && string.Equals(a.Item2, b.Item2, StringComparison.OrdinalIgnoreCase);
            public int GetHashCode((string, string) k) =>
                StringComparer.OrdinalIgnoreCase.GetHashCode(k.Item1 ?? "") ^ StringComparer.OrdinalIgnoreCase.GetHashCode(k.Item2 ?? "");
        }
    }
}
