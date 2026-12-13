using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace MetroKafe.GeneralsLauncher
{
    /// <summary>Tüm oyun (Options.ini) ve launcher ayarları + araçlar.</summary>
    class SettingsForm : Form
    {
        public enum Page { Display, Audio, Launch, System, Tools, Update }

        readonly GameContext ctx;
        readonly OptionsIni ini;
        readonly Dictionary<Page, Panel> pages = new Dictionary<Page, Panel>();
        readonly Dictionary<Page, Button> navButtons = new Dictionary<Page, Button>();
        readonly Panel content = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Back };
        readonly Label footerStatus = Theme.Label("", 9f, Theme.TextDim);
        readonly ToolTip toolTip = new ToolTip();
        Page current;
        Point dragStart;

        // Görüntü
        ComboBox cbResolution, cbLod, cbTexture, cbAntiAlias;
        ToggleSwitch tgWindowed, tgApplyGenerals;
        DarkSlider slGamma, slParticles;
        readonly List<(string key, ToggleSwitch toggle)> effectToggles = new List<(string, ToggleSwitch)>();

        // Ses & oyun
        DarkSlider slMusic, slSfx, slSfx3d, slVoice, slScroll;
        readonly List<(string key, ToggleSwitch toggle)> gameplayToggles = new List<(string, ToggleSwitch)>();
        ComboBox cbLanIp, cbOnlineIp;
        TextBox tbPlayerName;
        string originalPlayerName;

        // Başlatma
        ToggleSwitch tgQuick, tgNoShell, tgClose, tgReg, tgCmds, tgDocs, tgPrereq, tgLog, tgDownload;
        ComboBox cbDownloadSource;
        TextBox tbExtraArgs;
        Label lblCmdPreview;

        // Sistem
        TextBox tbDocs;
        FlowLayoutPanel statusList;

        // Güncelleme
        ToggleSwitch tgAutoUpdate;
        TextBox tbRepo, tbNotes;
        Label lblUpdateState, lblLastCheck;
        Button btnCheck, btnInstall, btnReleasePage;
        ProgressBar updateProgress;
        Updater.Release latest;

        public SettingsForm(GameContext ctx, Page startPage)
        {
            this.ctx = ctx;
            ini = OptionsIni.Load(ctx.ZhOptionsIni);

            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "Ayarlar";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(1000, 680);
            BackColor = Theme.Back;
            ForeColor = Theme.Text;
            Font = Theme.Ui(9.5f);
            ShowInTaskbar = false;
            KeyPreview = true;
            DoubleBuffered = true;

            Controls.Add(content);
            Controls.Add(BuildSidebar());
            Controls.Add(BuildFooter());
            Controls.Add(BuildHeader());

            pages[Page.Display] = BuildDisplayPage();
            pages[Page.Audio] = BuildAudioPage();
            pages[Page.Launch] = BuildLaunchPage();
            pages[Page.System] = BuildSystemPage();
            pages[Page.Tools] = BuildToolsPage();
            pages[Page.Update] = BuildUpdatePage();
            foreach (var p in pages.Values) { p.Visible = false; content.Controls.Add(p); }

            ResumeLayout(true);
            ShowPage(startPage);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); }
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var p = new Pen(Theme.Accent, 2)) e.Graphics.DrawRectangle(p, 1, 1, ClientSize.Width - 2, ClientSize.Height - 2);
        }

        // ================================================================== çerçeve

        Control BuildHeader()
        {
            var header = new Panel { Dock = DockStyle.Top, Height = 64, Width = ClientSize.Width, BackColor = Theme.Panel };
            header.Paint += (s, e) =>
            {
                using (var b = new LinearGradientBrush(new Rectangle(0, header.Height - 3, header.Width, 3), Theme.Accent, Theme.Panel, 0f))
                    e.Graphics.FillRectangle(b, 0, header.Height - 3, header.Width, 3);
            };
            var title = new Label { Text = "AYARLAR", Font = Theme.Head(18f), ForeColor = Theme.Accent, AutoSize = true, Location = new Point(22, 10), BackColor = Color.Transparent };
            var sub = Theme.Label("Command & Conquer Generals: Zero Hour  •  " + ctx.Root, 8.5f, Theme.TextDim);
            sub.Location = new Point(25, 40);
            var close = Theme.Button("✕");
            close.Size = new Size(44, 36);
            close.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            close.Location = new Point(ClientSize.Width - 58, 14);
            close.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            header.Controls.AddRange(new Control[] { title, sub, close });

            // başlıktan pencereyi sürükle
            MouseEventHandler down = (s, e) => dragStart = e.Location;
            MouseEventHandler move = (s, e) => { if (e.Button == MouseButtons.Left) Location = new Point(Location.X + e.X - dragStart.X, Location.Y + e.Y - dragStart.Y); };
            foreach (Control c in new Control[] { header, title, sub }) { c.MouseDown += down; c.MouseMove += move; }
            return header;
        }

        Control BuildSidebar()
        {
            var side = new Panel { Dock = DockStyle.Left, Width = 210, BackColor = Theme.Panel, Padding = new Padding(12, 18, 12, 12) };
            var items = new (Page page, string text)[]
            {
                (Page.Display, "🖥   Görüntü"),
                (Page.Audio, "🔊   Ses && Oynanış"),
                (Page.Launch, "🚀   Başlatma"),
                (Page.System, "🛠   Sistem"),
                (Page.Tools, "⚠   Araçlar"),
                (Page.Update, "⟳   Güncelleme"),
            };
            int y = 18;
            foreach (var (page, text) in items)
            {
                var b = new Button
                {
                    Text = text,
                    TextAlign = ContentAlignment.MiddleLeft,
                    FlatStyle = FlatStyle.Flat,
                    Font = Theme.Ui(10.5f),
                    ForeColor = Theme.Text,
                    BackColor = Theme.Panel,
                    Bounds = new Rectangle(12, y, 186, 44),
                    Cursor = Cursors.Hand,
                    Padding = new Padding(10, 0, 0, 0),
                    UseVisualStyleBackColor = false
                };
                b.FlatAppearance.BorderSize = 0;
                b.FlatAppearance.MouseOverBackColor = Theme.PanelLight;
                b.Click += (s, e) => ShowPage(page);
                navButtons[page] = b;
                side.Controls.Add(b);
                y += 50;
            }
            return side;
        }

        Control BuildFooter()
        {
            var footer = new Panel { Dock = DockStyle.Bottom, Height = 64, Width = ClientSize.Width, BackColor = Theme.Panel };
            var save = Theme.Button("KAYDET", true);
            var cancel = Theme.Button("İptal");
            save.Anchor = cancel.Anchor = AnchorStyles.Right | AnchorStyles.Top;
            save.Location = new Point(ClientSize.Width - 154, 15);
            cancel.Location = new Point(ClientSize.Width - 294, 15);
            save.Click += (s, e) => SaveAll();
            cancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            footerStatus.Location = new Point(228, 24);
            footerStatus.AutoSize = false;
            footerStatus.Size = new Size(ClientSize.Width - 540, 20);
            footerStatus.AutoEllipsis = true;
            footer.Controls.AddRange(new Control[] { footerStatus, cancel, save });
            return footer;
        }

        void ShowPage(Page page)
        {
            current = page;
            foreach (var kv in pages) kv.Value.Visible = kv.Key == page;
            foreach (var kv in navButtons)
            {
                bool active = kv.Key == page;
                kv.Value.BackColor = active ? Theme.PanelLight : Theme.Panel;
                kv.Value.ForeColor = active ? Theme.Accent : Theme.Text;
                kv.Value.Font = Theme.Ui(10.5f, active ? FontStyle.Bold : FontStyle.Regular);
            }
            if (page == Page.System) RefreshStatus();
        }

        void SetFooter(string text, Color? color = null)
        {
            if (InvokeRequired) { BeginInvoke(new Action(() => SetFooter(text, color))); return; }
            footerStatus.Text = text;
            footerStatus.ForeColor = color ?? Theme.TextDim;
        }

        // ================================================================== sayfa oluşturucu

        class PageBuilder
        {
            public readonly Panel Panel = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Back, Padding = new Padding(0, 0, 0, 20) };
            int y = 14;
            const int X = 30, LabelW = 200, CtlX = X + LabelW + 12;
            public const int CtlW = 400;

            public void Section(string title)
            {
                y += 12;
                var l = new Label { Text = title.ToUpper(new System.Globalization.CultureInfo("tr-TR")), Font = Theme.Head(11f), ForeColor = Theme.Accent, AutoSize = true, Location = new Point(X, y), BackColor = Color.Transparent };
                var line = new Panel { BackColor = Theme.Border, Location = new Point(X, y + 26), Size = new Size(720, 1) };
                Panel.Controls.Add(l);
                Panel.Controls.Add(line);
                y += 38;
            }

            public T Row<T>(string label, T control, string hint = null) where T : Control
            {
                var l = Theme.Label(label, 9.75f);
                control.Location = new Point(CtlX, y + 2);
                if (control.Width > CtlW || control is ComboBox || control is DarkSlider) control.Width = CtlW;
                // etiketi kontrolün dikey ortasına hizala
                l.Location = new Point(X, control.Top + (control.Height - l.PreferredHeight) / 2);
                Panel.Controls.Add(l);
                Panel.Controls.Add(control);
                int h = Math.Max(control.Height, 28);
                if (hint != null)
                {
                    var hl = Theme.Label(hint, 8.5f, Theme.TextDim);
                    hl.MaximumSize = new Size(480, 0);
                    hl.Location = new Point(CtlX, y + h + 4);
                    Panel.Controls.Add(hl);
                    h += hl.PreferredHeight + 6;
                }
                y += h + 12;
                return control;
            }

            /// <summary>Kontrolü etiket sütununa hizalı, etiketsiz ekler.</summary>
            public T Wide<T>(T control, int x = X) where T : Control
            {
                control.Location = new Point(x, y);
                Panel.Controls.Add(control);
                y += control.Height + 10;
                return control;
            }

            public void Toggles(IEnumerable<ToggleSwitch> toggles, int columns = 2)
            {
                int i = 0, colW = 360;
                foreach (var t in toggles)
                {
                    t.Width = columns == 1 ? 700 : colW - 20;
                    t.Location = new Point(X + (i % columns) * colW, y);
                    Panel.Controls.Add(t);
                    if (i % columns == columns - 1) y += 36;
                    i++;
                }
                if (i % columns != 0) y += 36;
                y += 4;
            }

            public void Hint(string text)
            {
                var l = Theme.Label(text, 8.75f, Theme.TextDim);
                l.Location = new Point(X, y);
                l.MaximumSize = new Size(720, 0);
                Panel.Controls.Add(l);
                y += l.PreferredHeight + 10;
            }

            public void Space(int h) => y += h;
            public int Y => y;
        }

        static DarkSlider Slider(int min, int max, int value, string suffix = "")
        {
            var s = new DarkSlider { Minimum = min, Maximum = max, Suffix = suffix };
            s.Value = value;
            return s;
        }

        static void SelectByTag(ComboBox cb, string tag, string fallbackText)
        {
            for (int i = 0; i < cb.Items.Count; i++)
                if (((Item)cb.Items[i]).Value.Equals(tag, StringComparison.OrdinalIgnoreCase)) { cb.SelectedIndex = i; return; }
            // bilinmeyen değeri kaybetme
            cb.Items.Add(new Item(tag, fallbackText ?? tag));
            cb.SelectedIndex = cb.Items.Count - 1;
        }

        class Item
        {
            public readonly string Value, Text;
            public Item(string value, string text) { Value = value; Text = text; }
            public override string ToString() => Text;
        }

        static string ValueOf(ComboBox cb) => (cb.SelectedItem as Item)?.Value ?? "";

        // ================================================================== Görüntü

        Panel BuildDisplayPage()
        {
            var b = new PageBuilder();
            b.Section("Ekran");

            cbResolution = Theme.Combo(PageBuilder.CtlW);
            foreach (var r in DisplayModes.Get())
                cbResolution.Items.Add(new Item($"{r.Width} {r.Height}", $"{r.Width} × {r.Height}"));
            string res = ini.Get("Resolution", "1920 1080");
            SelectByTag(cbResolution, res, res.Replace(" ", " × ") + "  (mevcut)");
            b.Row("Çözünürlük", cbResolution);

            tgWindowed = b.Row("Pencere modu", new ToggleSwitch("Oyunu pencerede aç (-win)") { Checked = ctx.Config.Windowed });
            slGamma = b.Row("Parlaklık (gamma)", Slider(0, 100, ini.GetInt("Gamma", 50)));

            b.Section("Grafik kalitesi");
            cbLod = Theme.Combo(PageBuilder.CtlW);
            cbLod.Items.AddRange(new object[] { new Item("Low", "Düşük"), new Item("Medium", "Orta"), new Item("High", "Yüksek"), new Item("Custom", "Özel (aşağıdaki efektler)") });
            SelectByTag(cbLod, ini.Get("StaticGameLOD", "High"), null);
            b.Row("Detay seviyesi", cbLod, "Efekt ayarlarının geçerli olması için \"Özel\" seçili olmalı.");

            cbTexture = Theme.Combo(PageBuilder.CtlW);
            cbTexture.Items.AddRange(new object[] { new Item("0", "Yüksek"), new Item("1", "Orta"), new Item("2", "Düşük") });
            SelectByTag(cbTexture, ini.Get("TextureReduction", "0"), null);
            b.Row("Doku kalitesi", cbTexture);

            cbAntiAlias = Theme.Combo(PageBuilder.CtlW);
            // Oyun kaynağı (OptionsMenu.cpp): 0=Kapalı, 1=Düşük, 2=Yüksek; başka değerleri 0 sayar
            cbAntiAlias.Items.AddRange(new object[] { new Item("0", "Kapalı"), new Item("1", "Düşük"), new Item("2", "Yüksek") });
            string aa = ini.Get("AntiAliasing", "0");
            SelectByTag(cbAntiAlias, aa == "1" || aa == "2" ? aa : "0", null);
            b.Row("Kenar yumuşatma", cbAntiAlias);

            slParticles = b.Row("Maks. parçacık", Slider(100, 5000, ini.GetInt("MaxParticleCount", 2500)));

            b.Section("Efektler");
            var effects = new (string key, string text)[]
            {
                ("UseShadowVolumes", "3D gölgeler"),
                ("UseShadowDecals", "Zemin gölgeleri"),
                ("ShowTrees", "Ağaçlar"),
                ("UseCloudMap", "Bulut gölgeleri"),
                ("UseLightMap", "Arazi ışıklandırması"),
                ("ShowSoftWaterEdge", "Yumuşak su kenarı"),
                ("ExtraAnimations", "Ek animasyonlar"),
                ("HeatEffects", "Isı dalgalanması"),
                ("BuildingOcclusion", "Bina arkası birim silueti"),
                ("DynamicLOD", "Dinamik detay (FPS düşünce azalt)"),
            };
            foreach (var (key, text) in effects)
            {
                var t = new ToggleSwitch(text) { Checked = ini.GetBool(key, true) };
                t.CheckedChanged += (s, e) => { SelectByTag(cbLod, "Custom", null); };
                effectToggles.Add((key, t));
            }
            b.Toggles(effectToggles.Select(t => t.toggle));

            b.Section("Uygulama");
            tgApplyGenerals = new ToggleSwitch("Görüntü ve ses ayarlarını Generals (ana oyun) için de uygula") { Checked = ctx.Config.ApplyToGenerals };
            b.Toggles(new[] { tgApplyGenerals }, 1);
            return b.Panel;
        }

        // ================================================================== Ses & oynanış

        Panel BuildAudioPage()
        {
            var b = new PageBuilder();
            b.Section("Oyuncu");
            originalPlayerName = PlayerName.Read(ctx.ZhNetworkIni);
            tbPlayerName = Theme.TextBox(PageBuilder.CtlW);
            tbPlayerName.MaxLength = PlayerName.MaxLength;
            tbPlayerName.Text = originalPlayerName;
            b.Row("LAN oyuncu adı", tbPlayerName, $"Boş bırakılırsa bilgisayar adı ({Environment.MachineName}) kullanılır. En fazla {PlayerName.MaxLength} karakter.");

            b.Section("Ses");
            slMusic = b.Row("Müzik", Slider(0, 100, ini.GetInt("MusicVolume", 55), "%"));
            slSfx = b.Row("Efektler", Slider(0, 100, ini.GetInt("SFXVolume", 71), "%"));
            slSfx3d = b.Row("3D efektler", Slider(0, 100, ini.GetInt("SFX3DVolume", 79), "%"));
            slVoice = b.Row("Konuşmalar", Slider(0, 100, ini.GetInt("VoiceVolume", 70), "%"));

            b.Section("Oynanış");
            slScroll = b.Row("Kamera kaydırma hızı", Slider(0, 100, ini.GetInt("ScrollFactor", 50)));
            var gp = new (string key, string text, bool def)[]
            {
                ("Retaliation", "Birimler saldırıya karşılık versin", true),
                ("UseDoubleClickAttackMove", "Çift tık = saldırarak ilerle", false),
                ("UseAlternateMouse", "Alternatif mouse (sol tık komut)", false),
                ("LanguageFilter", "Sohbet küfür filtresi", false),
            };
            foreach (var (key, text, def) in gp)
                gameplayToggles.Add((key, new ToggleSwitch(text) { Checked = ini.GetBool(key, def) }));
            b.Toggles(gameplayToggles.Select(t => t.toggle));

            b.Section("Ağ");
            var ips = LocalAddresses();
            cbLanIp = Theme.Combo(PageBuilder.CtlW);
            cbOnlineIp = Theme.Combo(PageBuilder.CtlW);
            foreach (var cb in new[] { cbLanIp, cbOnlineIp })
            {
                cb.Items.Add(new Item("0.0.0.0", "Otomatik"));
                foreach (var ip in ips) cb.Items.Add(ip);
            }
            SelectByTag(cbLanIp, ini.Get("IPAddress", "0.0.0.0"), ini.Get("IPAddress") + "  (bu bilgisayarda yok)");
            SelectByTag(cbOnlineIp, ini.Get("GameSpyIPAddress", "0.0.0.0"), ini.Get("GameSpyIPAddress") + "  (bu bilgisayarda yok)");
            b.Row("LAN IP adresi", cbLanIp, "Radmin VPN ile oynarken 26.x.x.x adresini seçin; oyuncular lobide birbirini görmezse buradan düzeltin.");
            b.Row("Online IP adresi", cbOnlineIp);
            return b.Panel;
        }

        static List<Item> LocalAddresses()
        {
            var list = new List<Item>();
            try
            {
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (var a in nic.GetIPProperties().UnicastAddresses)
                        if (a.Address.AddressFamily == AddressFamily.InterNetwork)
                            list.Add(new Item(a.Address.ToString(), $"{a.Address}   ({nic.Name})"));
                }
            }
            catch { }
            return list;
        }

        // ================================================================== Başlatma

        Panel BuildLaunchPage()
        {
            var c = ctx.Config;
            var b = new PageBuilder();
            b.Section("Oyun parametreleri");
            tgQuick = new ToggleSwitch("Açılış videolarını atla (-quickstart)") { Checked = c.QuickStart };
            tgNoShell = new ToggleSwitch("Menü arkasındaki savaş haritasını kapat (-noshellmap)") { Checked = c.NoShellMap };
            b.Toggles(new[] { tgQuick, tgNoShell }, 1);
            tbExtraArgs = b.Row("Ek parametreler", Theme.TextBox(PageBuilder.CtlW), "Örn: -xres 1600 -yres 900   (boşluklarla ayırın)");
            tbExtraArgs.Text = c.ExtraArgs;
            lblCmdPreview = b.Wide(Theme.Label("", 8.75f, Theme.Ok));
            lblCmdPreview.MaximumSize = new Size(720, 0);
            EventHandler upd = (s, e) => UpdateCmdPreview();
            tgQuick.CheckedChanged += upd; tgNoShell.CheckedChanged += upd; tbExtraArgs.TextChanged += upd; tgWindowed.CheckedChanged += upd;
            UpdateCmdPreview();

            b.Section("Launcher");
            tgClose = new ToggleSwitch("Oyun başlayınca launcher'ı kapat") { Checked = c.CloseAfterLaunch };
            b.Toggles(new[] { tgClose }, 1);

            b.Section("Her başlatmada yapılacaklar");
            var s = ctx.Config.Setup;
            tgReg = new ToggleSwitch($"Registry kayıtlarını yaz ({s.Registry.Count} değer)") { Checked = c.ApplyRegistry };
            tgDocs = new ToggleSwitch($"Klasör bağlantılarını kur ({s.Links.Count} bağlantı)") { Checked = c.LinkDocuments };
            tgPrereq = new ToggleSwitch($"Eksik ön gereksinimleri kur ({s.Prerequisites.Count} program)") { Checked = c.InstallPrerequisites };
            tgCmds = new ToggleSwitch($"Komutları çalıştır ({string.Join(", ", s.Commands.Select(x => x.Name).Distinct().Take(3))}{(s.Commands.Count > 3 ? "..." : "")})") { Checked = c.RunCommands };
            b.Toggles(new[] { tgReg, tgDocs, tgPrereq, tgCmds }, 1);
            b.Hint("Kafe bilgisayarları yeniden başlatıldığında sıfırlandığı için bu adımların açık kalması önerilir. Kurulumlar yalnızca eksikse yapılır. " +
                   "Her adımın ne yapacağını Araçlar sayfasındaki ⚙ düğmelerinden düzenleyebilirsiniz.");
            var edit = Theme.Button("⚙  Kurulum ayarlarını düzenle");
            edit.Width = 260;
            edit.Click += (sender, e) => OpenSetupEditor(SetupEditorForm.Tab.Registry);
            b.Wide(edit);

            b.Section("Ön gereksinim indirme");
            tgDownload = new ToggleSwitch("Eksik kurulum dosyalarını açılışta indir") { Checked = c.DownloadPrereqs };
            b.Toggles(new[] { tgDownload }, 1);
            cbDownloadSource = Theme.Combo(PageBuilder.CtlW);
            cbDownloadSource.Items.AddRange(new object[]
            {
                new Item(PrereqDownloader.SourceBoth, "GitHub, olmazsa Microsoft (resmi adres)"),
                new Item(PrereqDownloader.SourceGitHub, "Yalnızca GitHub"),
                new Item(PrereqDownloader.SourceOfficial, "Yalnızca Microsoft (resmi adres)"),
            });
            SelectByTag(cbDownloadSource, string.IsNullOrWhiteSpace(c.DownloadSource) ? PrereqDownloader.SourceBoth : c.DownloadSource, null);
            b.Row("İndirme kaynağı", cbDownloadSource,
                $"Dosyalar .\\{SetupConfig.PrereqFolder}\\ klasörüne iner. GitHub'dakiler SHA-256 ile, hepsi dijital imzayla doğrulanır. " +
                "Resmi adresler Ön gereksinimler ⚙ listesindeki \"İndirme adresi\" sütunundan değiştirilebilir.");
            int missing = PrereqDownloader.Missing(ctx).Count;
            var dl = Theme.Button(missing > 0 ? $"⬇  Eksikleri şimdi indir ({missing} dosya)" : "⬇  Eksik dosya yok");
            dl.Width = 260;
            dl.Enabled = missing > 0;
            dl.Click += (sender, e) =>
            {
                dl.Enabled = false;
                PrereqDownloader.Instance.StartMissing(ctx);
                SetFooter("İndirme başladı — durumu ana ekranın sağ altında görebilirsiniz", Theme.Accent);
            };
            b.Wide(dl);
            return b.Panel;
        }

        void UpdateCmdPreview()
        {
            var tmp = new LauncherConfig { QuickStart = tgQuick.Checked, NoShellMap = tgNoShell.Checked, Windowed = tgWindowed.Checked, ExtraArgs = tbExtraArgs.Text };
            string args = GameSetup.BuildGameArgs(tmp);
            lblCmdPreview.Text = "▶  generals.exe " + (args.Length > 0 ? args : "(parametresiz)");
        }

        // ================================================================== Sistem

        Panel BuildSystemPage()
        {
            var b = new PageBuilder();
            b.Section("Klasörler");

            var tbRoot = Theme.TextBox(PageBuilder.CtlW - 90);
            tbRoot.ReadOnly = true;
            tbRoot.Text = ctx.Root;
            b.Row("Oyun klasörü", tbRoot);
            AttachButton(tbRoot, "Aç", () => Process.Start("explorer.exe", "\"" + ctx.Root + "\""));

            tbDocs = Theme.TextBox(PageBuilder.CtlW - 90);
            tbDocs.Text = ctx.Config.DocumentsPath;
            b.Row("Belgeler klasörü", tbDocs, "Boş bırakılırsa otomatik: " + Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            AttachButton(tbDocs, "Gözat", () =>
            {
                using (var d = new FolderBrowserDialog { Description = "Belgeler klasörünü seçin", SelectedPath = ctx.DocumentsDir })
                    if (d.ShowDialog(this) == DialogResult.OK) tbDocs.Text = d.SelectedPath;
            });

            tgLog = b.Row("Günlük", new ToggleSwitch($"MetroKafeLauncher.log tut (son {Logger.MaxLines} satır)") { Checked = ctx.Config.EnableLog, Width = 400 });

            b.Section("Durum");
            statusList = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoSize = true,
                BackColor = Color.Transparent,
                MinimumSize = new Size(720, 10)
            };
            b.Wide(statusList);
            var refresh = Theme.Button("↻  Yenile");
            refresh.Click += (s, e) => RefreshStatus();
            statusList.SizeChanged += (s, e) => refresh.Top = statusList.Bottom + 10;
            b.Wide(refresh, 30);
            return b.Panel;
        }

        void AttachButton(TextBox box, string text, Action click)
        {
            var btn = Theme.Button(text);
            btn.Size = new Size(80, box.Height + 2);
            btn.Location = new Point(box.Right + 10, box.Top - 1);
            btn.Click += (s, e) => click();
            box.Parent.Controls.Add(btn);
        }

        void RefreshStatus()
        {
            statusList.SuspendLayout();
            statusList.Controls.Clear();
            footerStatus.Text = "";
            var setup = new GameSetup(ctx);

            void Add(bool ok, string text, string detail = null)
            {
                var row = new Label
                {
                    AutoSize = true,
                    Font = Theme.Ui(9.75f),
                    ForeColor = ok ? Theme.Ok : Theme.Bad,
                    UseMnemonic = false,
                    Text = (ok ? "✔  " : "✖  ") + text + (detail != null ? "   —   " + detail : ""),
                    Margin = new Padding(0, 3, 0, 3),
                    BackColor = Color.Transparent
                };
                statusList.Controls.Add(row);
            }

            var s = ctx.Config.Setup;
            Add(GameContext.IsAdmin, "Yönetici yetkisi", GameContext.IsAdmin ? null : "registry ve kurulumlar çalışmaz");
            Add(File.Exists(ctx.ZhExe), "Zero Hour (generals.exe)");
            Add(File.Exists(ctx.GenOnlineExe), "Generals:Online istemcisi");

            int regOk = s.Registry.Count(e => setup.RegistryStatus(e) == true);
            Add(regOk == s.Registry.Count, $"Registry: {regOk} / {s.Registry.Count} değer doğru", regOk == s.Registry.Count ? null : "başlatınca yazılır");
            foreach (var l in s.Links)
            {
                bool ok = setup.LinkStatus(l);
                Add(ok, "Bağlantı: " + Path.GetFileName(ctx.Expand(l.Link).TrimEnd('\\')), ok ? null : "başlatınca kurulur");
            }
            foreach (var p in s.Prerequisites)
            {
                bool inst = setup.PrereqInstalled(p);
                Add(inst, p.Name, inst ? null : File.Exists(ctx.Expand(p.File)) ? $"{Modes.ToFriendly(p.Modes)} başlatılınca kurulur"
                    : ctx.Config.DownloadPrereqs && PrereqDownloader.HasSource(ctx, p) ? "kurulum dosyası indirilecek" : "kurulum dosyası yok: " + p.File);
            }
            // Ön gereksinimle kurulacak programlar (örn. Radmin) henüz yoksa hata sayılmaz
            var willInstall = new HashSet<string>(s.Prerequisites.Select(p => ctx.Expand(p.CheckValue)), StringComparer.OrdinalIgnoreCase);
            foreach (var c in s.Commands.Where(c => !File.Exists(ctx.Expand(c.File)) && !willInstall.Contains(ctx.Expand(c.File))))
                Add(false, "Komut: " + c.Name, "program bulunamadı: " + c.File);
            statusList.ResumeLayout(true);
        }

        // ================================================================== Güncelleme

        Panel BuildUpdatePage()
        {
            var b = new PageBuilder();
            b.Section("Launcher sürümü");

            var current = Theme.Label("v" + GameContext.AppVersion, 13f, Theme.Text, FontStyle.Bold);
            b.Row("Yüklü sürüm", current);
            lblUpdateState = b.Row("Durum", Theme.Label("Henüz kontrol edilmedi", 10f, Theme.TextDim));
            lblLastCheck = b.Row("Son kontrol", Theme.Label(string.IsNullOrEmpty(ctx.Config.LastUpdateCheck) ? "—" : ctx.Config.LastUpdateCheck, 9.5f, Theme.TextDim));

            btnCheck = Theme.Button("⟳  Şimdi kontrol et");
            btnCheck.Width = 180;
            btnInstall = Theme.Button("⬇  Güncelle", true);
            btnInstall.Width = 160;
            btnInstall.Enabled = false;
            btnReleasePage = Theme.Button("Sürüm sayfası");
            btnReleasePage.Width = 140;
            btnReleasePage.Enabled = false;
            var row = new FlowLayoutPanel { Size = new Size(720, 36), BackColor = Color.Transparent, WrapContents = false, Margin = Padding.Empty };
            btnCheck.Margin = btnInstall.Margin = btnReleasePage.Margin = new Padding(0, 0, 10, 0);
            row.Controls.AddRange(new Control[] { btnCheck, btnInstall, btnReleasePage });
            b.Wide(row);

            updateProgress = b.Wide(new ProgressBar { Width = 720, Height = 8, Visible = false, Style = ProgressBarStyle.Continuous });

            tbNotes = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Theme.Panel,
                ForeColor = Theme.Text,
                Font = Theme.Ui(9.25f),
                Size = new Size(720, 130),
                Text = "Yenilikler burada görünecek."
            };
            b.Wide(tbNotes);

            b.Section("Ayarlar");
            tgAutoUpdate = new ToggleSwitch("Açılışta güncellemeleri otomatik kontrol et") { Checked = ctx.Config.AutoCheckUpdates };
            b.Toggles(new[] { tgAutoUpdate }, 1);
            tbRepo = Theme.TextBox(PageBuilder.CtlW);
            tbRepo.Text = ctx.Config.UpdateRepo;
            b.Row("GitHub deposu", tbRepo, "Güncellemeler bu deponun Releases bölümünden alınır (kullanıcı/depo).");

            btnCheck.Click += (s, e) => CheckUpdate();
            btnInstall.Click += (s, e) => InstallUpdate();
            btnReleasePage.Click += (s, e) => { if (latest?.PageUrl != null) Process.Start(latest.PageUrl); };
            return b.Panel;
        }

        void CheckUpdate()
        {
            ctx.Config.UpdateRepo = tbRepo.Text.Trim();
            btnCheck.Enabled = btnInstall.Enabled = false;
            SetUpdateState("Kontrol ediliyor...", Theme.Accent);
            new Thread(() =>
            {
                Updater.Release rel = null;
                string error = null;
                try { rel = new Updater(ctx).GetLatest(); }
                catch (Exception ex)
                {
                    error = ex is System.Net.WebException we && (we.Response as System.Net.HttpWebResponse)?.StatusCode == System.Net.HttpStatusCode.NotFound
                        ? "Depoda yayınlanmış sürüm bulunamadı."
                        : "Bağlanılamadı: " + ex.Message;
                    ctx.Log.Write("Güncelleme kontrolü: " + ex.Message);
                }
                BeginInvoke(new Action(() =>
                {
                    btnCheck.Enabled = true;
                    lblLastCheck.Text = string.IsNullOrEmpty(ctx.Config.LastUpdateCheck) ? "—" : ctx.Config.LastUpdateCheck;
                    if (error != null) { SetUpdateState(error, Theme.Bad); return; }

                    latest = rel;
                    btnReleasePage.Enabled = rel.PageUrl != null;
                    string date = rel.Published == default ? "" : "  •  " + rel.Published.ToLocalTime().ToString("dd.MM.yyyy");
                    tbNotes.Text = $"{rel.Name}{date}\r\n\r\n{(string.IsNullOrWhiteSpace(rel.Notes) ? "(Not yok)" : rel.Notes.Replace("\r\n", "\n").Replace("\n", "\r\n"))}";
                    if (rel.IsNewer && rel.ExeUrl != null)
                    {
                        SetUpdateState($"Yeni sürüm var: v{rel.Version}", Theme.Accent);
                        btnInstall.Enabled = true;
                    }
                    else if (rel.IsNewer) SetUpdateState($"v{rel.Version} yayında ama indirilebilir exe yok", Theme.Bad);
                    else SetUpdateState("Launcher güncel ✔", Theme.Ok);
                }));
            }) { IsBackground = true }.Start();
        }

        void InstallUpdate()
        {
            if (latest == null) return;
            if (MessageBox.Show(this, $"v{latest.Version} indirilip kurulacak ve launcher yeniden başlatılacak.\nDevam edilsin mi?",
                    "Güncelleme", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

            btnInstall.Enabled = btnCheck.Enabled = false;
            updateProgress.Visible = true;
            updateProgress.Value = 0;
            SetUpdateState("İndiriliyor...", Theme.Accent);
            var rel = latest;
            new Thread(() =>
            {
                try
                {
                    string exe = new Updater(ctx).DownloadAndInstall(rel, p => BeginInvoke(new Action(() => updateProgress.Value = Math.Max(0, Math.Min(100, p)))));
                    BeginInvoke(new Action(() =>
                    {
                        SetUpdateState("Kuruldu, yeniden başlatılıyor...", Theme.Ok);
                        Updater.Restart(exe);
                    }));
                }
                catch (Exception ex)
                {
                    var inner = ex is AggregateException ae ? ae.InnerException ?? ex : ex;
                    ctx.Log.Write("Güncelleme başarısız: " + inner);
                    BeginInvoke(new Action(() =>
                    {
                        updateProgress.Visible = false;
                        btnInstall.Enabled = btnCheck.Enabled = true;
                        SetUpdateState("Güncelleme başarısız: " + inner.Message, Theme.Bad);
                    }));
                }
            }) { IsBackground = true }.Start();
        }

        void SetUpdateState(string text, Color color)
        {
            lblUpdateState.Text = text;
            lblUpdateState.ForeColor = color;
        }

        // ================================================================== Araçlar

        Panel BuildToolsPage()
        {
            var b = new PageBuilder();
            b.Section("Araçlar");
            var grid = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, BackColor = Color.Transparent, Width = 730 };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 365));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 365));

            var setup = new GameSetup(ctx, t => SetFooter(t));
            void Tool(string title, string desc, Action action, bool background = true, SetupEditorForm.Tab? settings = null)
            {
                var cell = new Panel { Size = new Size(350, 86), Margin = new Padding(0, 0, 15, 14), BackColor = Theme.Panel };
                cell.Paint += (s, e) => { using (var p = new Pen(Theme.Border)) e.Graphics.DrawRectangle(p, 0, 0, cell.Width - 1, cell.Height - 1); };
                var btn = Theme.Button(title);
                btn.Location = new Point(12, 12);
                btn.Size = new Size(settings == null ? 326 : 280, 34);
                btn.TextAlign = ContentAlignment.MiddleLeft;
                var d = Theme.Label(desc, 8.5f, Theme.TextDim);
                d.Location = new Point(14, 54);
                d.MaximumSize = new Size(326, 34);
                btn.Click += (s, e) => RunTool(btn, title, action, background);
                cell.Controls.Add(btn);
                cell.Controls.Add(d);
                if (settings != null)
                {
                    // ⚙: bu aracın ne yapacağını düzenle
                    var gear = Theme.Button("⚙");
                    gear.Font = Theme.Ui(12f);
                    gear.Location = new Point(298, 12);
                    gear.Size = new Size(40, 34);
                    gear.ForeColor = Theme.Accent;
                    toolTip.SetToolTip(gear, "Ayarlar: ne yapılacağını düzenle");
                    gear.Click += (s, e) => OpenSetupEditor(settings.Value);
                    cell.Controls.Add(gear);
                }
                grid.Controls.Add(cell);
            }

            Tool("▶  Kurulumu şimdi uygula", "Registry, klasör bağlantıları ve komutları oyunu açmadan uygular.", () => setup.PrepareAll(), settings: SetupEditorForm.Tab.Registry);
            Tool("📦  Ön gereksinimleri kur", ".NET, Visual C++, Radmin VPN gibi eksik programları kurar.", () => setup.InstallPrerequisites(ModeMask.All), settings: SetupEditorForm.Tab.Prerequisites);
            Tool("🔍  Dosya bütünlüğü (MD5)", "Oyun dosyalarını MetroKafeHash.md5 listesine göre kontrol eder.", () => { using (var f = new Md5Form(ctx)) f.ShowDialog(this); }, false);
            Tool("↶  Kurulumu geri al", "Bağlantıları ve registry kayıtlarını kaldırır. Kayıt/harita dosyalarına dokunmaz.", UndoSetup, false);
            Tool("🩹  GenPatcher", "Oyun yamaları, çözünürlük ve uyumluluk düzeltmeleri.", () => StartExe(Path.Combine(ctx.Root, "GenPatcher.exe")), false);
            Tool("🗺  World Builder", "Zero Hour harita editörü.", () => StartExe(Path.Combine(ctx.ZhDir, "WorldBuilder.exe")), false);
            Tool("🖱  Masaüstü kısayolu", "Bu launcher için masaüstüne kısayol oluşturur.", () => SetFooter("Kısayol oluşturuldu: " + setup.CreateDesktopShortcut(), Theme.Ok));
            Tool("🛡  Defender istisnası", "Oyun klasörünü Windows Defender taramasından hariç tutar.", () => setup.AddDefenderExclusion());
            Tool("📄  Launcher günlüğü", "MetroKafeLauncher.log dosyasını açar.", () => StartExe(Path.Combine(ctx.Root, "MetroKafeLauncher.log")), false);
            Tool("📁  Kayıt / harita klasörü", "Zero Hour Data klasörünü (kayıtlar, haritalar, replay) açar.", () => Process.Start("explorer.exe", "\"" + ctx.ZhDataSource + "\""), false);

            b.Wide(grid);
            return b.Panel;
        }

        void OpenSetupEditor(SetupEditorForm.Tab tab)
        {
            using (var f = new SetupEditorForm(ctx, tab))
                if (f.ShowDialog(this) == DialogResult.OK) SetFooter("Kurulum ayarları kaydedildi", Theme.Ok);
            if (current == Page.System) RefreshStatus();
        }

        void UndoSetup()
        {
            var s = ctx.Config.Setup;
            if (MessageBox.Show(this,
                    $"{s.Links.Count} klasör bağlantısı ve {s.Registry.Count} registry değeri kaldırılacak.\n\n" +
                    "Bağlantıların gösterdiği klasörlere (kayıtlar, haritalar) ve kurulu programlara dokunulmaz.\n" +
                    "Oyunu tekrar başlattığınızda hepsi yeniden kurulur.\n\nDevam edilsin mi?",
                    "Kurulumu geri al", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            try
            {
                new GameSetup(ctx, t => SetFooter(t)).Undo();
                SetFooter("Kurulum geri alındı", Theme.Ok);
            }
            catch (Exception ex) { SetFooter("Hata: " + ex.Message, Theme.Bad); }
        }

        void StartExe(string path)
        {
            if (!File.Exists(path)) { SetFooter("Bulunamadı: " + path, Theme.Bad); return; }
            Process.Start(new ProcessStartInfo(path) { WorkingDirectory = Path.GetDirectoryName(path), UseShellExecute = true });
        }

        void RunTool(Button btn, string title, Action action, bool background)
        {
            string name = title.Substring(title.IndexOf(' ') + 1).Trim();
            if (!background)
            {
                try { action(); }
                catch (Exception ex) { SetFooter("Hata: " + ex.Message, Theme.Bad); }
                return;
            }
            btn.Enabled = false;
            SetFooter(name + " çalışıyor...", Theme.Accent);
            new Thread(() =>
            {
                string result;
                Color color;
                try { action(); result = name + " tamamlandı"; color = Theme.Ok; }
                catch (Exception ex) { result = "Hata: " + ex.Message; color = Theme.Bad; ctx.Log.Write(name + " hatası: " + ex); }
                BeginInvoke(new Action(() =>
                {
                    btn.Enabled = true;
                    // araç kendi mesajını yazdıysa (kısayol yolu gibi) üzerine yazma
                    if (color != Theme.Ok || footerStatus.Text.EndsWith("...")) SetFooter(result, color);
                }));
            }) { IsBackground = true }.Start();
        }

        // ================================================================== kaydet

        void SaveAll()
        {
            try
            {
                ApplyGameOptions(ini);
                ini.Save();

                // Aynı ayarları ana oyunun (Generals) Options.ini dosyasına da yaz
                if (tgApplyGenerals.Checked && Directory.Exists(ctx.GenDataSource))
                {
                    var gen = OptionsIni.Load(ctx.GenOptionsIni);
                    ApplyGameOptions(gen);
                    gen.Save();
                }

                string name = tbPlayerName.Text.Trim();
                if (name != originalPlayerName) PlayerName.Write(ctx.ZhNetworkIni, name);

                var c = ctx.Config;
                c.ApplyToGenerals = tgApplyGenerals.Checked;
                c.AutoCheckUpdates = tgAutoUpdate.Checked;
                c.UpdateRepo = tbRepo.Text.Trim();
                c.Windowed = tgWindowed.Checked;
                c.QuickStart = tgQuick.Checked;
                c.NoShellMap = tgNoShell.Checked;
                c.ExtraArgs = tbExtraArgs.Text.Trim();
                c.CloseAfterLaunch = tgClose.Checked;
                c.ApplyRegistry = tgReg.Checked;
                c.RunCommands = tgCmds.Checked;
                c.LinkDocuments = tgDocs.Checked;
                c.InstallPrerequisites = tgPrereq.Checked;
                c.DownloadPrereqs = tgDownload.Checked;
                c.DownloadSource = ValueOf(cbDownloadSource);
                c.EnableLog = tgLog.Checked;
                ctx.Log.Enabled = c.EnableLog;
                c.DocumentsPath = tbDocs.Text.Trim();

                ctx.SaveConfig();

                ctx.Log.Write("Ayarlar kaydedildi");
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                SetFooter("Kaydedilemedi: " + ex.Message, Theme.Bad);
            }
        }

        void ApplyGameOptions(OptionsIni ini)
        {
            ini.Set("Resolution", ValueOf(cbResolution));
            ini.SetInt("Gamma", slGamma.Value);
            ini.Set("StaticGameLOD", ValueOf(cbLod));
            if (ValueOf(cbLod) != "Custom") ini.Set("IdealStaticGameLOD", ValueOf(cbLod));
            ini.Set("TextureReduction", ValueOf(cbTexture));
            ini.Set("AntiAliasing", ValueOf(cbAntiAlias));
            ini.SetInt("MaxParticleCount", slParticles.Value);
            foreach (var (key, t) in effectToggles) ini.SetBool(key, t.Checked);

            ini.SetInt("MusicVolume", slMusic.Value);
            ini.SetInt("SFXVolume", slSfx.Value);
            ini.SetInt("SFX3DVolume", slSfx3d.Value);
            ini.SetInt("VoiceVolume", slVoice.Value);
            ini.SetInt("ScrollFactor", slScroll.Value);
            foreach (var (key, t) in gameplayToggles) ini.SetBool(key, t.Checked);
            ini.Set("IPAddress", ValueOf(cbLanIp));
            ini.Set("GameSpyIPAddress", ValueOf(cbOnlineIp));
        }
    }

    /// <summary>Ekran kartının desteklediği çözünürlükler.</summary>
    static class DisplayModes
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
            public int dmFields, dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
            public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public short dmLogPixels;
            public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
            public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern bool EnumDisplaySettings(string deviceName, int modeNum, ref DEVMODE devMode);

        public static List<Size> Get()
        {
            var set = new HashSet<Size>();
            var dm = new DEVMODE { dmSize = (short)Marshal.SizeOf(typeof(DEVMODE)) };
            for (int i = 0; EnumDisplaySettings(null, i, ref dm); i++)
                if (dm.dmPelsWidth >= 800 && dm.dmPelsHeight >= 600 && dm.dmBitsPerPel >= 32)
                    set.Add(new Size(dm.dmPelsWidth, dm.dmPelsHeight));
            if (set.Count == 0) set.Add(Screen.PrimaryScreen.Bounds.Size);
            return set.OrderByDescending(s => s.Width).ThenByDescending(s => s.Height).ToList();
        }
    }
}
