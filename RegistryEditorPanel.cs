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
    /// Registry listesinin regedit benzeri düzenleyicisi: solda anahtar ağacı, sağda seçili anahtarın değerleri.
    /// İstenirse tüm liste .reg metni olarak düzenlenebilir veya bir .reg dosyasından aktarılabilir.
    /// </summary>
    class RegistryEditorPanel : Panel
    {
        const string LocalMachine = "HKEY_LOCAL_MACHINE", CurrentUser = "HKEY_CURRENT_USER";
        const string DefaultName = "(Varsayılan)";

        readonly GameContext ctx;
        readonly Action<string, Color?> footer;
        readonly List<RegEntry> entries;
        readonly HashSet<string> emptyKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // henüz değeri olmayan yeni anahtarlar
        readonly Dictionary<RegEntry, bool?> status = new Dictionary<RegEntry, bool?>();

        readonly TreeView tree;
        readonly DataGridView values;
        readonly TextBox address;
        readonly Label resolved;
        readonly SplitContainer split;
        readonly TextBox regText;
        readonly Button btnTextMode, btnNewKey, btnNewValue, btnDelValue, btnDelKey;
        bool textMode;

        public RegistryEditorPanel(GameContext ctx, IEnumerable<RegEntry> source, Action<string, Color?> footer)
        {
            this.ctx = ctx;
            this.footer = footer;
            entries = source.Select(e => e.Clone()).ToList();
            BackColor = Theme.Back;
            Dock = DockStyle.Fill;

            // ---- üst araç çubuğu
            var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 46, BackColor = Theme.Back, WrapContents = false, Padding = new Padding(0, 0, 0, 8) };
            Button Tool(string text, int w, Action click)
            {
                var b = Theme.Button(text);
                b.Width = w;
                b.Margin = new Padding(0, 0, 8, 0);
                b.Click += (s, e) => click();
                bar.Controls.Add(b);
                return b;
            }
            btnNewKey = Tool("📁  Yeni anahtar", 140, NewKey);
            btnNewValue = Tool("＋  Yeni değer", 124, NewValue);
            btnDelValue = Tool("Değeri sil", 100, DeleteValue);
            btnDelKey = Tool("Anahtarı sil", 112, DeleteKey);
            Tool("↻  Durum", 92, () => { RefreshStatus(); footer("Durum yenilendi", null); });
            btnTextMode = Tool("📝  .reg olarak düzenle", 190, ToggleTextMode);
            Tool("📂  .reg dosyasından aktar", 200, ImportFile);
            Tool("↺  Varsayılanlar", 136, ResetDefaults);

            // ---- ağaç
            tree = new TreeView
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.Panel,
                ForeColor = Theme.Text,
                BorderStyle = BorderStyle.None,
                LineColor = Theme.Border,
                Font = Theme.Ui(9.5f),
                ItemHeight = 26,
                HideSelection = false,
                FullRowSelect = true,
                ShowLines = true,
                LabelEdit = true,
                DrawMode = TreeViewDrawMode.OwnerDrawText,
                ImageList = FolderIcons(),
            };
            tree.DrawNode += DrawNode;
            tree.AfterSelect += (s, e) => ShowValues();
            tree.BeforeLabelEdit += (s, e) => { if (e.Node.Parent == null) e.CancelEdit = true; };
            tree.AfterLabelEdit += RenameKey;
            tree.NodeMouseClick += (s, e) => { if (e.Button == MouseButtons.Right) tree.SelectedNode = e.Node; };
            tree.ContextMenuStrip = Menu(("Yeni anahtar", NewKey), ("Yeni değer", NewValue), ("Yeniden adlandır", () => tree.SelectedNode?.BeginEdit()), ("Anahtarı sil", DeleteKey));
            tree.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.F2) tree.SelectedNode?.BeginEdit();
                else if (e.KeyCode == Keys.Delete) DeleteKey();
            };

            // ---- değerler
            // regedit'teki adres çubuğu: tek satır, kopyalanabilir
            address = new TextBox { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, ForeColor = Theme.TextDim, BackColor = Theme.PanelLight, Font = Theme.Ui(9f), TabStop = false };
            var addressBar = new Panel { Dock = DockStyle.Top, Height = 30, BackColor = Theme.PanelLight, Padding = new Padding(8, 7, 8, 0) };
            addressBar.Controls.Add(address);
            resolved = new Label { Dock = DockStyle.Bottom, Height = 28, ForeColor = Theme.Ok, BackColor = Theme.Back, Font = Theme.Ui(9f), TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, UseMnemonic = false };
            values = BuildValuesGrid();
            values.ContextMenuStrip = Menu(("Yeni değer", NewValue), ("Değeri sil", DeleteValue));

            split = new SplitContainer
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.Border,
                SplitterWidth = 4,
                FixedPanel = FixedPanel.Panel1,
            };
            split.Panel1.BackColor = Theme.Panel;
            split.Panel2.BackColor = Theme.Panel;
            split.Panel1.Controls.Add(tree);
            split.Panel2.Controls.Add(values);
            split.Panel2.Controls.Add(addressBar);
            split.Panel2.Controls.Add(resolved);
            values.BringToFront();

            // ---- .reg metni
            regText = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ScrollBars = ScrollBars.Both,
                WordWrap = false,
                AcceptsTab = true,
                BorderStyle = BorderStyle.None,
                BackColor = Color.FromArgb(14, 17, 22),
                ForeColor = Color.FromArgb(214, 222, 235),
                Font = new Font("Consolas", 10.5f),
                Visible = false,
                MaxLength = 0,
            };

            Controls.Add(split);
            Controls.Add(regText);
            Controls.Add(bar);
            split.BringToFront();
            regText.BringToFront();

            RefreshStatus();
            RebuildTree(null);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            // Sol panel genişliğini ilk yerleşimde ayarla (SplitContainer boyutu belli olunca)
            if (split != null && split.Width > 500 && split.SplitterDistance != 440 && !splitSet)
            {
                split.SplitterDistance = 440;
                splitSet = true;
            }
        }
        bool splitSet;

        // ================================================================== görünüm parçaları

        static ImageList FolderIcons()
        {
            var list = new ImageList { ImageSize = new Size(18, 18), ColorDepth = ColorDepth.Depth32Bit };
            list.Images.Add("closed", Folder(false));
            list.Images.Add("open", Folder(true));
            list.Images.Add("pc", Computer());
            return list;
        }

        static Bitmap Folder(bool open)
        {
            var bmp = new Bitmap(18, 18);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var back = Color.FromArgb(214, 160, 52);
                var front = open ? Color.FromArgb(250, 205, 100) : Color.FromArgb(240, 188, 74);
                using (var b = new SolidBrush(back))
                {
                    g.FillRectangle(b, 1, 3, 7, 3);
                    g.FillRectangle(b, 1, 5, 16, 11);
                }
                using (var b = new SolidBrush(front))
                {
                    if (open) g.FillPolygon(b, new[] { new Point(3, 8), new Point(17, 8), new Point(15, 16), new Point(1, 16) });
                    else g.FillRectangle(b, 1, 7, 16, 9);
                }
            }
            return bmp;
        }

        static Bitmap Computer()
        {
            var bmp = new Bitmap(18, 18);
            using (var g = Graphics.FromImage(bmp))
            {
                using (var b = new SolidBrush(Color.FromArgb(120, 170, 230))) g.FillRectangle(b, 2, 2, 14, 10);
                using (var b = new SolidBrush(Color.FromArgb(30, 40, 60))) g.FillRectangle(b, 4, 4, 10, 6);
                using (var b = new SolidBrush(Color.FromArgb(160, 170, 185))) { g.FillRectangle(b, 7, 12, 4, 2); g.FillRectangle(b, 4, 14, 10, 2); }
            }
            return bmp;
        }

        ContextMenuStrip Menu(params (string text, Action action)[] items)
        {
            var m = new ContextMenuStrip { BackColor = Theme.PanelLight, ForeColor = Theme.Text, ShowImageMargin = false, Renderer = new ToolStripProfessionalRenderer(new DarkMenuColors()) };
            foreach (var (text, action) in items) m.Items.Add(text, null, (s, e) => action());
            return m;
        }

        class DarkMenuColors : ProfessionalColorTable
        {
            public override Color MenuItemSelected => Color.FromArgb(70, 52, 24);
            public override Color MenuItemBorder => Theme.Accent;
            public override Color MenuBorder => Theme.Border;
            public override Color ToolStripDropDownBackground => Theme.PanelLight;
        }

        void DrawNode(object sender, DrawTreeNodeEventArgs e)
        {
            if (e.Bounds.IsEmpty) return;
            bool selected = (e.State & TreeNodeStates.Selected) != 0;
            var rect = new Rectangle(e.Bounds.X, e.Bounds.Y, tree.ClientSize.Width - e.Bounds.X, e.Bounds.Height);
            using (var b = new SolidBrush(selected ? Color.FromArgb(70, 52, 24) : Theme.Panel)) e.Graphics.FillRectangle(b, rect);
            var color = e.Node.ForeColor.IsEmpty ? Theme.Text : e.Node.ForeColor;
            TextRenderer.DrawText(e.Graphics, e.Node.Text, e.Node.NodeFont ?? tree.Font, new Point(e.Bounds.X + 2, e.Bounds.Y + (e.Bounds.Height - tree.Font.Height) / 2),
                selected ? Color.White : color, TextFormatFlags.NoPrefix);
        }

        DataGridView BuildValuesGrid()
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
                ColumnHeadersHeight = 32,
                EditMode = DataGridViewEditMode.EditOnEnter,
                CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
                ShowCellToolTips = true,
                ScrollBars = ScrollBars.Vertical,
            };
            g.RowTemplate.Height = 28;
            g.DefaultCellStyle.BackColor = Theme.Panel;
            g.DefaultCellStyle.ForeColor = Theme.Text;
            g.DefaultCellStyle.SelectionBackColor = Color.FromArgb(70, 52, 24);
            g.DefaultCellStyle.SelectionForeColor = Color.White;
            g.DefaultCellStyle.Font = Theme.Ui(9.25f);
            g.ColumnHeadersDefaultCellStyle.BackColor = Theme.PanelLight;
            g.ColumnHeadersDefaultCellStyle.ForeColor = Theme.Accent;
            g.ColumnHeadersDefaultCellStyle.SelectionBackColor = Theme.PanelLight;
            g.ColumnHeadersDefaultCellStyle.Font = Theme.Ui(9.25f, FontStyle.Bold);

            g.Columns.Add(new DataGridViewTextBoxColumn { Name = "Durum", HeaderText = "", AutoSizeMode = DataGridViewAutoSizeColumnMode.None, Width = 38, ReadOnly = true, SortMode = DataGridViewColumnSortMode.NotSortable,
                DefaultCellStyle = { Alignment = DataGridViewContentAlignment.MiddleCenter, Font = Theme.Ui(11f, FontStyle.Bold) } });
            g.Columns.Add(new DataGridViewTextBoxColumn { Name = "Ad", HeaderText = "Ad", FillWeight = 24, SortMode = DataGridViewColumnSortMode.NotSortable });
            var type = new DataGridViewComboBoxColumn { Name = "Tür", HeaderText = "Tür", FillWeight = 15, FlatStyle = FlatStyle.Flat, SortMode = DataGridViewColumnSortMode.NotSortable };
            type.Items.AddRange("REG_SZ", "REG_EXPAND_SZ", "REG_DWORD");
            g.Columns.Add(type);
            g.Columns.Add(new DataGridViewTextBoxColumn { Name = "Veri", HeaderText = "Veri", FillWeight = 40, SortMode = DataGridViewColumnSortMode.NotSortable });
            foreach (var (name, header) in new[] { ("LAN", "LAN"), ("CNC", "C&C"), ("GO", "GO") })
                g.Columns.Add(new DataGridViewCheckBoxColumn { Name = name, HeaderText = header, FillWeight = 7, MinimumWidth = 42, FlatStyle = FlatStyle.Flat, SortMode = DataGridViewColumnSortMode.NotSortable });

            g.CellEndEdit += (s, e) => CommitRow(g.Rows[e.RowIndex]);
            g.CurrentCellDirtyStateChanged += (s, e) =>
            {
                if (g.CurrentCell is DataGridViewCheckBoxCell || g.CurrentCell is DataGridViewComboBoxCell)
                    g.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            g.CellValueChanged += (s, e) =>
            {
                if (e.RowIndex >= 0 && (g.Columns[e.ColumnIndex] is DataGridViewCheckBoxColumn || g.Columns[e.ColumnIndex] is DataGridViewComboBoxColumn))
                    CommitRow(g.Rows[e.RowIndex]);
            };
            g.CurrentCellChanged += (s, e) => UpdateResolved();
            g.DataError += (s, e) => e.ThrowException = false;
            g.EditingControlShowing += (s, e) => { e.Control.BackColor = Theme.PanelLight; e.Control.ForeColor = Theme.Text; };
            g.KeyDown += (s, e) => { if (e.KeyCode == Keys.Delete && !g.IsCurrentCellInEditMode) DeleteValue(); };
            return g;
        }

        // ================================================================== ağaç

        static string HiveName(string hive) =>
            hive.Equals("HKCU", StringComparison.OrdinalIgnoreCase) || hive.Equals(CurrentUser, StringComparison.OrdinalIgnoreCase) ? CurrentUser : LocalMachine;

        static string HiveShort(string hiveName) => hiveName == CurrentUser ? "HKCU" : "HKLM";

        static string FullPath(RegEntry e) => HiveName(e.Hive) + "\\" + e.Key.Trim('\\');

        /// <summary>Seçili düğümün tam yolu (HKEY_...\anahtar); seçim yoksa null.</summary>
        string SelectedPath => tree.SelectedNode?.Tag as string;

        void RebuildTree(string selectPath)
        {
            selectPath = selectPath ?? SelectedPath;
            var expanded = new HashSet<string>(AllNodes(tree.Nodes).Where(n => n.IsExpanded).Select(n => (string)n.Tag), StringComparer.OrdinalIgnoreCase);
            bool first = tree.Nodes.Count == 0;

            tree.BeginUpdate();
            tree.Nodes.Clear();
            var roots = new Dictionary<string, TreeNode>(StringComparer.OrdinalIgnoreCase);
            foreach (var hive in new[] { LocalMachine, CurrentUser })
            {
                var n = new TreeNode(hive) { Tag = hive, ImageKey = "pc", SelectedImageKey = "pc" };
                tree.Nodes.Add(n);
                roots[hive] = n;
            }

            var paths = entries.Select(FullPath).Concat(emptyKeys).Distinct(StringComparer.OrdinalIgnoreCase);
            var nodes = new Dictionary<string, TreeNode>(roots, StringComparer.OrdinalIgnoreCase);
            foreach (var path in paths)
            {
                var parts = path.Split('\\');
                string cur = parts[0];
                for (int i = 1; i < parts.Length; i++)
                {
                    string next = cur + "\\" + parts[i];
                    if (!nodes.TryGetValue(next, out var node))
                    {
                        node = new TreeNode(parts[i]) { Tag = next, ImageKey = "closed", SelectedImageKey = "open" };
                        nodes[cur].Nodes.Add(node);
                        nodes[next] = node;
                    }
                    cur = next;
                }
            }

            ColorNodes(nodes.Values);

            foreach (var n in nodes.Values)
                if (expanded.Contains((string)n.Tag)) n.Expand();
            if (first)
            {
                // İlk açılışta değer içeren tüm anahtarları görünür yap
                foreach (var e in entries)
                    if (nodes.TryGetValue(FullPath(e), out var n)) n.EnsureVisible();
            }
            tree.EndUpdate();

            if (selectPath != null && nodes.TryGetValue(selectPath, out var sel)) { tree.SelectedNode = sel; sel.EnsureVisible(); }
            else if (entries.Count > 0 && nodes.TryGetValue(FullPath(entries[0]), out var firstNode)) tree.SelectedNode = firstNode;
            else tree.SelectedNode = tree.Nodes[0];
            ShowValues();
        }

        static IEnumerable<TreeNode> AllNodes(TreeNodeCollection nodes)
        {
            foreach (TreeNode n in nodes)
            {
                yield return n;
                foreach (var c in AllNodes(n.Nodes)) yield return c;
            }
        }

        // Değerleri registry'dekinden farklı olan anahtarlar kırmızı, değeri olanlar kalın
        void ColorNodes(IEnumerable<TreeNode> nodes)
        {
            foreach (var n in nodes)
            {
                string path = (string)n.Tag;
                var own = entries.Where(e => string.Equals(FullPath(e), path, StringComparison.OrdinalIgnoreCase)).ToList();
                n.ForeColor = own.Any(e => status.TryGetValue(e, out var st) && st != true) ? Theme.Bad
                            : own.Count > 0 ? Theme.Ok : Color.Empty;
                n.ToolTipText = own.Count == 0 ? null : $"{own.Count} değer";
            }
        }

        void RenameKey(object sender, NodeLabelEditEventArgs e)
        {
            if (e.Label == null) return; // vazgeçildi
            string label = e.Label.Trim().Trim('\\');
            if (label.Length == 0 || label.Contains("\\")) { e.CancelEdit = true; footer("Anahtar adı boş olamaz ve \\ içeremez", Theme.Bad); return; }

            string oldPath = (string)e.Node.Tag;
            string newPath = (string)e.Node.Parent.Tag + "\\" + label;
            if (string.Equals(oldPath, newPath, StringComparison.Ordinal)) return;
            e.CancelEdit = true; // ağacı kendimiz yeniden kuracağız

            foreach (var en in entries)
            {
                string full = FullPath(en);
                if (IsUnder(full, oldPath)) SetFullPath(en, newPath + full.Substring(oldPath.Length));
            }
            foreach (var k in emptyKeys.Where(k => IsUnder(k, oldPath)).ToList())
            {
                emptyKeys.Remove(k);
                emptyKeys.Add(newPath + k.Substring(oldPath.Length));
            }
            BeginInvoke(new Action(() => { RefreshStatus(); RebuildTree(newPath); }));
        }

        static bool IsUnder(string path, string parent) =>
            path.Equals(parent, StringComparison.OrdinalIgnoreCase) || path.StartsWith(parent + "\\", StringComparison.OrdinalIgnoreCase);

        static void SetFullPath(RegEntry e, string full)
        {
            int slash = full.IndexOf('\\');
            e.Hive = HiveShort(full.Substring(0, slash));
            e.Key = full.Substring(slash + 1);
        }

        void NewKey()
        {
            if (textMode) return;
            string parent = SelectedPath ?? LocalMachine;
            string name = "Yeni anahtar #1";
            for (int i = 2; KeyExists(parent + "\\" + name); i++) name = "Yeni anahtar #" + i;
            string path = parent + "\\" + name;
            emptyKeys.Add(path);
            RebuildTree(path);
            tree.SelectedNode?.BeginEdit();
            footer("Yeni anahtara değer eklenmezse kaydedilmez", null);
        }

        bool KeyExists(string path) =>
            emptyKeys.Contains(path) || entries.Any(e => IsUnder(FullPath(e), path));

        void DeleteKey()
        {
            if (textMode) return;
            var node = tree.SelectedNode;
            if (node == null || node.Parent == null) { footer("Silmek için bir anahtar seçin", Theme.Bad); return; }
            string path = (string)node.Tag;
            int count = entries.Count(e => IsUnder(FullPath(e), path));
            if (count > 0 && MessageBox.Show(FindForm(), $"\"{node.Text}\" anahtarı ve altındaki {count} değer listeden silinsin mi?\n(KAYDET'e basmadan dosyaya yazılmaz.)",
                    "Anahtarı sil", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            entries.RemoveAll(e => IsUnder(FullPath(e), path));
            emptyKeys.RemoveWhere(k => IsUnder(k, path));
            RebuildTree((string)node.Parent.Tag);
        }

        // ================================================================== değerler

        void ShowValues()
        {
            string path = SelectedPath;
            values.Rows.Clear();
            address.Text = "Bilgisayar\\" + (path ?? "");
            bool isKey = path != null && path.Contains("\\");
            btnNewValue.Enabled = btnDelKey.Enabled = isKey && !textMode;
            btnDelValue.Enabled = !textMode;
            if (path == null) { UpdateResolved(); return; }

            foreach (var e in entries.Where(x => string.Equals(FullPath(x), path, StringComparison.OrdinalIgnoreCase)))
            {
                var r = values.Rows[values.Rows.Add()];
                r.Tag = e;
                FillRow(r, e);
            }
            UpdateResolved();
        }

        void FillRow(DataGridViewRow r, RegEntry e)
        {
            // Hücreler tek tek doldurulurken CellValueChanged tetiklenir; yarım satırı geri yazmasın
            filling = true;
            try
            {
                r.Cells["Ad"].Value = e.Name == "@" || e.Name == "" ? DefaultName : e.Name;
                r.Cells["Tür"].Value = "REG_" + (new[] { "SZ", "EXPAND_SZ", "DWORD" }.Contains(e.Type) ? e.Type : "SZ");
                r.Cells["Veri"].Value = e.Value;
                r.Cells["LAN"].Value = e.Modes.HasFlag(ModeMask.Lan);
                r.Cells["CNC"].Value = e.Modes.HasFlag(ModeMask.Cnc);
                r.Cells["GO"].Value = e.Modes.HasFlag(ModeMask.Go);
            }
            finally { filling = false; }
            PaintStatus(r, e);
        }
        bool filling;

        void PaintStatus(DataGridViewRow r, RegEntry e)
        {
            status.TryGetValue(e, out var ok);
            var cell = r.Cells["Durum"];
            cell.Value = ok == true ? "✔" : ok == false ? "✖" : "●";
            cell.Style.ForeColor = cell.Style.SelectionForeColor = ok == true ? Theme.Ok : ok == false ? Theme.Bad : Theme.Accent;
            cell.ToolTipText = ok == true ? "Registry'de bu değer var"
                             : ok == false ? "Registry'de yok veya farklı — başlatınca yazılır"
                             : "Değer geçersiz (REG_DWORD sayı olmalı)";
        }

        void CommitRow(DataGridViewRow r)
        {
            if (filling || !(r.Tag is RegEntry e)) return;
            string name = Convert.ToString(r.Cells["Ad"].Value)?.Trim() ?? "";
            e.Name = name == "" || name == DefaultName ? "@" : name;
            string type = Convert.ToString(r.Cells["Tür"].Value) ?? "REG_SZ";
            e.Type = type.StartsWith("REG_") ? type.Substring(4) : type;
            e.Value = Convert.ToString(r.Cells["Veri"].Value) ?? "";
            if (e.Type == "DWORD" && RegText.TryParseDword(e.Value, out uint d) && !e.Value.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                e.Value = "0x" + d.ToString("X8");
            e.Modes = (r.Cells["LAN"].Value is bool a && a ? ModeMask.Lan : 0)
                    | (r.Cells["CNC"].Value is bool b && b ? ModeMask.Cnc : 0)
                    | (r.Cells["GO"].Value is bool c && c ? ModeMask.Go : 0);
            status[e] = new GameSetup(ctx).RegistryStatus(e);
            if (Convert.ToString(r.Cells["Veri"].Value) != e.Value) r.Cells["Veri"].Value = e.Value;
            PaintStatus(r, e);
            if (tree.SelectedNode != null) ColorNodes(new[] { tree.SelectedNode });
            tree.Invalidate();
            UpdateResolved();
        }

        void NewValue()
        {
            if (textMode) return;
            string path = SelectedPath;
            if (path == null || !path.Contains("\\")) { footer("Önce soldan bir anahtar seçin (veya Yeni anahtar)", Theme.Bad); return; }
            var e = new RegEntry { Name = "Yeni değer #1", Type = "SZ", Value = "" };
            SetFullPath(e, path);
            for (int i = 2; entries.Any(x => RegText.Same(x, e)); i++) e.Name = "Yeni değer #" + i;
            entries.Add(e);
            emptyKeys.Remove(path);
            status[e] = new GameSetup(ctx).RegistryStatus(e);
            var r = values.Rows[values.Rows.Add()];
            r.Tag = e;
            FillRow(r, e);
            values.CurrentCell = r.Cells["Ad"];
            values.BeginEdit(true);
        }

        void DeleteValue()
        {
            if (textMode) return;
            if (!(values.CurrentRow?.Tag is RegEntry e)) { footer("Silmek için sağdan bir değer seçin", Theme.Bad); return; }
            entries.Remove(e);
            if (!entries.Any(x => string.Equals(FullPath(x), FullPath(e), StringComparison.OrdinalIgnoreCase)))
                emptyKeys.Add(FullPath(e)); // anahtar ağaçta kalsın
            values.Rows.Remove(values.CurrentRow);
            if (tree.SelectedNode != null) ColorNodes(new[] { tree.SelectedNode });
            tree.Invalidate();
            UpdateResolved();
        }

        void UpdateResolved()
        {
            if (!(values.CurrentRow?.Tag is RegEntry e)) { resolved.Text = "  Değer seçin. Ad, tür ve veri hücrelerine tıklayarak düzenleyebilirsiniz."; resolved.ForeColor = Theme.TextDim; return; }
            string data = e.Type == "DWORD" ? (RegText.TryParseDword(e.Value, out uint d) ? $"0x{d:x8} ({d})" : e.Value) : ctx.Expand(e.Value);
            resolved.Text = $"  ▶  Bu bilgisayarda yazılacak:  {(e.Name == "@" ? DefaultName : e.Name)} = {data}";
            resolved.ForeColor = Theme.Ok;
        }

        // ================================================================== durum

        public void RefreshStatus()
        {
            var setup = new GameSetup(ctx);
            status.Clear();
            foreach (var e in entries) status[e] = setup.RegistryStatus(e);
            if (tree.Nodes.Count > 0)
            {
                ColorNodes(AllNodes(tree.Nodes).ToList());
                tree.Invalidate();
                foreach (DataGridViewRow r in values.Rows)
                    if (r.Tag is RegEntry e) PaintStatus(r, e);
            }
        }

        // ================================================================== .reg metni

        void ToggleTextMode()
        {
            values.EndEdit();
            if (!textMode)
            {
                regText.Text = RegText.ToText(entries).Replace("\n", "\r\n").Replace("\r\r\n", "\r\n");
                SetTextMode(true);
                footer(".reg metnini düzenleyin; ağaç görünümüne dönünce uygulanır", null);
                return;
            }
            if (ApplyText()) SetTextMode(false);
        }

        void SetTextMode(bool on)
        {
            textMode = on;
            regText.Visible = on;
            split.Visible = !on;
            btnTextMode.Text = on ? "🌳  Ağaç görünümüne dön" : "📝  .reg olarak düzenle";
            btnTextMode.ForeColor = on ? Theme.Accent : Theme.Text;
            btnNewKey.Enabled = btnNewValue.Enabled = btnDelValue.Enabled = btnDelKey.Enabled = !on;
            if (on) { regText.Focus(); regText.SelectionStart = regText.TextLength; regText.SelectionLength = 0; }
            else ShowValues();
        }

        /// <summary>Metni çözümleyip listeye uygular; hata varsa ilk hatalı satırı seçer ve false döner.</summary>
        bool ApplyText()
        {
            var parsed = RegText.Parse(regText.Text, null, out var errors);
            if (errors.Count > 0)
            {
                var first = errors[0];
                footer(first + (errors.Count > 1 ? $"   (toplam {errors.Count} hata)" : ""), Theme.Bad);
                SelectLine(first.Line);
                return false;
            }
            entries.Clear();
            entries.AddRange(parsed);
            emptyKeys.Clear();
            RefreshStatus();
            RebuildTree(null);
            footer($".reg metni uygulandı: {parsed.Count} değer", Theme.Ok);
            return true;
        }

        void SelectLine(int line)
        {
            int index = regText.GetFirstCharIndexFromLine(Math.Max(0, line - 1));
            if (index < 0) return;
            int end = regText.Text.IndexOf('\n', index);
            regText.Focus();
            regText.Select(index, (end < 0 ? regText.TextLength : end) - index);
            regText.ScrollToCaret();
        }

        void ImportFile()
        {
            if (textMode && !ApplyText()) return;
            using (var d = new OpenFileDialog { Filter = "Kayıt dosyası (*.reg)|*.reg|Tüm dosyalar|*.*", Title = ".reg dosyasından aktar", InitialDirectory = ctx.Root })
            {
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                List<RegEntry> parsed;
                List<RegText.ParseError> errors;
                try { parsed = RegText.Parse(File.ReadAllText(d.FileName), ctx.Config.RegOriginalRoot, out errors); }
                catch (Exception ex) { footer("Okunamadı: " + ex.Message, Theme.Bad); return; }

                int added = 0, updated = 0;
                foreach (var p in parsed)
                {
                    int i = entries.FindIndex(x => RegText.Same(x, p));
                    if (i >= 0) { p.Modes = entries[i].Modes; entries[i] = p; updated++; }
                    else { entries.Add(p); added++; }
                    emptyKeys.Remove(FullPath(p));
                }
                RefreshStatus();
                RebuildTree(parsed.Count > 0 ? FullPath(parsed[0]) : null);
                if (textMode) regText.Text = RegText.ToText(entries).Replace("\n", "\r\n").Replace("\r\r\n", "\r\n");

                string msg = $"{Path.GetFileName(d.FileName)}: {added} değer eklendi, {updated} güncellendi";
                if (errors.Count > 0) msg += $" — {errors.Count} satır atlandı ({errors[0]})";
                footer(msg + ". Kalıcı olması için KAYDET'e basın.", errors.Count > 0 ? Theme.Accent : Theme.Ok);
            }
        }

        void ResetDefaults()
        {
            string extra = File.Exists(ctx.RegFile) ? "\n\nKayıtlar MetroKafeReg.reg dosyasından yeniden aktarılacak." : "";
            if (MessageBox.Show(FindForm(), $"Registry listesi varsayılan haline döndürülsün mü?{extra}\n(KAYDET'e basmadan dosyaya yazılmaz.)",
                    "Varsayılanlara dön", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            entries.Clear();
            entries.AddRange(SetupConfig.DefaultRegistry(ctx, ctx.Config));
            emptyKeys.Clear();
            RefreshStatus();
            RebuildTree(null);
            if (textMode) regText.Text = RegText.ToText(entries).Replace("\n", "\r\n").Replace("\r\r\n", "\r\n");
            footer("Varsayılanlar yüklendi — kalıcı olması için KAYDET'e basın", Theme.Accent);
        }

        // ================================================================== kaydet

        /// <summary>Kaydedilecek liste; geçersiz bir şey varsa false ve hata mesajı.</summary>
        public bool TryGetEntries(out List<RegEntry> result, out string error)
        {
            result = null;
            error = null;
            values.EndEdit();
            if (textMode)
            {
                if (!ApplyText()) { error = "Registry .reg metninde hata var"; return false; }
                SetTextMode(false);
            }
            foreach (var e in entries)
            {
                if (e.Type == "DWORD" && !RegText.TryParseDword(e.Value, out _))
                {
                    RebuildTree(FullPath(e));
                    error = $"{FullPath(e)} → {e.Name}: REG_DWORD verisi sayı olmalı (örn. 0x00010004 veya 65540)";
                    return false;
                }
            }
            result = entries.Select(e => e.Clone()).ToList();
            return true;
        }

        public bool IsEditingText => textMode && regText.Focused;

        /// <summary>Yalnızca --screenshot için.</summary>
        internal void PreviewTextMode() => ToggleTextMode();
    }
}
