using System;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace MetroKafe.GeneralsLauncher
{
    /// <summary>mklink /J bağlantısının hedefini okur (FSCTL_GET_REPARSE_POINT).</summary>
    static class Junction
    {
        const uint GENERIC_READ = 0x80000000;
        const uint FILE_SHARE_ALL = 0x7;
        const uint OPEN_EXISTING = 3;
        const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
        const uint FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000;
        const uint FSCTL_GET_REPARSE_POINT = 0x000900A8;
        const uint IO_REPARSE_TAG_MOUNT_POINT = 0xA0000003;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool DeviceIoControl(SafeFileHandle h, uint code, IntPtr inBuf, int inSize, byte[] outBuf, int outSize, out int returned, IntPtr overlapped);

        /// <summary>Bağlantının hedef klasörü; bağlantı değilse veya okunamazsa null.</summary>
        public static string GetTarget(string path)
        {
            try
            {
                using (var h = CreateFile(path, GENERIC_READ, FILE_SHARE_ALL, IntPtr.Zero, OPEN_EXISTING,
                    FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT, IntPtr.Zero))
                {
                    if (h.IsInvalid) return null;
                    var buf = new byte[16 * 1024];
                    if (!DeviceIoControl(h, FSCTL_GET_REPARSE_POINT, IntPtr.Zero, 0, buf, buf.Length, out _, IntPtr.Zero))
                        return null;
                    if (BitConverter.ToUInt32(buf, 0) != IO_REPARSE_TAG_MOUNT_POINT) return null;

                    // REPARSE_DATA_BUFFER: tag(4) len(2) res(2) subOff(2) subLen(2) printOff(2) printLen(2) PathBuffer...
                    int subOff = BitConverter.ToUInt16(buf, 8), subLen = BitConverter.ToUInt16(buf, 10);
                    string target = Encoding.Unicode.GetString(buf, 16 + subOff, subLen);
                    if (target.StartsWith(@"\??\")) target = target.Substring(4);
                    return target.TrimEnd('\\');
                }
            }
            catch { return null; }
        }
    }
}
