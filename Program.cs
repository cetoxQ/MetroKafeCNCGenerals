using System;
using System.Windows.Forms;

namespace MetroKafe.GeneralsLauncher
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            string root = AppDomain.CurrentDomain.BaseDirectory;
            string screenshotDir = null;
            bool updateNow = false;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--root" && i + 1 < args.Length) root = args[++i];
                else if (args[i] == "--screenshot" && i + 1 < args.Length) screenshotDir = args[++i];
                else if (args[i] == "--update-now") updateNow = true;
            }

            var ctx = new GameContext(root);

            // Geliştirme amaçlı: pencereleri PNG olarak kaydedip çık
            if (screenshotDir != null)
            {
                Screenshots.Render(ctx, screenshotDir);
                return;
            }

            // Arayüzsüz güncelleme (toplu dağıtım için): sonucu log'a yazar, çıkış kodu 0 = güncel/güncellendi
            if (updateNow)
            {
                Updater.CleanupLeftovers(); // süreç hemen kapanacağı için arka planda değil, burada temizle
                Environment.ExitCode = UpdateSilently(ctx);
                return;
            }

            new System.Threading.Thread(Updater.CleanupLeftovers) { IsBackground = true }.Start();

            Application.ThreadException += (s, e) => ShowCrash(ctx, e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => ShowCrash(ctx, e.ExceptionObject as Exception);

            Application.Run(new MainForm(ctx));
        }

        static int UpdateSilently(GameContext ctx)
        {
            try
            {
                var up = new Updater(ctx);
                var rel = up.GetLatest(15000);
                if (!rel.IsNewer)
                {
                    ctx.Log.Write($"--update-now: güncel (v{GameContext.AppVersion}, yayında v{rel.Version})");
                    return 0;
                }
                up.DownloadAndInstall(rel, null);
                return 0;
            }
            catch (Exception ex)
            {
                ctx.Log.Write("--update-now başarısız: " + (ex is AggregateException ae ? ae.InnerException ?? ex : ex).Message);
                return 1;
            }
        }

        static void ShowCrash(GameContext ctx, Exception ex)
        {
            ctx.Log.Write("HATA: " + ex);
            MessageBox.Show("Beklenmeyen bir hata oluştu:\n\n" + ex?.Message, "MetroKafe Launcher",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
