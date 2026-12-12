using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace MetroKafe.GeneralsLauncher
{
    /// <summary>
    /// Oyunun "Key = Value" biçimindeki Options.ini dosyası.
    /// Bilinmeyen anahtarlar ve satır sırası korunur.
    /// </summary>
    class OptionsIni
    {
        readonly List<string> lines = new List<string>();
        public string Path { get; }

        OptionsIni(string path) { Path = path; }

        public static OptionsIni Load(string path)
        {
            var ini = new OptionsIni(path);
            if (File.Exists(path)) ini.lines.AddRange(File.ReadAllLines(path, Encoding.Default));
            return ini;
        }

        int IndexOf(string key)
        {
            for (int i = 0; i < lines.Count; i++)
            {
                int eq = lines[i].IndexOf('=');
                if (eq > 0 && lines[i].Substring(0, eq).Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) return i;
            }
            return -1;
        }

        public string Get(string key, string def = "")
        {
            int i = IndexOf(key);
            if (i < 0) return def;
            return lines[i].Substring(lines[i].IndexOf('=') + 1).Trim();
        }

        public int GetInt(string key, int def) => int.TryParse(Get(key), out int v) ? v : def;

        public bool GetBool(string key, bool def)
        {
            string v = Get(key, null);
            if (string.IsNullOrEmpty(v)) return def;
            return v.Equals("yes", StringComparison.OrdinalIgnoreCase) || v.Equals("true", StringComparison.OrdinalIgnoreCase) || v == "1";
        }

        public void Set(string key, string value)
        {
            string line = key + " = " + value;
            int i = IndexOf(key);
            if (i >= 0) lines[i] = line; else lines.Add(line);
        }

        public void SetInt(string key, int value) => Set(key, value.ToString());

        // Generals "yes/no" bekliyor; LanguageFilter ise true/false
        public void SetBool(string key, bool value) =>
            Set(key, key.Equals("LanguageFilter", StringComparison.OrdinalIgnoreCase) ? (value ? "true" : "false") : (value ? "yes" : "no"));

        public void Save()
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path));
            File.WriteAllText(Path, string.Join("\r\n", lines) + "\r\n", Encoding.Default);
        }
    }
}
