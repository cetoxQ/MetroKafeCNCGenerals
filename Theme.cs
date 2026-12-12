using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace MetroKafe.GeneralsLauncher
{
    /// <summary>background.png ile uyumlu koyu metal / turuncu tema.</summary>
    static class Theme
    {
        public static readonly Color Back = Color.FromArgb(16, 19, 24);
        public static readonly Color Panel = Color.FromArgb(24, 28, 35);
        public static readonly Color PanelLight = Color.FromArgb(34, 39, 48);
        public static readonly Color Border = Color.FromArgb(58, 64, 76);
        public static readonly Color Text = Color.FromArgb(226, 230, 236);
        public static readonly Color TextDim = Color.FromArgb(140, 148, 160);
        public static readonly Color Accent = Color.FromArgb(244, 156, 42);
        public static readonly Color AccentDark = Color.FromArgb(150, 88, 18);
        public static readonly Color Ok = Color.FromArgb(110, 210, 80);
        public static readonly Color Bad = Color.FromArgb(240, 80, 60);

        public static Font Ui(float size, FontStyle style = FontStyle.Regular) => new Font("Segoe UI", size, style);
        public static Font Head(float size) => new Font("Bahnschrift SemiBold", size);

        public static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = Math.Max(1, radius * 2);
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static Label Label(string text, float size = 9.5f, Color? color = null, FontStyle style = FontStyle.Regular) =>
            new Label { Text = text, AutoSize = true, UseMnemonic = false, ForeColor = color ?? Text, BackColor = Color.Transparent, Font = Ui(size, style) };

        public static ComboBox Combo(int width)
        {
            var cb = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                FlatStyle = FlatStyle.Flat,
                DrawMode = DrawMode.OwnerDrawFixed,
                BackColor = PanelLight,
                ForeColor = Text,
                Font = Ui(10f),
                Width = width
            };
            cb.ItemHeight = (int)(cb.Font.Height * 1.5f);
            // Kapalı kutu ve liste koyu renkte çizilsin
            cb.DrawItem += (s, e) =>
            {
                bool selected = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
                using (var b = new SolidBrush(selected ? AccentDark : PanelLight)) e.Graphics.FillRectangle(b, e.Bounds);
                if (e.Index >= 0)
                    TextRenderer.DrawText(e.Graphics, cb.Items[e.Index].ToString(), cb.Font,
                        Rectangle.Inflate(e.Bounds, -6, 0), selected ? Color.White : Text,
                        TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            };
            return cb;
        }

        public static TextBox TextBox(int width)
        {
            return new TextBox
            {
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = PanelLight,
                ForeColor = Text,
                Font = Ui(10f),
                Width = width
            };
        }

        public static Button Button(string text, bool primary = false)
        {
            var b = new Button
            {
                Text = text,
                FlatStyle = FlatStyle.Flat,
                BackColor = primary ? Accent : PanelLight,
                ForeColor = primary ? Color.FromArgb(20, 14, 6) : Text,
                Font = Ui(9.75f, primary ? FontStyle.Bold : FontStyle.Regular),
                Cursor = Cursors.Hand,
                Height = 34,
                Width = 130,
                UseVisualStyleBackColor = false
            };
            b.FlatAppearance.BorderColor = primary ? Accent : Border;
            b.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(255, 180, 70) : Color.FromArgb(48, 54, 66);
            b.FlatAppearance.MouseDownBackColor = primary ? AccentDark : Color.FromArgb(28, 32, 40);
            if (primary)
                b.EnabledChanged += (s, e) =>
                {
                    b.BackColor = b.Enabled ? Accent : PanelLight;
                    b.FlatAppearance.BorderColor = b.Enabled ? Accent : Border;
                };
            return b;
        }
    }

    /// <summary>Turuncu dolgulu kaydırıcı (TrackBar yerine).</summary>
    class DarkSlider : Control
    {
        int value;
        bool dragging;

        public int Minimum { get; set; }
        public int Maximum { get; set; } = 100;
        public string Suffix { get; set; } = "";
        public event EventHandler ValueChanged;

        [DefaultValue(0)]
        public int Value
        {
            get => value;
            set
            {
                int v = Math.Max(Minimum, Math.Min(Maximum, value));
                if (v == this.value) return;
                this.value = v;
                Invalidate();
                ValueChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        public DarkSlider()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Height = 28;
            Width = 300;
            Cursor = Cursors.Hand;
            Font = Theme.Ui(9.5f, FontStyle.Bold);
            TabStop = true;
        }

        float ValueAreaWidth => Font.Height * 2.6f;
        RectangleF Track => new RectangleF(8, Height / 2f - 3, Width - ValueAreaWidth - 16, 6);

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var t = Track;
            float frac = Maximum == Minimum ? 0 : (value - Minimum) / (float)(Maximum - Minimum);
            using (var p = Theme.RoundRect(t, 3)) using (var b = new SolidBrush(Theme.PanelLight)) g.FillPath(b, p);
            var fill = new RectangleF(t.X, t.Y, Math.Max(6, t.Width * frac), t.Height);
            using (var p = Theme.RoundRect(fill, 3))
            using (var b = new LinearGradientBrush(t, Theme.AccentDark, Theme.Accent, 0f)) g.FillPath(b, p);

            float cx = t.X + t.Width * frac, r = Height * 0.32f;
            using (var b = new SolidBrush(Focused || dragging ? Color.White : Theme.Text)) g.FillEllipse(b, cx - r, Height / 2f - r, r * 2, r * 2);
            using (var pen = new Pen(Theme.Accent, 2)) g.DrawEllipse(pen, cx - r, Height / 2f - r, r * 2, r * 2);

            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            using (var sf = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
            using (var b = new SolidBrush(Theme.Accent))
                g.DrawString(value + Suffix, Font, b, new RectangleF(Width - ValueAreaWidth, 0, ValueAreaWidth, Height), sf);
        }

        void SetFromMouse(int x)
        {
            var t = Track;
            float frac = Math.Max(0, Math.Min(1, (x - t.X) / t.Width));
            Value = (int)Math.Round(Minimum + frac * (Maximum - Minimum));
        }

        protected override void OnMouseDown(MouseEventArgs e) { Focus(); dragging = true; SetFromMouse(e.X); base.OnMouseDown(e); }
        protected override void OnMouseMove(MouseEventArgs e) { if (dragging) SetFromMouse(e.X); base.OnMouseMove(e); }
        protected override void OnMouseUp(MouseEventArgs e) { dragging = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override bool IsInputKey(Keys k) => k == Keys.Left || k == Keys.Right || base.IsInputKey(k);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Left) Value--;
            else if (e.KeyCode == Keys.Right) Value++;
            base.OnKeyDown(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            Value += Math.Sign(e.Delta) * Math.Max(1, (Maximum - Minimum) / 20);
            base.OnMouseWheel(e);
        }
    }

    /// <summary>Açık/kapalı anahtar + etiket (CheckBox yerine).</summary>
    class ToggleSwitch : Control
    {
        bool isChecked;
        bool hover;
        public event EventHandler CheckedChanged;

        [DefaultValue(false)]
        public bool Checked
        {
            get => isChecked;
            set { if (isChecked == value) return; isChecked = value; Invalidate(); CheckedChanged?.Invoke(this, EventArgs.Empty); }
        }

        public ToggleSwitch(string text)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            Text = text;
            BackColor = Color.Transparent;
            ForeColor = Theme.Text;
            Font = Theme.Ui(9.75f);
            Height = 30;
            Width = 330;
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float h = Math.Min(Height - 8, Font.Height * 1.05f), w = h * 1.9f, y = (Height - h) / 2f;
            var track = new RectangleF(1, y, w, h);
            using (var p = Theme.RoundRect(track, h / 2))
            {
                using (var b = new SolidBrush(isChecked ? Theme.Accent : Theme.PanelLight)) g.FillPath(b, p);
                using (var pen = new Pen(isChecked ? Theme.Accent : (hover || Focused ? Theme.TextDim : Theme.Border), 1.2f)) g.DrawPath(pen, p);
            }
            float k = h - 6;
            float kx = isChecked ? track.Right - k - 3 : track.X + 3;
            using (var b = new SolidBrush(isChecked ? Color.FromArgb(25, 18, 8) : Theme.TextDim)) g.FillEllipse(b, kx, y + 3, k, k);

            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            var textRect = new RectangleF(w + 10, 0, Width - w - 10, Height);
            using (var sf = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            using (var b = new SolidBrush(Enabled ? ForeColor : Theme.TextDim))
                g.DrawString(Text, Font, b, textRect, sf);
        }

        protected override void OnClick(EventArgs e) { Focus(); Checked = !Checked; base.OnClick(e); }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space) Checked = !Checked;
            base.OnKeyDown(e);
        }
    }
}
