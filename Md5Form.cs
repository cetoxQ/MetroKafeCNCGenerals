using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace MetroKafe.GeneralsLauncher
{
    /// <summary>MetroKafeMD5Kontrol.bat yerine: MetroKafeHash.md5 listesine göre dosya kontrolü.</summary>
    class Md5Form : Form
    {
        readonly GameContext ctx;
        readonly ListView list;
        readonly ProgressBar progress;
        readonly Label summary;
        readonly Button startBtn, copyBtn;
        volatile bool cancel;
        Thread worker;

        public Md5Form(GameContext ctx)
        {
            this.ctx = ctx;
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "Dosya bütünlüğü (MD5)";
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(820, 560);
            BackColor = Theme.Back;
            ForeColor = Theme.Text;
            Font = Theme.Ui(9.5f);
            ShowInTaskbar = false;
            MinimizeBox = MaximizeBox = false;
            FormBorderStyle = FormBorderStyle.FixedDialog;

            var title = new Label { Text = "DOSYA BÜTÜNLÜĞÜ", Font = Theme.Head(15f), ForeColor = Theme.Accent, AutoSize = true, Location = new Point(18, 14) };
            summary = Theme.Label("Başlat'a basın. Oyunun boyutuna göre birkaç dakika sürebilir.", 9.5f, Theme.TextDim);
            summary.Location = new Point(20, 50);

            progress = new ProgressBar { Location = new Point(20, 80), Size = new Size(780, 14), Style = ProgressBarStyle.Continuous };

            list = new ListView
            {
                Location = new Point(20, 106),
                Size = new Size(780, 390),
                View = View.Details,
                FullRowSelect = true,
                BackColor = Theme.Panel,
                ForeColor = Theme.Text,
                BorderStyle = BorderStyle.FixedSingle,
                HeaderStyle = ColumnHeaderStyle.Nonclickable
            };
            list.Columns.Add("Durum", 100);
            list.Columns.Add("Dosya", 655);

            startBtn = Theme.Button("Başlat", true);
            startBtn.Location = new Point(670, 510);
            startBtn.Click += (s, e) => { if (worker != null && worker.IsAlive) cancel = true; else Start(); };

            copyBtn = Theme.Button("Listeyi kopyala");
            copyBtn.Location = new Point(530, 510);
            copyBtn.Enabled = false;
            copyBtn.Click += (s, e) => CopyProblems();

            var onlyBad = Theme.Label("Yalnızca hatalı ve eksik dosyalar listelenir.", 8.5f, Theme.TextDim);
            onlyBad.Location = new Point(20, 518);

            Controls.AddRange(new Control[] { title, summary, progress, list, startBtn, copyBtn, onlyBad });
            ResumeLayout(true);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            cancel = true;
            base.OnFormClosing(e);
        }

        void Start()
        {
            if (!File.Exists(ctx.HashFile))
            {
                summary.Text = "MetroKafeHash.md5 bulunamadı.";
                summary.ForeColor = Theme.Bad;
                return;
            }

            var entries = new List<KeyValuePair<string, string>>();
            foreach (var line in File.ReadAllLines(ctx.HashFile, Encoding.Default))
            {
                int star = line.IndexOf(" *", StringComparison.Ordinal);
                if (star <= 0) continue;
                entries.Add(new KeyValuePair<string, string>(line.Substring(0, star).Trim(), line.Substring(star + 2).Trim()));
            }

            list.Items.Clear();
            progress.Maximum = Math.Max(1, entries.Count);
            progress.Value = 0;
            cancel = false;
            startBtn.Text = "Durdur";
            copyBtn.Enabled = false;
            summary.ForeColor = Theme.TextDim;

            worker = new Thread(() => Check(entries)) { IsBackground = true };
            worker.Start();
        }

        void Check(List<KeyValuePair<string, string>> entries)
        {
            int ok = 0, fail = 0, missing = 0, done = 0;
            using (var md5 = MD5.Create())
            {
                foreach (var e in entries)
                {
                    if (cancel) break;
                    string path = Path.Combine(ctx.Root, e.Value);
                    string state;
                    if (!File.Exists(path)) { missing++; state = "EKSİK"; }
                    else
                    {
                        string hash;
                        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 20))
                            hash = BitConverter.ToString(md5.ComputeHash(fs)).Replace("-", "");
                        if (hash.Equals(e.Key, StringComparison.OrdinalIgnoreCase)) { ok++; state = null; }
                        else { fail++; state = "HATALI"; }
                    }
                    done++;
                    string rel = e.Value;
                    int d = done, o = ok, f = fail, m = missing;
                    if (IsHandleCreated)
                        BeginInvoke(new Action(() =>
                        {
                            progress.Value = Math.Min(progress.Maximum, d);
                            summary.Text = $"{d} / {entries.Count}   •   Doğru: {o}   Hatalı: {f}   Eksik: {m}";
                            if (state != null)
                            {
                                var item = new ListViewItem(new[] { state, rel }) { ForeColor = state == "EKSİK" ? Theme.Accent : Theme.Bad };
                                list.Items.Add(item);
                            }
                        }));
                }
            }
            ctx.Log.Write($"MD5 kontrolü: doğru {ok}, hatalı {fail}, eksik {missing}{(cancel ? " (durduruldu)" : "")}");
            if (IsHandleCreated)
                BeginInvoke(new Action(() =>
                {
                    startBtn.Text = "Başlat";
                    copyBtn.Enabled = list.Items.Count > 0;
                    summary.ForeColor = fail + missing == 0 ? Theme.Ok : Theme.Bad;
                    summary.Text = (cancel ? "Durduruldu • " : fail + missing == 0 ? "Tüm dosyalar doğru • " : "Sorunlu dosyalar var • ") +
                                   $"Doğru: {ok}   Hatalı: {fail}   Eksik: {missing}";
                }));
        }

        void CopyProblems()
        {
            var sb = new StringBuilder();
            foreach (ListViewItem i in list.Items) sb.AppendLine(i.SubItems[0].Text + " | " + i.SubItems[1].Text);
            if (sb.Length > 0) Clipboard.SetText(sb.ToString());
        }
    }
}
