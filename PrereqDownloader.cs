using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading;

namespace MetroKafe.GeneralsLauncher
{
    /// <summary>
    /// Eksik ön gereksinim kurulum dosyalarını indirir: önce GitHub'daki "gereksinimler" sürümünden (SHA-256 ile),
    /// olmazsa satırdaki resmi indirme adresinden. Her dosyanın dijital imzası geçerli olmadan yerine konmaz.
    /// Tek örnek: açılıştaki arka plan indirmesi ile oyunu hazırlarken bekleme aynı işi paylaşır.
    /// </summary>
    class PrereqDownloader
    {
        public const string ReleaseTag = "gereksinimler";
        public const string SourceBoth = "github-resmi", SourceGitHub = "github", SourceOfficial = "resmi";

        public static readonly PrereqDownloader Instance = new PrereqDownloader();

        /// <summary>Durum metni (arka plan iş parçacığından gelir). error=true ise uyarı.</summary>
        public event Action<string, bool> Progress;
        /// <summary>Açılıştaki toplu indirme bitti; (indirilen, başarısız) sayıları.</summary>
        public event Action<int, int> Finished;

        readonly object gate = new object();
        readonly Dictionary<string, Job> jobs = new Dictionary<string, Job>(StringComparer.OrdinalIgnoreCase);
        public bool Busy { get; private set; }

        class Job
        {
            public readonly ManualResetEventSlim Done = new ManualResetEventSlim();
            public string Error;
            public bool NoSource;
            public string Text;   // son ilerleme metni
        }

        static PrereqDownloader()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        }

        /// <summary>İndirilmesi gereken satırlar: kurulum dosyası yok ve indirilebilecek bir kaynak var.</summary>
        public static List<PrereqEntry> Missing(GameContext ctx) =>
            ctx.Config.Setup.Prerequisites
               .Where(p => !string.IsNullOrWhiteSpace(p.File) && !File.Exists(ctx.Expand(p.File)) && HasSource(ctx, p))
               .GroupBy(p => ctx.Expand(p.File), StringComparer.OrdinalIgnoreCase).Select(g => g.First())
               .ToList();

        public static bool HasSource(GameContext ctx, PrereqEntry p)
        {
            string src = ctx.Config.DownloadSource;
            return src != SourceOfficial || !string.IsNullOrWhiteSpace(p.Url);
        }

        /// <summary>Açılışta: eksik dosyaların hepsini arka planda sırayla indirir.</summary>
        public void StartMissing(GameContext ctx)
        {
            var list = Missing(ctx);
            if (list.Count == 0) return;
            lock (gate) { if (Busy) return; Busy = true; }
            new Thread(() =>
            {
                int ok = 0, fail = 0;
                for (int i = 0; i < list.Count; i++)
                {
                    string prefix = list.Count > 1 ? $"{i + 1}/{list.Count} " : "";
                    if (Download(ctx, list[i], CancellationToken.None, t => Progress?.Invoke(prefix + t, false)) == null) ok++;
                    else if (!LastWasNoSource(ctx, list[i])) fail++;
                }
                lock (gate) Busy = false;
                Finished?.Invoke(ok, fail);
            }) { IsBackground = true, Name = "Gereksinim indirme" }.Start();
        }

        bool LastWasNoSource(GameContext ctx, PrereqEntry p)
        {
            lock (gate) return jobs.TryGetValue(ctx.Expand(p.File), out var j) && j.NoSource;
        }

        /// <summary>
        /// Dosyayı indirir; aynı dosya zaten iniyorsa o işin bitmesini bekler. Hata metni döndürür (başarılıysa null).
        /// </summary>
        public string Download(GameContext ctx, PrereqEntry p, CancellationToken cancel, Action<string> report)
        {
            string target = ctx.Expand(p.File);
            Job job;
            bool owner = false;
            lock (gate)
            {
                if (!jobs.TryGetValue(target, out job) || job.Done.IsSet)
                {
                    job = new Job();
                    jobs[target] = job;
                    owner = true;
                }
            }

            if (!owner)
            {
                // başka bir iş (açılıştaki indirme) bu dosyayı indiriyor: ilerlemesini göstererek bekle
                while (!job.Done.Wait(500, cancel))
                    report?.Invoke($"{p.Name} indirmesi bekleniyor{(job.Text != null ? " • " + job.Text : "")}");
                return job.Error;
            }

            try
            {
                Run(ctx, p, target, cancel, t => { job.Text = t; report?.Invoke($"{p.Name} indiriliyor • {t}"); });
                ctx.Log.Write($"İndirildi: {p.Name} → {target}");
                report?.Invoke($"{p.Name} indirildi");
            }
            catch (Exception) when (cancel.IsCancellationRequested) { job.Error = "iptal edildi"; throw new OperationCanceledException(cancel); }
            catch (NoSourceException ex)
            {
                job.Error = ex.Message;
                job.NoSource = true;
                ctx.Log.Write($"İndirilmedi: {p.Name} - {ex.Message}");
            }
            catch (Exception ex)
            {
                job.Error = (ex as AggregateException)?.InnerException?.Message ?? ex.Message;
                ctx.Log.Write($"İndirilemedi: {p.Name} - {job.Error}");
                Progress?.Invoke($"İndirilemedi: {p.Name} ({job.Error})", true);
            }
            finally { job.Done.Set(); }
            return job.Error;
        }

