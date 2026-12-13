using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace MetroKafe.GeneralsLauncher
{
    /// <summary>Geliştirme: --screenshot klasör  →  pencereleri PNG olarak çizer (hiçbir ayar değiştirmez).</summary>
    static class Screenshots
    {
        public static void Render(GameContext ctx, string dir)
        {
            Directory.CreateDirectory(dir);
            MainForm.Preview = true;
            using (var main = new MainForm(ctx)) Capture(main, Path.Combine(dir, "main.png"));
            using (var main = new MainForm(ctx)) { main.PreviewStates(); Capture(main, Path.Combine(dir, "main_busy.png")); }
            using (var main = new MainForm(ctx)) { main.PreviewDownload(); Capture(main, Path.Combine(dir, "main_download.png")); }
            foreach (SettingsForm.Page page in System.Enum.GetValues(typeof(SettingsForm.Page)))
                using (var f = new SettingsForm(ctx, page)) Capture(f, Path.Combine(dir, "settings_" + page + ".png"));
            foreach (SetupEditorForm.Tab tab in System.Enum.GetValues(typeof(SetupEditorForm.Tab)))
                using (var f = new SetupEditorForm(ctx, tab)) Capture(f, Path.Combine(dir, "setup_" + tab + ".png"));
            using (var f = new SetupEditorForm(ctx, SetupEditorForm.Tab.Registry))
            {
                f.Shown += (s, e) => f.Registry.PreviewTextMode();
                Capture(f, Path.Combine(dir, "setup_RegistryText.png"));
            }
        }

        static void Capture(Form f, string file)
        {
            f.StartPosition = FormStartPosition.Manual;
            f.Location = new Point(-5000, -5000);
            f.ShowInTaskbar = false;
            f.Show();
            Application.DoEvents();
            using (var bmp = new Bitmap(f.Width, f.Height))
            {
                f.DrawToBitmap(bmp, new Rectangle(Point.Empty, f.Size));
                bmp.Save(file, ImageFormat.Png);
            }
            f.Hide();
        }
    }
}
