using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace MetroKafe.GeneralsLauncher
{
    /// <summary>
    /// Registry, klasör bağlantıları, komutlar ve ön gereksinim listelerinin düzenleyicisi.
    /// Değişiklikler yalnızca KAYDET ile MetroKafeLauncher.ini'ye yazılır.
    /// </summary>
    class SetupEditorForm : Form
    {
        public enum Tab { Registry, Links, Commands, Prerequisites, Variables }

        readonly GameContext ctx;
        readonly SetupConfig work;
        readonly Dictionary<Tab, DataGridView> grids = new Dictionary<Tab, DataGridView>();
        RegistryEditorPanel registry;
        internal RegistryEditorPanel Registry => registry;
        readonly Dictionary<Tab, Button> tabButtons = new Dictionary<Tab, Button>();
        readonly Panel gridHost = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Back, Padding = new Padding(20, 6, 20, 0) };
        readonly Label hint = Theme.Label("", 9f, Theme.TextDim);
        readonly Label resolved = Theme.Label("", 9f, Theme.Ok);
        readonly Label footer = Theme.Label("", 9f, Theme.TextDim);
        readonly Panel toolbar = new Panel { Dock = DockStyle.Bottom, Height = 96, BackColor = Theme.Back };
        Tab current;
        Point dragStart;

        static readonly string[] Hints =
        {
            "Başlatırken yazılacak registry değerleri — regedit gibi: solda anahtarlar, sağda değerler. Sağ tık menüsü, F2 (yeniden adlandır) ve Delete çalışır. Toplu ekleme için \".reg olarak düzenle\" veya \".reg dosyasından aktar\".",
            "mklink /J ile kurulan klasör bağlantıları. Bağlantı yerinde gerçek bir klasör varsa silinmez, yedeklenir (en fazla 3 yedek).",
            "Hazırlıkta sırayla çalışan programlar. \"Bekle\" işaretli olanlar bitene kadar (en çok 60 sn) beklenir; işaretsiz olanlar açık kalır ve zaten çalışıyorsa tekrar açılmaz.",
            "Oyun açılmadan önce kurulması gereken programlar. Kontrol sağlanıyorsa (kurulu görünüyorsa) kurulum atlanır. \"surum\" kurulu sürüm (registry değeri ya da dosya) kurulum dosyasından eskiyse kurar. \"her-zaman\" her başlatmada kurar. Kurulum dosyası yoksa GitHub'dan ya da \"İndirme adresi\"nden indirilir (⬇ ile hemen).",
            "Yollarda kullanabileceğiniz kısaltmalar. Ayrıca tüm Windows ortam değişkenleri (%TEMP%, %COMPUTERNAME% ...) kullanılabilir."
        };

        public SetupEditorForm(GameContext ctx, Tab start)
        {
            this.ctx = ctx;
            work = ctx.Config.Setup.Clone();

            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "Kurulum ayarları";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(1180, 700);
            BackColor = Theme.Back;
            ForeColor = Theme.Text;
            Font = Theme.Ui(9.5f);
            ShowInTaskbar = false;
            KeyPreview = true;

            BuildToolbar();
            gridHost.Controls.Add(toolbar);
            Controls.Add(gridHost);
            Controls.Add(BuildTabs());
            Controls.Add(BuildFooter());
            Controls.Add(BuildHeader());

            grids[Tab.Links] = BuildLinksGrid();
            grids[Tab.Commands] = BuildCommandsGrid();
            grids[Tab.Prerequisites] = BuildPrereqGrid();
            grids[Tab.Variables] = BuildVariablesGrid();
            foreach (var g in grids.Values)
            {
                g.Visible = false;
                gridHost.Controls.Add(g);
                g.BringToFront();
            }
            registry = new RegistryEditorPanel(ctx, work.Registry, SetFooter) { Visible = false };
            gridHost.Controls.Add(registry);
            registry.BringToFront();

            ResumeLayout(true);
            ShowTab(start);
            RefreshAllStatus();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape && !(ActiveControl is DataGridViewTextBoxEditingControl) && registry?.IsEditingText != true) { DialogResult = DialogResult.Cancel; Close(); }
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
            var title = new Label { Text = "KURULUM AYARLARI", Font = Theme.Head(18f), ForeColor = Theme.Accent, AutoSize = true, Location = new Point(22, 10), BackColor = Color.Transparent };
            var sub = Theme.Label(@".\ = " + ctx.Root + @"\     •     MetroKafeLauncher.ini içine kaydedilir", 8.5f, Theme.TextDim);
            sub.Location = new Point(25, 40);
            var close = Theme.Button("✕");
            close.Size = new Size(44, 36);
            close.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            close.Location = new Point(ClientSize.Width - 58, 14);
            close.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            header.Controls.AddRange(new Control[] { title, sub, close });

            MouseEventHandler down = (s, e) => dragStart = e.Location;
            MouseEventHandler move = (s, e) => { if (e.Button == MouseButtons.Left) Location = new Point(Location.X + e.X - dragStart.X, Location.Y + e.Y - dragStart.Y); };
            foreach (Control c in new Control[] { header, title, sub }) { c.MouseDown += down; c.MouseMove += move; }
            return header;
        }

        Control BuildTabs()
        {
            var bar = new Panel { Dock = DockStyle.Top, Height = 92, BackColor = Theme.Back };
            var items = new (Tab tab, string text)[]
            {
                (Tab.Registry, "Registry"),
                (Tab.Links, "Klasör bağlantıları"),
                (Tab.Commands, "Komutlar"),
                (Tab.Prerequisites, "Ön gereksinimler"),
                (Tab.Variables, "Değişkenler"),
            };
            int x = 20;
            foreach (var (tab, text) in items)
            {
                var b = new Button
                {
                    Text = text,
                    FlatStyle = FlatStyle.Flat,
                    Font = Theme.Ui(10f),
                    ForeColor = Theme.Text,
                    BackColor = Theme.Panel,
                    Bounds = new Rectangle(x, 12, 176, 36),
                    Cursor = Cursors.Hand,
                    UseVisualStyleBackColor = false
                };
                b.FlatAppearance.BorderColor = Theme.Border;
                b.FlatAppearance.MouseOverBackColor = Theme.PanelLight;
                b.Click += (s, e) => ShowTab(tab);
                tabButtons[tab] = b;
                bar.Controls.Add(b);
                x += 184;
            }
            hint.AutoSize = false;
            hint.Bounds = new Rectangle(22, 54, ClientSize.Width - 44, 36);
            bar.Controls.Add(hint);
            return bar;
        }

        void BuildToolbar()
        {
            resolved.AutoSize = false;
            resolved.AutoEllipsis = true;
            resolved.Bounds = new Rectangle(0, 8, ClientSize.Width - 40, 20);
            resolved.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right;
            toolbar.Controls.Add(resolved);

            var flow = new FlowLayoutPanel { Location = new Point(0, 40), Size = new Size(ClientSize.Width - 40, 44), BackColor = Color.Transparent, WrapContents = false };
            Button Tool(string text, int w, Action click)
            {
                var b = Theme.Button(text);
                b.Width = w;
                b.Margin = new Padding(0, 0, 8, 0);
                b.Click += (s, e) => click();
                flow.Controls.Add(b);
                return b;
            }
            Tool("＋  Ekle", 110, AddRow);
            Tool("－  Sil", 100, DeleteRow);
            Tool("▲", 44, () => MoveRow(-1));
            Tool("▼", 44, () => MoveRow(1));
            Tool("↻  Durumu yenile", 160, () => { RefreshAllStatus(); SetFooter("Durum yenilendi"); });
            Tool("↺  Varsayılanlara dön", 190, ResetDefaults);
            toolbar.Controls.Add(flow);
        }

        Control BuildFooter()
        {
            var f = new Panel { Dock = DockStyle.Bottom, Height = 64, Width = ClientSize.Width, BackColor = Theme.Panel };
            var save = Theme.Button("KAYDET", true);
            var cancel = Theme.Button("İptal");
            save.Anchor = cancel.Anchor = AnchorStyles.Right | AnchorStyles.Top;
            save.Location = new Point(ClientSize.Width - 154, 15);
            cancel.Location = new Point(ClientSize.Width - 294, 15);
            save.Click += (s, e) => Save();
            cancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            footer.AutoSize = false;
            footer.AutoEllipsis = true;
            footer.Bounds = new Rectangle(22, 24, ClientSize.Width - 340, 20);
            f.Controls.AddRange(new Control[] { footer, cancel, save });
            return f;
        }

        void ShowTab(Tab tab)
        {
            current = tab;
            foreach (var kv in grids) kv.Value.Visible = kv.Key == tab;
            registry.Visible = tab == Tab.Registry;
            toolbar.Visible = tab != Tab.Registry; // registry panelinin kendi araç çubuğu var
            foreach (var kv in tabButtons)
            {
                bool active = kv.Key == tab;
                kv.Value.BackColor = active ? Theme.PanelLight : Theme.Panel;
                kv.Value.ForeColor = active ? Theme.Accent : Theme.Text;
                kv.Value.FlatAppearance.BorderColor = active ? Theme.Accent : Theme.Border;
                kv.Value.Font = Theme.Ui(10f, active ? FontStyle.Bold : FontStyle.Regular);
            }
            hint.Text = Hints[(int)tab];
            foreach (Control c in toolbar.Controls.OfType<FlowLayoutPanel>().SelectMany(p => p.Controls.Cast<Control>()))
                c.Enabled = tab != Tab.Variables;
            UpdateResolved();
        }

        void SetFooter(string text, Color? color = null)
        {
            footer.Text = text;
            footer.ForeColor = color ?? Theme.TextDim;
        }

        // ================================================================== tablo

        DataGridView NewGrid()
        {
            var g = new DataGridView
            {
                Dock = DockStyle.Fill,
                BackgroundColor = Theme.Panel,
                BorderStyle = BorderStyle.None,
                GridColor = Theme.Border,
                EnableHeadersVisualStyles = false,
                RowHeadersVisible = false,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                SelectionMode = DataGridViewSelectionMode.CellSelect,
                MultiSelect = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
                ColumnHeadersHeight = 34,
                EditMode = DataGridViewEditMode.EditOnEnter,
                CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
                ShowCellToolTips = true,
            };
            g.RowTemplate.Height = 30;
            g.DefaultCellStyle.BackColor = Theme.Panel;
            g.DefaultCellStyle.ForeColor = Theme.Text;
            g.DefaultCellStyle.SelectionBackColor = Color.FromArgb(70, 52, 24);
            g.DefaultCellStyle.SelectionForeColor = Color.White;
            g.DefaultCellStyle.Font = Theme.Ui(9.25f);
            g.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(28, 33, 41);
            g.ColumnHeadersDefaultCellStyle.BackColor = Theme.PanelLight;
            g.ColumnHeadersDefaultCellStyle.ForeColor = Theme.Accent;
            g.ColumnHeadersDefaultCellStyle.SelectionBackColor = Theme.PanelLight;
            g.ColumnHeadersDefaultCellStyle.Font = Theme.Ui(9.25f, FontStyle.Bold);
            g.CellEndEdit += (s, e) => { RefreshRowStatus(g.Rows[e.RowIndex]); UpdateResolved(); };
            g.CurrentCellChanged += (s, e) => UpdateResolved();
            // onay kutuları tıklanınca hemen işlensin
            g.CurrentCellDirtyStateChanged += (s, e) => { if (g.CurrentCell is DataGridViewCheckBoxCell) g.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            g.DataError += (s, e) => e.ThrowException = false;
            g.EditingControlShowing += (s, e) =>
            {
                e.Control.BackColor = Theme.PanelLight;
                e.Control.ForeColor = Theme.Text;
            };
            return g;
        }

        static DataGridViewTextBoxColumn TextCol(string header, float weight, bool readOnly = false, string name = null) =>
            new DataGridViewTextBoxColumn { HeaderText = header, FillWeight = weight, ReadOnly = readOnly, Name = name ?? header, SortMode = DataGridViewColumnSortMode.NotSortable };

        static DataGridViewCheckBoxColumn Check(string header, string name) =>
            new DataGridViewCheckBoxColumn { HeaderText = header, Name = name, FillWeight = 7, MinimumWidth = 46, SortMode = DataGridViewColumnSortMode.NotSortable, FlatStyle = FlatStyle.Flat };

        static DataGridViewComboBoxColumn Combo(string header, float weight, params string[] items)
        {
            var c = new DataGridViewComboBoxColumn
            {
                HeaderText = header,
                Name = header,
                FillWeight = weight,
                FlatStyle = FlatStyle.Flat,
                DisplayStyle = DataGridViewComboBoxDisplayStyle.ComboBox,
                SortMode = DataGridViewColumnSortMode.NotSortable
            };
            c.Items.AddRange(items);
            return c;
        }

        static DataGridViewTextBoxColumn StatusColumn() =>
            new DataGridViewTextBoxColumn { HeaderText = "", Name = "Durum", FillWeight = 5, MinimumWidth = 34, ReadOnly = true, SortMode = DataGridViewColumnSortMode.NotSortable,
                DefaultCellStyle = { Alignment = DataGridViewContentAlignment.MiddleCenter, Font = Theme.Ui(11f, FontStyle.Bold) } };

        static void AddModeColumns(DataGridView g)
        {
            g.Columns.Add(Check("LAN", "LAN"));
            g.Columns.Add(Check("C&C", "CNC"));
            g.Columns.Add(Check("GO", "GO"));
        }

        static void SetModes(DataGridViewRow r, ModeMask m)
        {
            r.Cells["LAN"].Value = m.HasFlag(ModeMask.Lan);
            r.Cells["CNC"].Value = m.HasFlag(ModeMask.Cnc);
            r.Cells["GO"].Value = m.HasFlag(ModeMask.Go);
        }

        static ModeMask GetModes(DataGridViewRow r) =>
            (Bool(r, "LAN") ? ModeMask.Lan : 0) | (Bool(r, "CNC") ? ModeMask.Cnc : 0) | (Bool(r, "GO") ? ModeMask.Go : 0);

        static bool Bool(DataGridViewRow r, string col) => r.Cells[col].Value is bool b && b;
        static string Str(DataGridViewRow r, string col) => Convert.ToString(r.Cells[col].Value)?.Trim() ?? "";

        // ------------------------------------------------------------------ sekmeler

        DataGridView BuildLinksGrid()
        {
            var g = NewGrid();
            g.Columns.Add(StatusColumn());
            g.Columns.Add(TextCol("Bağlantı (oluşacağı yer)", 50));
            g.Columns.Add(TextCol("Hedef klasör", 40));
            AddModeColumns(g);
            foreach (var e in work.Links)
            {
                var r = g.Rows[g.Rows.Add()];
                r.Cells["Bağlantı (oluşacağı yer)"].Value = e.Link;
                r.Cells["Hedef klasör"].Value = e.Target;
                SetModes(r, e.Modes);
            }
            return g;
        }

        static LinkEntry ReadLink(DataGridViewRow r) => new LinkEntry
        {
            Link = Str(r, "Bağlantı (oluşacağı yer)"),
            Target = Str(r, "Hedef klasör"),
            Modes = GetModes(r)
        };

        DataGridView BuildCommandsGrid()
        {
            var g = NewGrid();
            g.Columns.Add(StatusColumn());
            g.Columns.Add(TextCol("Ad", 20));
            g.Columns.Add(TextCol("Program", 40));
            g.Columns.Add(TextCol("Parametreler", 16));
            g.Columns.Add(Check("Bekle", "Bekle"));
            g.Columns["Bekle"].FillWeight = 8;
            g.Columns.Add(TextCol("Sonra bekle (sn)", 11, name: "Gecikme"));
            AddModeColumns(g);
            foreach (var e in work.Commands)
            {
                var r = g.Rows[g.Rows.Add()];
                r.Cells["Ad"].Value = e.Name;
                r.Cells["Program"].Value = e.File;
                r.Cells["Parametreler"].Value = e.Args;
                r.Cells["Bekle"].Value = e.Wait;
                r.Cells["Gecikme"].Value = e.Delay.ToString();
                SetModes(r, e.Modes);
            }
            return g;
        }

        static CommandEntry ReadCommand(DataGridViewRow r) => new CommandEntry
        {
            Name = Str(r, "Ad"),
            File = Str(r, "Program"),
            Args = Str(r, "Parametreler"),
            Wait = Bool(r, "Bekle"),
            Delay = int.TryParse(Str(r, "Gecikme"), out int d) ? Math.Max(0, Math.Min(120, d)) : 0,
            Modes = GetModes(r)
        };

        DataGridView BuildPrereqGrid()
        {
            var g = NewGrid();
            g.Columns.Add(StatusColumn());
            g.Columns.Add(TextCol("Ad", 20));
            g.Columns.Add(TextCol("Kurulum dosyası", 28));
            g.Columns.Add(TextCol("Parametreler", 16));
            g.Columns.Add(Combo("Kontrol", 11, PrereqEntry.CheckTypes));
            g.Columns.Add(TextCol("Kontrol değeri", 34));
            AddModeColumns(g);
            g.Columns.Add(TextCol("İndirme adresi", 24));
            var dl = new DataGridViewButtonColumn { HeaderText = "", Name = "İndir", Text = "⬇", UseColumnTextForButtonValue = true, FillWeight = 5, MinimumWidth = 40, FlatStyle = FlatStyle.Flat, SortMode = DataGridViewColumnSortMode.NotSortable, ToolTipText = "Kurulum dosyasını şimdi indir" };
            dl.DefaultCellStyle.BackColor = Theme.PanelLight;
            dl.DefaultCellStyle.ForeColor = Theme.Accent;
            dl.DefaultCellStyle.SelectionBackColor = Theme.PanelLight;
            dl.DefaultCellStyle.SelectionForeColor = Theme.Accent;
            g.Columns.Add(dl);
            g.CellContentClick += (s, e) => { if (e.RowIndex >= 0 && g.Columns[e.ColumnIndex] == dl) DownloadRow(g.Rows[e.RowIndex]); };
            foreach (var e in work.Prerequisites)
            {
                var r = g.Rows[g.Rows.Add()];
                r.Cells["Ad"].Value = e.Name;
                r.Cells["Kurulum dosyası"].Value = e.File;
                r.Cells["Parametreler"].Value = e.Args;
                r.Cells["Kontrol"].Value = PrereqEntry.CheckTypes.Contains(e.CheckType) ? e.CheckType : PrereqEntry.CheckFolder;
                r.Cells["Kontrol değeri"].Value = e.CheckValue;
                r.Cells["İndirme adresi"].Value = e.Url;
                SetModes(r, e.Modes);
            }
            return g;
        }

        static PrereqEntry ReadPrereq(DataGridViewRow r) => new PrereqEntry
        {
            Name = Str(r, "Ad"),
            File = Str(r, "Kurulum dosyası"),
            Args = Str(r, "Parametreler"),
            CheckType = Str(r, "Kontrol") == "" ? PrereqEntry.CheckFolder : Str(r, "Kontrol"),
            CheckValue = Str(r, "Kontrol değeri"),
            Modes = GetModes(r),
            Url = Str(r, "İndirme adresi")
        };

        bool downloading;

        void DownloadRow(DataGridViewRow r)
        {
            grids[Tab.Prerequisites].EndEdit();
            var e = ReadPrereq(r);
            if (e.File.Length == 0 || e.File.EndsWith(@"\")) { SetFooter("Önce kurulum dosyasının yolunu yazın", Theme.Bad); return; }
            if (downloading) { SetFooter("Bir indirme zaten sürüyor", Theme.Accent); return; }
            if (File.Exists(ctx.Expand(e.File)) && MessageBox.Show(this, $"{e.File} zaten var. Yeniden indirilsin mi?", "İndir",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            downloading = true;
            new System.Threading.Thread(() =>
            {
                string err = PrereqDownloader.Instance.Download(ctx, e, System.Threading.CancellationToken.None,
                    t => BeginInvoke(new Action(() => SetFooter(t, Theme.Accent))));
                BeginInvoke(new Action(() =>
                {
                    downloading = false;
                    if (r.DataGridView != null) RefreshRowStatus(r);
                    SetFooter(err == null ? $"{e.Name} indirildi ve doğrulandı" : $"{e.Name} indirilemedi: {err}", err == null ? Theme.Ok : Theme.Bad);
                }));
            }) { IsBackground = true }.Start();
        }

        DataGridView BuildVariablesGrid()
        {
            var g = NewGrid();
            g.ReadOnly = true;
            g.Columns.Add(TextCol("Değişken", 18, true));
            g.Columns.Add(TextCol("Bu bilgisayardaki değeri", 50, true));
            g.Columns.Add(TextCol("Açıklama", 32, true));
            g.Columns[0].DefaultCellStyle.ForeColor = Theme.Accent;
            g.Columns[0].DefaultCellStyle.Font = Theme.Ui(9.5f, FontStyle.Bold);
            foreach (var (name, value, desc) in ctx.Variables())
                g.Rows.Add(name, value, desc);
            return g;
        }

        // ================================================================== durum ve önizleme

        void RefreshAllStatus()
        {
            registry?.RefreshStatus();
            foreach (var tab in new[] { Tab.Links, Tab.Commands, Tab.Prerequisites })
                foreach (DataGridViewRow r in grids[tab].Rows) RefreshRowStatus(r);
        }

        void RefreshRowStatus(DataGridViewRow r)
        {
            var g = r.DataGridView;
            var setup = new GameSetup(ctx);
            bool? ok;
            string tip;
            if (g == grids[Tab.Links])
            {
                ok = setup.LinkStatus(ReadLink(r));
                tip = ok == true ? "Bağlantı doğru hedefi gösteriyor" : "Bağlantı yok veya başka yeri gösteriyor — başlatınca kurulur";
            }
            else if (g == grids[Tab.Commands])
            {
                ok = File.Exists(ctx.Expand(ReadCommand(r).File));
                tip = ok == true ? "Program bulundu" : "Program bulunamadı";
            }
            else if (g == grids[Tab.Prerequisites])
            {
                var e = ReadPrereq(r);
                bool installed = setup.PrereqInstalled(e);
                bool hasFile = File.Exists(ctx.Expand(e.File));
                bool canDownload = ctx.Config.DownloadPrereqs && PrereqDownloader.HasSource(ctx, e);
                ok = installed ? true : hasFile || canDownload ? (bool?)null : false;
                tip = installed ? "Kurulu — atlanacak" + (hasFile ? "" : " (kurulum dosyası yok)")
                    : hasFile ? "Kurulu değil — başlatınca kurulacak"
                    : canDownload ? "Kurulu değil — kurulum dosyası indirilip kurulacak"
                    : "Kurulu değil ve kurulum dosyası bulunamadı";
            }
            else return;

            var cell = r.Cells["Durum"];
            cell.Value = ok == true ? "✔" : ok == false ? "✖" : "●";
            cell.Style.ForeColor = ok == true ? Theme.Ok : ok == false ? Theme.Bad : Theme.Accent;
            cell.Style.SelectionForeColor = cell.Style.ForeColor;
            cell.ToolTipText = tip;
        }

        void UpdateResolved()
        {
            var g = grids.TryGetValue(current, out var gg) ? gg : null;
            var r = g?.CurrentRow;
            if (r == null || current == Tab.Variables || current == Tab.Registry) { resolved.Text = ""; return; }
            string text;
            switch (current)
            {
                case Tab.Links:
                    var l = ReadLink(r);
                    text = $"{ctx.Expand(l.Link)}  →  {ctx.Expand(l.Target)}";
                    break;
                case Tab.Commands:
                    var c = ReadCommand(r);
                    text = $"{ctx.Expand(c.File)} {ctx.Expand(c.Args)}";
                    break;
                default:
                    var p = ReadPrereq(r);
                    text = $"{ctx.Expand(p.File)} {ctx.Expand(p.Args)}   •   kontrol: {(p.CheckValue.StartsWith("HK", StringComparison.OrdinalIgnoreCase) ? p.CheckValue : ctx.Expand(p.CheckValue))}";
                    break;
            }
            resolved.Text = "▶  " + text;
        }

        // ================================================================== düzenleme

        void AddRow()
        {
            var g = grids[current];
            int i = g.Rows.Add();
            var r = g.Rows[i];
            switch (current)
            {
                case Tab.Links: SetModes(r, ModeMask.All); break;
                case Tab.Commands: r.Cells["Bekle"].Value = true; r.Cells["Gecikme"].Value = "0"; SetModes(r, ModeMask.All); break;
                case Tab.Prerequisites: r.Cells["Kontrol"].Value = PrereqEntry.CheckFolder; r.Cells["Kurulum dosyası"].Value = @".\" + SetupConfig.PrereqFolder + @"\"; SetModes(r, ModeMask.All); break;
            }
            RefreshRowStatus(r);
            g.CurrentCell = r.Cells[1];
            g.BeginEdit(true);
        }

        void DeleteRow()
        {
            var g = grids[current];
            if (g.CurrentRow == null) return;
            g.Rows.Remove(g.CurrentRow);
            UpdateResolved();
        }

        void MoveRow(int dir)
        {
            var g = grids[current];
            var r = g.CurrentRow;
            if (r == null) return;
            int i = r.Index, j = i + dir;
            if (j < 0 || j >= g.Rows.Count) return;
            int col = g.CurrentCell.ColumnIndex;
            g.EndEdit();
            g.Rows.RemoveAt(i);
            g.Rows.Insert(j, r);
            g.CurrentCell = g.Rows[j].Cells[col];
        }

        void ResetDefaults()
        {
            string what = tabButtons[current].Text;
            if (MessageBox.Show(this, $"\"{what}\" listesi varsayılan haline döndürülsün mü?\n(KAYDET'e basmadan dosyaya yazılmaz.)",
                    "Varsayılanlara dön", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

            var g = grids[current];
            g.Rows.Clear();
            switch (current)
            {
                case Tab.Links:
                    foreach (var e in SetupConfig.DefaultLinks())
                    {
                        var r = g.Rows[g.Rows.Add()];
                        r.Cells["Bağlantı (oluşacağı yer)"].Value = e.Link; r.Cells["Hedef klasör"].Value = e.Target; SetModes(r, e.Modes);
                    }
                    break;
                case Tab.Commands:
                    foreach (var e in SetupConfig.DefaultCommands())
                    {
                        var r = g.Rows[g.Rows.Add()];
                        r.Cells["Ad"].Value = e.Name; r.Cells["Program"].Value = e.File; r.Cells["Parametreler"].Value = e.Args;
                        r.Cells["Bekle"].Value = e.Wait; r.Cells["Gecikme"].Value = e.Delay.ToString(); SetModes(r, e.Modes);
                    }
                    break;
                case Tab.Prerequisites:
                    foreach (var e in SetupConfig.DefaultPrerequisites(ctx))
                    {
                        var r = g.Rows[g.Rows.Add()];
                        r.Cells["Ad"].Value = e.Name; r.Cells["Kurulum dosyası"].Value = e.File; r.Cells["Parametreler"].Value = e.Args;
                        r.Cells["Kontrol"].Value = e.CheckType; r.Cells["Kontrol değeri"].Value = e.CheckValue; r.Cells["İndirme adresi"].Value = e.Url; SetModes(r, e.Modes);
                    }
                    break;
            }
            foreach (DataGridViewRow r in g.Rows) RefreshRowStatus(r);
            SetFooter("Varsayılanlar yüklendi — kalıcı olması için KAYDET'e basın", Theme.Accent);
        }

        void Save()
        {
            foreach (var g in grids.Values) g.EndEdit();

            var s = new SetupConfig();
            if (!registry.TryGetEntries(out var regs, out string regError))
            {
                ShowTab(Tab.Registry);
                // .reg metni hatasını panel zaten gösterdi (satır numarasıyla)
                if (!regError.StartsWith("Registry .reg")) SetFooter(regError, Theme.Bad);
                return;
            }
            s.Registry = regs;
            foreach (DataGridViewRow r in grids[Tab.Links].Rows)
            {
                var e = ReadLink(r);
                if (e.Link.Length == 0 && e.Target.Length == 0) continue;
                if (e.Link.Length == 0 || e.Target.Length == 0) { Invalid(Tab.Links, r, "Bağlantı ve hedef boş olamaz"); return; }
                s.Links.Add(e);
            }
            foreach (DataGridViewRow r in grids[Tab.Commands].Rows)
            {
                var e = ReadCommand(r);
                if (e.File.Length == 0) { if (e.Name.Length == 0) continue; Invalid(Tab.Commands, r, "Program yolu boş olamaz"); return; }
                if (e.Name.Length == 0) e.Name = Path.GetFileNameWithoutExtension(e.File);
                s.Commands.Add(e);
            }
            foreach (DataGridViewRow r in grids[Tab.Prerequisites].Rows)
            {
                var e = ReadPrereq(r);
                if (e.File.Length == 0 || e.File.TrimEnd('\\') == "." || e.File.TrimEnd('\\') == @".\" + SetupConfig.PrereqFolder) { if (e.Name.Length == 0) continue; Invalid(Tab.Prerequisites, r, "Kurulum dosyası boş olamaz"); return; }
                if (e.CheckType != PrereqEntry.CheckAlways && e.CheckValue.Length == 0) { Invalid(Tab.Prerequisites, r, "Kontrol değeri boş olamaz (ya da kontrolü \"her-zaman\" yapın)"); return; }
                if (e.Name.Length == 0) e.Name = Path.GetFileNameWithoutExtension(e.File);
                s.Prerequisites.Add(e);
            }

            try
            {
                ctx.Config.Setup = s;
                ctx.SaveConfig();
                ctx.Log.Write($"Kurulum ayarları kaydedildi ({s.Registry.Count} registry, {s.Links.Count} bağlantı, {s.Commands.Count} komut, {s.Prerequisites.Count} kurulum)");
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex) { SetFooter("Kaydedilemedi: " + ex.Message, Theme.Bad); }
        }

        void Invalid(Tab tab, DataGridViewRow r, string message)
        {
            ShowTab(tab);
            grids[tab].CurrentCell = r.Cells[1];
            SetFooter($"Satır {r.Index + 1}: {message}", Theme.Bad);
        }
    }
}