        void Run(GameContext ctx, PrereqEntry p, string target, CancellationToken cancel, Action<string> report)
        {
            string name = Path.GetFileName(target);
            string src = string.IsNullOrWhiteSpace(ctx.Config.DownloadSource) ? SourceBoth : ctx.Config.DownloadSource;
            var errors = new List<string>();

            if (src != SourceOfficial)
            {
                string repo = string.IsNullOrWhiteSpace(ctx.Config.UpdateRepo) ? "cetoxQ/MetroKafeCNCGenerals" : ctx.Config.UpdateRepo.Trim();
                string url = $"https://github.com/{repo}/releases/download/{ReleaseTag}/{Uri.EscapeDataString(name)}";
                try
                {
                    string expected = Retry(cancel, () =>
                    {
                        using (var resp = Request(url + ".sha256").GetResponse())
                        using (var sr = new StreamReader(resp.GetResponseStream()))
                            return sr.ReadToEnd().Trim().Split(' ', '\t', '\r', '\n')[0];
                    });
                    Retry(cancel, () => { Fetch(url, target, cancel, report, expected, requireMicrosoft: false); return true; });
                    return;
                }
                catch (OperationCanceledException) { throw; }
                catch (WebException ex) when ((ex.Response as HttpWebResponse)?.StatusCode == HttpStatusCode.NotFound)
                {
                    if (src == SourceGitHub || string.IsNullOrWhiteSpace(p.Url)) throw new NoSourceException();
                    errors.Add("GitHub: dosya yok");
                }
                catch (Exception ex) { errors.Add("GitHub: " + Short(ex)); }
            }

            if (src != SourceGitHub && !string.IsNullOrWhiteSpace(p.Url))
            {
                string url = ctx.Expand(p.Url.Trim());
                bool ms = IsMicrosoftUrl(url);
                try { Retry(cancel, () => { Fetch(url, target, cancel, report, null, ms); return true; }); return; }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { errors.Add((ms ? "Microsoft: " : "Resmi adres: ") + Short(ex)); }
            }

            throw new Exception(errors.Count > 0 ? string.Join("; ", errors) : "indirme adresi yok");
        }

        /// <summary>Dosya GitHub'da yok ve indirme adresi de yok: hata sayılmaz (örn. Radmin VPN).</summary>
        class NoSourceException : Exception
        {
            public NoSourceException() : base("GitHub'da yok, indirme adresi de yazılmamış") { }
        }

        static string Short(Exception ex)
        {
            if (ex is WebException we && we.Response is HttpWebResponse r) return $"{(int)r.StatusCode} {r.StatusDescription}";
            return ex.Message;
        }

        static string UserAgent => "MetroKafeGenerals/" + GameContext.AppVersion;

