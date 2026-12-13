using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace MetroKafe.GeneralsLauncher
{
    /// <summary>
    /// background.png üzerine çizilen ana ekran. Kartlar ve alt çubuktaki düğmeler tıklanabilir alanlardır.
    /// </summary>
    class MainForm : Form
    {
        // background.png tasarım çözünürlüğü; tüm koordinatlar bu boyuta göre
        const float DesignW = 1536f, DesignH = 1024f;

        class Hotspot
        {
            public RectangleF Design;
            public string Tip;
            public Color Accent;
            public bool IsCard;
            public PlayMode Mode;
            public Action Click;
        }

        readonly GameContext ctx;
        readonly Image background;
        Bitmap scaledBackground;
        readonly List<Hotspot> spots = new List<Hotspot>();
        readonly ToolTip toolTip = new ToolTip { InitialDelay = 300, ReshowDelay = 100 };
        readonly System.Windows.Forms.Timer animTimer = new System.Windows.Forms.Timer { Interval = 33 };

        Hotspot hover, pressed;
        Hotspot busyCard;
        float spinner;
        float pulse;
        string status = "Hazır • Bir mod seçin";
        bool statusIsWarning;
        string idleStatus;          // indirme bitince geri dönülecek durum
        bool idleWarning;
        readonly System.Windows.Forms.Timer idleTimer = new System.Windows.Forms.Timer { Interval = 4000 };
        Point dragStart;
        bool dragging;

        CancellationTokenSource cancelSource;
        readonly Stopwatch busyWatch = new Stopwatch();
        RectangleF cancelRect, badgeRect;   // ekran koordinatı; çizimde hesaplanır
        bool cancelHover, badgeHover;
        Updater.Release update;

        static readonly RectangleF StatusRect = new RectangleF(1072, 860, 242, 54);

        public MainForm(GameContext ctx)
        {
            this.ctx = ctx;
            background = LoadBackground(ctx);

            Text = "Generals Zero Hour • MetroKafe";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.Black;
            DoubleBuffered = true;
            KeyPreview = true;
            AutoScaleMode = AutoScaleMode.None;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            var wa = Screen.PrimaryScreen.WorkingArea;
            float scale = Math.Min(1f, Math.Min(wa.Width * 0.92f / background.Width, wa.Height * 0.92f / background.Height));
            ClientSize = new Size((int)(background.Width * scale), (int)(background.Height * scale));

            Card(207, 380, 570, 748, PlayMode.Lan, Color.FromArgb(110, 220, 70), "LAN — yerel ağda oyna (1)");
            Card(583, 380, 952, 748, PlayMode.CncOnline, Color.FromArgb(70, 170, 255), "C&C:Online — Radmin VPN ile internetten oyna (2)");
            Card(968, 380, 1352, 748, PlayMode.GenOnline, Color.FromArgb(235, 200, 90), "Generals:Online — GenOnline istemcisi ile oyna (3)");

            Button(198, 848, 306, 932, Color.FromArgb(255, 90, 50), "Çıkış (Esc)", Close);
            Button(328, 858, 400, 916, Color.FromArgb(255, 180, 40), "Sistem durumu & araçlar (F2)", () => OpenSettings(SettingsForm.Page.Tools));
            Button(420, 858, 482, 916, Color.FromArgb(255, 180, 40), "Ayarlar (F1)", () => OpenSettings(SettingsForm.Page.Display));
            Button(490, 858, 548, 916, Color.FromArgb(120, 220, 90), "Oyun klasörünü aç", () => OpenFolder(ctx.Root));
            Button(980, 858, 1044, 916, Color.FromArgb(120, 220, 90), "Kayıt / harita klasörünü aç", () => OpenFolder(ctx.ZhDataSource));

            animTimer.Tick += (s, e) =>
            {
                spinner = (spinner + 9f) % 360f;
                pulse = (pulse + 0.06f) % (float)(Math.PI * 2);
                Invalidate();
            };

            if (!GameContext.IsAdmin)
                SetStatus("Yönetici yetkisi yok! Sağ tık → Yönetici olarak çalıştır", true);
            else if (!File.Exists(ctx.ZhExe))
                SetStatus("Zero Hour bulunamadı! Launcher oyun klasöründe olmalı", true);
            RefreshMissing();
            idleStatus = status;
            idleWarning = statusIsWarning;
            idleTimer.Tick += (s, e) =>
            {
                idleTimer.Stop();
                if (busyCard == null && !PrereqDownloader.Instance.Busy) SetStatus(idleStatus, idleWarning);
            };
        }

        /// <summary>--screenshot: güncelleme kontrolü ve indirme yapılmaz.</summary>
        internal static bool Preview;

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (Preview) return;
            if (ctx.Config.AutoCheckUpdates) CheckForUpdateInBackground();

            var dl = PrereqDownloader.Instance;
            dl.Progress += OnDownloadProgress;
            dl.Finished += OnDownloadFinished;
            if (ctx.Config.DownloadPrereqs && ctx.Config.InstallPrerequisites) dl.StartMissing(ctx);
        }

        // Sağ alttaki bilgi alanı: açılıştaki gereksinim indirmesi (oyun hazırlanırken o kendi durumunu yazar)
        void OnDownloadProgress(string text, bool error)
        {
            if (!IsHandleCreated || IsDisposed) return;
            BeginInvoke(new Action(() =>
            {
                if (busyCard != null) return;
                idleTimer.Stop();
                SetStatus(error ? text : "⬇ " + text, error);
            }));
        }

        void OnDownloadFinished(int ok, int failed)
        {
            if (!IsHandleCreated || IsDisposed) return;
            BeginInvoke(new Action(() =>
            {
                if (busyCard != null) return;
                if (failed > 0) SetStatus($"{failed} gereksinim indirilemedi • ayrıntı: Ayarlar → Sistem, günlük", true);
                else if (ok > 0) { SetStatus("Gereksinimler hazır"); idleTimer.Start(); }
                else SetStatus(idleStatus, idleWarning); // indirilecek kaynağı olan dosya yoktu
            }));
        }

        // İnternet yoksa sessizce geçer; oyunun açılmasını hiçbir zaman beklemez
        void CheckForUpdateInBackground()
        {
            new Thread(() =>
            {
                try
                {
                    var rel = new Updater(ctx).GetLatest(5000);
                    if (rel.IsNewer && IsHandleCreated)
                        BeginInvoke(new Action(() => { update = rel; Invalidate(); }));
                }
                catch (Exception ex) { ctx.Log.Write("Güncelleme kontrolü yapılamadı: " + ex.Message); }
            }) { IsBackground = true }.Start();
        }

        public static Image LoadBackground(GameContext ctx)
        {
            // Oyun klasöründe background.png varsa onu kullan (tasarım değiştirilebilsin), yoksa gömülü olanı
            string file = Path.Combine(ctx.Root, "background.png");
            try
            {
                if (File.Exists(file))
                    using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read))
                        return new Bitmap(Image.FromStream(fs));
            }
            catch { }
            using (var s = typeof(MainForm).Assembly.GetManifestResourceStream("background.png"))
                return new Bitmap(Image.FromStream(s));
        }

        // Mod için eksik oyun dosyası (yoksa null). Her çizimde diske gitmemek için önbellekte; pencere öne gelince yenilenir.
        readonly Dictionary<PlayMode, string> missing = new Dictionary<PlayMode, string>();

        void RefreshMissing()
        {
            foreach (PlayMode m in Enum.GetValues(typeof(PlayMode)))
            {
                string file = !File.Exists(ctx.ZhExe) ? ctx.ZhExe
                            : m == PlayMode.GenOnline && !File.Exists(ctx.GenOnlineExe) ? ctx.GenOnlineExe
                            : null;
                missing[m] = file == null ? null : file.Substring(ctx.Root.Length).TrimStart('\\');
            }
            Invalidate();
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            RefreshMissing();
        }

        void Card(float x1, float y1, float x2, float y2, PlayMode mode, Color accent, string tip) =>
            spots.Add(new Hotspot { Design = RectangleF.FromLTRB(x1, y1, x2, y2), Mode = mode, Accent = accent, Tip = tip, IsCard = true, Click = () => StartMode(mode) });

        void Button(float x1, float y1, float x2, float y2, Color accent, string tip, Action click) =>
            spots.Add(new Hotspot { Design = RectangleF.FromLTRB(x1, y1, x2, y2), Accent = accent, Tip = tip, Click = click });

        RectangleF ToScreen(RectangleF d)
        {
            float sx = ClientSize.Width / DesignW, sy = ClientSize.Height / DesignH;
            return new RectangleF(d.X * sx, d.Y * sy, d.Width * sx, d.Height * sy);
        }

        float Zoom => ClientSize.Width / DesignW;

        // ------------------------------------------------------------------ çizim

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            if (scaledBackground == null || scaledBackground.Size != ClientSize)
            {
                scaledBackground?.Dispose();
                scaledBackground = new Bitmap(ClientSize.Width, ClientSize.Height);
                using (var bg = Graphics.FromImage(scaledBackground))
                {
                    bg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    bg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    bg.DrawImage(background, new Rectangle(Point.Empty, ClientSize));
                }
            }
            g.DrawImageUnscaled(scaledBackground, 0, 0);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            foreach (var s in spots)
            {
                var r = ToScreen(s.Design);
                bool isHover = s == hover && busyCard == null;
                if (s.IsCard) DrawCard(g, s, r, isHover);
                else if (isHover) DrawButtonHover(g, s, r);
            }

            DrawStatus(g);
            DrawVersionBadge(g);
        }

        // Sağ üst: sürüm, varsa "güncelleme var"
        void DrawVersionBadge(Graphics g)
        {
            float k = Zoom;
            string text = update != null
                ? $"●  Güncelleme var: v{update.Version}"
                : $"v{GameContext.AppVersion}";
            using (var f = new Font("Bahnschrift", 15 * k, GraphicsUnit.Pixel))
            {
                var size = g.MeasureString(text, f);
                badgeRect = new RectangleF(ClientSize.Width - size.Width - 34 * k, 14 * k, size.Width + 20 * k, size.Height + 8 * k);
                Color accent = update != null ? Color.FromArgb(255, 170, 40) : Color.FromArgb(150, 160, 175);
                using (var path = RoundRect(badgeRect, badgeRect.Height / 2))
                {
                    using (var b = new SolidBrush(Color.FromArgb(update != null && badgeHover ? 235 : 190, 8, 10, 14))) g.FillPath(b, path);
                    using (var p = new Pen(Color.FromArgb(update != null ? 255 : 90, accent), 1.4f * k)) g.DrawPath(p, path);
                }
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                using (var tb = new SolidBrush(accent))
                    g.DrawString(text, f, tb, badgeRect, sf);
            }
        }

        void DrawCard(Graphics g, Hotspot s, RectangleF r, bool isHover)
        {
            float k = Zoom;
            if (busyCard != null && busyCard != s)
            {
                using (var dim = new SolidBrush(Color.FromArgb(150, 0, 0, 0))) g.FillRectangle(dim, r);
                return;
            }
            if (busyCard == null && missing.TryGetValue(s.Mode, out var lost) && lost != null)
            {
                DrawMissingCard(g, r, isHover, lost);
                return;
            }
            if (!isHover && busyCard != s) return;

            // dış parıltı
            for (int i = 6; i >= 1; i--)
            {
                using (var pen = new Pen(Color.FromArgb(18 + (6 - i) * 14, s.Accent), i * 3f * k))
                using (var path = RoundRect(r, 10 * k)) g.DrawPath(pen, path);
            }
            using (var pen = new Pen(Color.FromArgb(230, s.Accent), 2.5f * k))
            using (var path = RoundRect(r, 10 * k)) g.DrawPath(pen, path);

            if (s == pressed)
                using (var b = new SolidBrush(Color.FromArgb(50, 0, 0, 0))) g.FillRectangle(b, r);
            else if (busyCard == null)
                using (var b = new SolidBrush(Color.FromArgb(22, 255, 255, 255))) g.FillRectangle(b, r);

            if (busyCard == s)
            {
                // hazırlanırken: karartma + dönen halka
                using (var dim = new SolidBrush(Color.FromArgb(205, 5, 8, 12))) g.FillRectangle(dim, r);
                float d = 70 * k;
                var c = new RectangleF(r.X + r.Width / 2 - d / 2, r.Y + r.Height / 2 - d / 2 - 20 * k, d, d);
                using (var track = new Pen(Color.FromArgb(60, 255, 255, 255), 6 * k)) g.DrawEllipse(track, c);
                using (var arc = new Pen(s.Accent, 6 * k) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawArc(arc, c, spinner, 100);
                var el = busyWatch.Elapsed;
                using (var f = new Font("Bahnschrift SemiBold", 22 * k, GraphicsUnit.Pixel))
                using (var fs = new Font("Bahnschrift", 16 * k, GraphicsUnit.Pixel))
                using (var dimText = new SolidBrush(Color.FromArgb(170, 255, 255, 255)))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center })
                {
                    g.DrawString("HAZIRLANIYOR", f, Brushes.White, r.X + r.Width / 2, c.Bottom + 14 * k, sf);
                    g.DrawString($"{(int)el.TotalMinutes}:{el.Seconds:00}", fs, dimText, r.X + r.Width / 2, c.Bottom + 44 * k, sf);
                }

                // İPTAL düğmesi
                cancelRect = new RectangleF(r.X + r.Width / 2 - 70 * k, c.Bottom + 76 * k, 140 * k, 38 * k);
                bool cancelling = cancelSource?.IsCancellationRequested == true;
                using (var path = RoundRect(cancelRect, 6 * k))
                {
                    using (var b = new SolidBrush(cancelHover && !cancelling ? Color.FromArgb(200, 170, 40, 25) : Color.FromArgb(200, 60, 20, 15))) g.FillPath(b, path);
                    using (var p = new Pen(Color.FromArgb(255, 110, 70), 1.6f * k)) g.DrawPath(p, path);
                }
                using (var f = new Font("Bahnschrift SemiBold", 17 * k, GraphicsUnit.Pixel))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString(cancelling ? "İPTAL EDİLİYOR" : "✕  İPTAL", f, Brushes.White, cancelRect, sf);
                return;
            }

            // "BAŞLAT" rozeti
            string label = "▶  BAŞLAT";
            using (var f = new Font("Bahnschrift SemiBold", 24 * k, GraphicsUnit.Pixel))
            {
                var size = g.MeasureString(label, f);
                var badge = new RectangleF(r.X + r.Width / 2 - (size.Width + 36 * k) / 2, r.Y + r.Height * 0.47f, size.Width + 36 * k, size.Height + 12 * k);
                using (var path = RoundRect(badge, badge.Height / 2))
                {
                    using (var b = new SolidBrush(Color.FromArgb(215, 10, 12, 16))) g.FillPath(b, path);
                    using (var p = new Pen(s.Accent, 2f * k)) g.DrawPath(p, path);
                }
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                using (var tb = new SolidBrush(s.Accent))
                    g.DrawString(label, f, tb, badge, sf);
            }
        }

        // Oyun dosyası yoksa: kart karartılır, "BAŞLAT" yerine her zaman görünen kırmızı "OYUN BULUNAMADI" rozeti
        void DrawMissingCard(Graphics g, RectangleF r, bool isHover, string file)
        {
            float k = Zoom;
            Color red = Color.FromArgb(235, 70, 55);
            using (var dim = new SolidBrush(Color.FromArgb(isHover ? 120 : 140, 0, 0, 0))) g.FillRectangle(dim, r);
            if (isHover)
                using (var pen = new Pen(Color.FromArgb(200, red), 2.5f * k))
                using (var path = RoundRect(r, 10 * k)) g.DrawPath(pen, path);

            string label = "✖  OYUN BULUNAMADI";
            using (var f = new Font("Bahnschrift SemiBold", 22 * k, GraphicsUnit.Pixel))
            using (var fs = new Font("Bahnschrift", 13 * k, GraphicsUnit.Pixel))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                var size = g.MeasureString(label, f);
                var badge = new RectangleF(r.X + r.Width / 2 - (size.Width + 36 * k) / 2, r.Y + r.Height * 0.47f, size.Width + 36 * k, size.Height + 12 * k);
                using (var path = RoundRect(badge, badge.Height / 2))
                {
                    using (var b = new SolidBrush(Color.FromArgb(225, 20, 8, 8))) g.FillPath(b, path);
                    using (var p = new Pen(red, 2f * k)) g.DrawPath(p, path);
                }
                using (var tb = new SolidBrush(red)) g.DrawString(label, f, tb, badge, sf);

                // eksik dosya, rozetin altında
                var sub = new RectangleF(r.X + 12 * k, badge.Bottom + 6 * k, r.Width - 24 * k, 40 * k);
                using (var tb = new SolidBrush(Color.FromArgb(220, 255, 210, 200)))
                using (var sf2 = new StringFormat { Alignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisPath })
                    g.DrawString(file + " yok", fs, tb, sub, sf2);
            }
        }

        void DrawButtonHover(Graphics g, Hotspot s, RectangleF r)
        {
            float k = Zoom;
            using (var path = RoundRect(r, 6 * k))
            {
                using (var b = new SolidBrush(Color.FromArgb(s == pressed ? 70 : 40, 255, 255, 255))) g.FillPath(b, path);
                using (var glow = new Pen(Color.FromArgb(90, s.Accent), 6 * k)) g.DrawPath(glow, path);
                using (var p = new Pen(s.Accent, 2 * k)) g.DrawPath(p, path);
            }
        }

        void DrawStatus(Graphics g)
        {
            float k = Zoom;
            var r = ToScreen(StatusRect);
            using (var b = new SolidBrush(Color.FromArgb(185, 4, 10, 22))) g.FillRectangle(b, r);

            Color c = statusIsWarning
                ? Color.FromArgb(255, 170, 60)
                : busyCard != null
                    ? Color.FromArgb((int)(180 + 75 * Math.Sin(pulse)), 120, 200, 255)
                    : Color.FromArgb(150, 210, 255);

            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter })
            using (var tb = new SolidBrush(c))
            {
                var inner = RectangleF.Inflate(r, -6 * k, -3 * k);
                // uzun metinde (indirme durumu) sığana kadar yazıyı küçült
                for (float px = 15; ; px -= 1)
                    using (var f = new Font("Bahnschrift", px * k, GraphicsUnit.Pixel))
                    {
                        if (px > 11 && g.MeasureString(status, f, (int)inner.Width).Height > inner.Height) continue;
                        g.DrawString(status, f, tb, inner, sf);
                        break;
                    }
            }
        }

        static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = radius * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // ------------------------------------------------------------------ fare & klavye

        Hotspot HitTest(Point p)
        {
            foreach (var s in spots)
                if (ToScreen(s.Design).Contains(p)) return s;
            return null;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragging)
            {
                Location = new Point(Location.X + e.X - dragStart.X, Location.Y + e.Y - dragStart.Y);
                return;
            }

            bool ch = busyCard != null && cancelRect.Contains(e.Location);
            bool bh = update != null && badgeRect.Contains(e.Location);
            if (ch != cancelHover || bh != badgeHover)
            {
                cancelHover = ch;
                badgeHover = bh;
                Invalidate();
            }

            var h = HitTest(e.Location);
            if (h != hover)
            {
                hover = h;
                toolTip.SetToolTip(this, bh ? "Güncelleme sayfasını aç" : h?.Tip ?? "");
                Invalidate();
            }
            Cursor = ch || bh || (h != null && busyCard == null) ? Cursors.Hand
                   : busyCard != null ? Cursors.AppStarting : Cursors.Default;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hover = null;
            pressed = null;
            cancelHover = badgeHover = false;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (busyCard != null && cancelRect.Contains(e.Location)) { CancelLaunch(); return; }
            if (busyCard == null && update != null && badgeRect.Contains(e.Location)) { OpenSettings(SettingsForm.Page.Update); return; }
            pressed = HitTest(e.Location);
            if (pressed == null) { dragging = true; dragStart = e.Location; }
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            dragging = false;
            var up = HitTest(e.Location);
            var p = pressed;
            pressed = null;
            Invalidate();
            if (p != null && p == up && busyCard == null) p.Click();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            // Ok tuşları ve Enter: kartlar arasında gezin / başlat
            if (busyCard == null && (keyData == Keys.Left || keyData == Keys.Right || keyData == Keys.Up || keyData == Keys.Down))
            {
                var cards = spots.FindAll(s => s.IsCard);
                int i = hover != null && hover.IsCard ? cards.IndexOf(hover) : -1;
                int step = keyData == Keys.Left || keyData == Keys.Up ? -1 : 1;
                i = i < 0 ? (step > 0 ? 0 : cards.Count - 1) : (i + step + cards.Count) % cards.Count;
                hover = cards[i];
                Invalidate();
                return true;
            }
            if (busyCard == null && keyData == Keys.Enter && hover != null)
            {
                hover.Click();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (busyCard != null)
            {
                if (e.KeyCode == Keys.Escape) CancelLaunch();
                return;
            }
            switch (e.KeyCode)
            {
                case Keys.Escape: Close(); break;
                case Keys.D1: case Keys.NumPad1: StartMode(PlayMode.Lan); break;
                case Keys.D2: case Keys.NumPad2: StartMode(PlayMode.CncOnline); break;
                case Keys.D3: case Keys.NumPad3: StartMode(PlayMode.GenOnline); break;
                case Keys.F1: OpenSettings(SettingsForm.Page.Display); break;
                case Keys.F2: OpenSettings(SettingsForm.Page.Tools); break;
            }
        }

        // ------------------------------------------------------------------ eylemler

        void SetStatus(string text, bool warning = false)
        {
            if (InvokeRequired) { BeginInvoke(new Action(() => SetStatus(text, warning))); return; }
            status = text.TrimEnd('.', ' ');
            statusIsWarning = warning || text.StartsWith("UYARI");
            Invalidate();
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool SetForegroundWindow(IntPtr hWnd);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        void StartMode(PlayMode mode)
        {
            if (busyCard != null) return;

            RefreshMissing();
            if (missing[mode] != null)
            {
                SetStatus("Oyun bulunamadı: " + missing[mode], true);
                return;
            }

            // Oyun zaten açıksa ikinci kopyayı başlatma, öne getir
            var running = new GameSetup(ctx).FindRunningGame();
            if (running != null)
            {
                string name = Path.GetFileName(running.MainModule.FileName);
                if (running.MainWindowHandle != IntPtr.Zero)
                {
                    ShowWindow(running.MainWindowHandle, 9); // SW_RESTORE
                    SetForegroundWindow(running.MainWindowHandle);
                }
                SetStatus("Oyun zaten açık (" + name + ")", true);
                MessageBox.Show(this, $"Oyun zaten çalışıyor ({name}).\nİkinci kez açmak için önce oyunu kapatın.",
                    "Oyun açık", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            busyCard = spots.Find(s => s.IsCard && s.Mode == mode);
            cancelSource = new CancellationTokenSource();
            busyWatch.Restart();
            Cursor = Cursors.AppStarting;
            animTimer.Start();
            SetStatus("Hazırlanıyor...");

            var token = cancelSource.Token;
            var setup = new GameSetup(ctx, t => SetStatus(t), token);
            var worker = new Thread(() =>
            {
                Exception error = null;
                bool cancelled = false;
                try
                {
                    setup.Prepare(mode);
                    setup.Launch(mode);
                }
                catch (OperationCanceledException) { cancelled = true; ctx.Log.Write("Başlatma kullanıcı tarafından iptal edildi"); }
                catch (Exception ex) { error = ex; ctx.Log.Write("HATA: " + ex); }

                BeginInvoke(new Action(() =>
                {
                    animTimer.Stop();
                    busyWatch.Stop();
                    busyCard = null;
                    cancelHover = false;
                    Cursor = Cursors.Default;
                    if (cancelled) SetStatus("İptal edildi");
                    else if (error != null)
                    {
                        SetStatus("Başlatılamadı", true);
                        MessageBox.Show(this, error.Message, "Oyun başlatılamadı", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                    else if (ctx.Config.CloseAfterLaunch) Close();
                    else SetStatus("Oyun başlatıldı");
                }));
            }) { IsBackground = true };
            worker.Start();
        }

        /// <summary>Yalnızca --screenshot için: hazırlanıyor ve güncelleme rozeti durumlarını çizdirir.</summary>
        internal void PreviewStates()
        {
            busyCard = spots.Find(s => s.IsCard && s.Mode == PlayMode.CncOnline);
            cancelSource = new CancellationTokenSource();
            busyWatch.Restart();
            status = "Radmin VPN hazırlanıyor";
            update = new Updater.Release { Version = new Version(9, 9, 9) };
        }

        /// <summary>Yalnızca --screenshot için: indirme durumunu çizdirir.</summary>
        internal void PreviewDownload() => status = "⬇ 2/3 Visual C++ 2015-2022 (x86) indiriliyor • %45 (3 / 6 MB)";

        void CancelLaunch()
        {
            if (cancelSource == null || cancelSource.IsCancellationRequested) return;
            cancelSource.Cancel();
            SetStatus("İptal ediliyor...");
        }

        void OpenSettings(SettingsForm.Page page)
        {
            using (var f = new SettingsForm(ctx, page))
                f.ShowDialog(this);
            Invalidate();
        }

        static void OpenFolder(string path)
        {
            if (Directory.Exists(path)) Process.Start("explorer.exe", "\"" + path + "\"");
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                PrereqDownloader.Instance.Progress -= OnDownloadProgress;
                PrereqDownloader.Instance.Finished -= OnDownloadFinished;
                idleTimer.Dispose();
                animTimer.Dispose();
                toolTip.Dispose();
                scaledBackground?.Dispose();
                background?.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
