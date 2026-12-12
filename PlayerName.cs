using System;
using System.Text;

namespace MetroKafe.GeneralsLauncher
{
    /// <summary>
    /// LAN oyuncu adı: Zero Hour Data\Network.ini içindeki "UserName".
    /// Oyun adı UTF-16LE baytları olarak saklar; harf/rakam olmayan her bayt "_XX" (hex) olur
    /// (oyun kaynağı: Common/System/QuotedPrintable.cpp).
    /// </summary>
    static class PlayerName
    {
        public const int MaxLength = 12; // LANAPI.h: g_lanPlayerNameLength

        public static string Read(string networkIni)
        {
            try { return Decode(OptionsIni.Load(networkIni).Get("UserName")); }
            catch { return ""; }
        }

        public static void Write(string networkIni, string name)
        {
            var ini = OptionsIni.Load(networkIni);
            ini.Set("UserName", Encode(name.Length > MaxLength ? name.Substring(0, MaxLength) : name));
            ini.Save();
        }

        static bool IsAlnum(byte b) => (b >= '0' && b <= '9') || (b >= 'A' && b <= 'Z') || (b >= 'a' && b <= 'z');

        public static string Encode(string name)
        {
            var sb = new StringBuilder();
            foreach (byte b in Encoding.Unicode.GetBytes(name))
            {
                if (IsAlnum(b)) sb.Append((char)b);
                else sb.Append('_').Append(b.ToString("X2"));
            }
            return sb.ToString();
        }

        public static string Decode(string qp)
        {
            if (string.IsNullOrEmpty(qp)) return "";
            var bytes = new System.Collections.Generic.List<byte>();
            for (int i = 0; i < qp.Length; i++)
            {
                if (qp[i] == '_' && i + 2 < qp.Length)
                {
                    bytes.Add(Convert.ToByte(qp.Substring(i + 1, 2), 16));
                    i += 2;
                }
                else bytes.Add((byte)qp[i]);
            }
            if (bytes.Count % 2 == 1) bytes.Add(0);
            return Encoding.Unicode.GetString(bytes.ToArray()).TrimEnd('\0').Trim();
        }
    }
}