        static HttpWebRequest Request(string url)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = UserAgent;
            req.Timeout = 30000;
            req.ReadWriteTimeout = 60000;
            req.AllowAutoRedirect = true;
            req.KeepAlive = false; // büyük indirmeden sonra sunucunun kapattığı bağlantı yeniden kullanılmasın
            return req;
        }

        // Bağlantı kopması gibi geçici hatalarda 3 kez dener; HTTP hataları (404 vb.) ve doğrulama hataları hemen geçer
        static T Retry<T>(CancellationToken cancel, Func<T> action)
        {
            for (int attempt = 1; ; attempt++)
            {
                try { return action(); }
                catch (Exception ex) when (attempt < 3 && !cancel.IsCancellationRequested &&
                                           ((ex is WebException we && we.Status != WebExceptionStatus.ProtocolError) || ex is IOException))
                {
                    if (cancel.WaitHandle.WaitOne(2000 * attempt)) throw new OperationCanceledException(cancel);
                }
            }
        }

        static bool IsMicrosoftUrl(string url)
        {
            try
            {
                string host = new Uri(url).Host.ToLowerInvariant();
                return host == "aka.ms" || host.EndsWith(".microsoft.com") || host == "microsoft.com";
            }
            catch { return false; }
        }

        /// <summary>.part dosyasına indirir, doğrular, sonra yerine taşır.</summary>
        static void Fetch(string url, string target, CancellationToken cancel, Action<string> report, string sha256, bool requireMicrosoft)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            string part = target + ".part";
            try
            {
                var req = Request(url);
                using (cancel.Register(() => req.Abort()))
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var input = resp.GetResponseStream())
                using (var output = File.Create(part))
                {
                    long total = resp.ContentLength, done = 0;
                    var buf = new byte[81920];
                    int n, lastPct = -1;
                    long lastMb = -1;
                    while ((n = input.Read(buf, 0, buf.Length)) > 0)
                    {
                        cancel.ThrowIfCancellationRequested();
                        output.Write(buf, 0, n);
                        done += n;
                        int pct = total > 0 ? (int)(done * 100 / total) : -1;
                        long mb = done >> 20;
                        if (pct != lastPct || (total <= 0 && mb != lastMb))
                        {
                            lastPct = pct; lastMb = mb;
                            report?.Invoke(total > 0 ? $"%{pct} ({mb} / {total >> 20} MB)" : $"{mb} MB");
                        }
                    }
                    if (total > 0 && done != total) throw new IOException("indirme yarım kaldı");
                }
                cancel.ThrowIfCancellationRequested();

                report?.Invoke("doğrulanıyor");
                if (sha256 != null)
                {
                    string actual;
                    using (var sha = SHA256.Create()) using (var fs = File.OpenRead(part))
                        actual = BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "");
                    if (!actual.Equals(sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("SHA-256 özeti tutmuyor");
                }
                string signer = VerifySignature(part);
                if (requireMicrosoft && signer.IndexOf("Microsoft Corporation", StringComparison.OrdinalIgnoreCase) < 0)
                    throw new InvalidDataException("imza Microsoft'a ait değil (" + signer + ")");

                if (File.Exists(target)) File.Delete(target);
                File.Move(part, target);
            }
            finally
            {
                try { if (File.Exists(part)) File.Delete(part); } catch { }
            }
        }

        // ------------------------------------------------------------------ Authenticode

        /// <summary>Dosyanın dijital imzasını Windows'a doğrulatır; imzalayanın adını döndürür, geçersizse istisna fırlatır.</summary>
        public static string VerifySignature(string file)
        {
            var fileInfo = new WINTRUST_FILE_INFO { cbStruct = (uint)Marshal.SizeOf(typeof(WINTRUST_FILE_INFO)), pcwszFilePath = file };
            IntPtr pFile = Marshal.AllocHGlobal(Marshal.SizeOf(fileInfo));
            try
            {
                Marshal.StructureToPtr(fileInfo, pFile, false);
                var data = new WINTRUST_DATA
                {
                    cbStruct = (uint)Marshal.SizeOf(typeof(WINTRUST_DATA)),
                    dwUIChoice = 2,            // WTD_UI_NONE
                    fdwRevocationChecks = 0,   // WTD_REVOKE_NONE
                    dwUnionChoice = 1,         // WTD_CHOICE_FILE
                    pFile = pFile,
                    dwStateAction = 0,
                    dwProvFlags = 0x1000,      // WTD_CACHE_ONLY_URL_RETRIEVAL: ağ beklemesin
                };
                var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
                int result = WinVerifyTrust(new IntPtr(-1), ref action, ref data);
                if (result != 0) throw new InvalidDataException($"dijital imza geçersiz (0x{result:X8})");
            }
            finally { Marshal.FreeHGlobal(pFile); }

            using (var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(file)))
                return cert.GetNameInfo(X509NameType.SimpleName, false);
        }

        [DllImport("wintrust.dll", CharSet = CharSet.Unicode)]
        static extern int WinVerifyTrust(IntPtr hwnd, ref Guid action, ref WINTRUST_DATA data);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WINTRUST_FILE_INFO
        {
            public uint cbStruct;
            public string pcwszFilePath;
            public IntPtr hFile;
            public IntPtr pgKnownSubject;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct WINTRUST_DATA
        {
            public uint cbStruct;
            public IntPtr pPolicyCallbackData;
            public IntPtr pSIPClientData;
            public uint dwUIChoice;
            public uint fdwRevocationChecks;
            public uint dwUnionChoice;
            public IntPtr pFile;
            public uint dwStateAction;
            public IntPtr hWVTStateData;
            public IntPtr pwszURLReference;
            public uint dwProvFlags;
            public uint dwUIContext;
            public IntPtr pSignatureSettings;
        }
    }
}
