using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace LegendaTV
{
    static class TextFlags
    {
        public const TextFormatFlags Line = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
        public const TextFormatFlags Ellipsis = Line | TextFormatFlags.EndEllipsis;
        public const TextFormatFlags Wrap = TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak | TextFormatFlags.NoPadding;
        public const TextFormatFlags Centered = Ellipsis | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter;
    }

    // A rounded surface that groups controls; its corners show the window background.
    sealed class Card : Panel
    {
        readonly Theme theme;

        public Card(Theme theme)
        {
            this.theme = theme;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = theme.Surface;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(theme.Background);
            Shapes.Smooth(g);
            var bounds = new RectangleF(0, 0, Width, Height);
            Shapes.Fill(g, theme.Surface, bounds, Ui.S(10));
            Shapes.Stroke(g, theme.Border, 1, bounds, Ui.S(10));
        }
    }

    // The window title: logo, app name and a one-line description.
    sealed class Header : Control
    {
        readonly Theme theme;
        public Font SubtitleFont;
        public string Subtitle = "";

        public Header(Theme theme)
        {
            this.theme = theme;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
        }

        static int LogoSize
        {
            get { return Ui.S(44); }
        }

        public int MeasureHeight()
        {
            return Math.Max(LogoSize, Font.Height + SubtitleFont.Height);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(theme.Background);
            Shapes.Smooth(g);
            Logo.Draw(g, new RectangleF(0, (Height - LogoSize) / 2, LogoSize, LogoSize));

            int left = LogoSize + Ui.S(14), width = Math.Max(0, Width - left);
            int top = (Height - Font.Height - SubtitleFont.Height) / 2;
            TextRenderer.DrawText(g, Text, Font, new Rectangle(left, top, width, Font.Height), theme.Text, TextFlags.Ellipsis);
            TextRenderer.DrawText(g, Subtitle, SubtitleFont, new Rectangle(left, top + Font.Height, width, SubtitleFont.Height),
                theme.Muted, TextFlags.Ellipsis);
        }
    }

    // Where the folder is chosen: shows the current one, opens the dialog on click, Enter or Space,
    // and lights up while a folder is dragged over the window.
    sealed class DropZone : Control
    {
        const string FolderGlyph = "\uED25"; // OpenFolderHorizontal
        static readonly float[] Dashes = { 4, 3 };
        readonly Theme theme;
        string folder;
        bool hover;
        bool dragActive;

        public Font DetailFont;
        public Font IconFont;
        public event EventHandler Browse;

        public DropZone(Theme theme)
        {
            this.theme = theme;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true;
            Cursor = Cursors.Hand;
            AccessibleRole = AccessibleRole.PushButton;
            AccessibleName = "Escolher pasta";
        }

        public string Folder
        {
            get { return folder; }
            set
            {
                folder = value;
                AccessibleDescription = value;
                Invalidate();
            }
        }

        public bool DragActive
        {
            get { return dragActive; }
            set
            {
                if (dragActive == value) return;
                dragActive = value;
                Invalidate();
            }
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            hover = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hover = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button != MouseButtons.Left) return;
            Focus();
            RaiseBrowse();
        }

        // Enter would otherwise go to the form's default button.
        protected override bool IsInputKey(Keys keyData)
        {
            return keyData == Keys.Enter || base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode != Keys.Enter && e.KeyCode != Keys.Space) return;
            e.Handled = true;
            RaiseBrowse();
        }

        protected override void OnGotFocus(EventArgs e)
        {
            Invalidate();
            base.OnGotFocus(e);
        }

        protected override void OnLostFocus(EventArgs e)
        {
            Invalidate();
            base.OnLostFocus(e);
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            Invalidate();
            base.OnEnabledChanged(e);
        }

        void RaiseBrowse()
        {
            EventHandler handler = Browse;
            if (handler != null && Enabled) handler(this, EventArgs.Empty);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(theme.Background);
            Shapes.Smooth(g);

            bool active = Enabled && hover;
            bool focusRing = Focused && ShowFocusCues;
            var bounds = new RectangleF(0, 0, Width, Height);
            float radius = Ui.S(10);
            Shapes.Fill(g, dragActive ? theme.AccentSoft : active ? theme.SurfaceHover : theme.Surface, bounds, radius);
            if (focusRing) Shapes.Stroke(g, theme.AccentText, 2 * Ui.Scale, bounds, radius);
            else Shapes.Stroke(g, dragActive ? theme.AccentText : active ? theme.Muted : theme.BorderStrong, 1.5f * Ui.Scale, bounds, radius, Dashes);

            int diameter = Ui.S(44);
            var circle = new Rectangle(Ui.S(16), (Height - diameter) / 2, diameter, diameter);
            using (var brush = new SolidBrush(dragActive ? theme.Accent : theme.AccentSoft))
                g.FillEllipse(brush, circle);
            if (IconFont != null)
            {
                Color glyph = dragActive ? theme.OnAccent : Enabled ? theme.AccentText : theme.Muted;
                TextRenderer.DrawText(g, FolderGlyph, IconFont, circle, glyph, TextFlags.Centered);
            }

            string title, detail, hint = null;
            TextFormatFlags detailFlags = TextFlags.Ellipsis;
            if (dragActive)
            {
                title = "Solte a pasta aqui";
                detail = "Os vídeos dela e das subpastas serão processados.";
            }
            else if (folder == null)
            {
                title = "Escolha a pasta com os filmes e séries";
                detail = "Clique aqui ou arraste a pasta para esta janela. As subpastas também entram.";
            }
            else
            {
                title = DisplayName(folder);
                detail = folder;
                detailFlags = TextFlags.Line | TextFormatFlags.PathEllipsis;
                if (Enabled) hint = "Trocar";
            }

            int left = circle.Right + Ui.S(16), right = Width - Ui.S(20);
            if (hint != null)
            {
                Size size = TextRenderer.MeasureText(g, hint, Font, Size.Empty, TextFlags.Line);
                right -= size.Width;
                TextRenderer.DrawText(g, hint, Font, new Rectangle(right, (Height - size.Height) / 2, size.Width, size.Height),
                    theme.AccentText, TextFlags.Line);
                right -= Ui.S(16);
            }
            int width = Math.Max(0, right - left), gap = Ui.S(2);
            int top = (Height - Font.Height - gap - DetailFont.Height) / 2;
            TextRenderer.DrawText(g, title, Font, new Rectangle(left, top, width, Font.Height),
                Enabled ? theme.Text : theme.Muted, TextFlags.Ellipsis);
            TextRenderer.DrawText(g, detail, DetailFont, new Rectangle(left, top + Font.Height + gap, width, DetailFont.Height),
                theme.Muted, detailFlags);
        }

        // "Filmes" for G:\Filmes; the path itself for a drive root.
        static string DisplayName(string path)
        {
            string name = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            return name.Length > 0 ? name : path;
        }
    }

    // A CheckBox drawn as a switch with a title and a description. Clicks, keyboard and
    // accessibility (it is announced as a check box) all come from CheckBox.
    sealed class ToggleSwitch : CheckBox
    {
        readonly Theme theme;
        string description = "";
        bool hover;

        public Font DescriptionFont;

        public ToggleSwitch(Theme theme)
        {
            this.theme = theme;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            AutoSize = false;
            Cursor = Cursors.Hand;
        }

        public string Description
        {
            get { return description; }
            set
            {
                description = value ?? "";
                AccessibleDescription = description;
                Invalidate();
            }
        }

        // Inset by 2 px so the focus ring around it fits inside the control.
        static Rectangle Track
        {
            get { return new Rectangle(Ui.S(2), Ui.S(2), Ui.S(40), Ui.S(20)); }
        }

        static int TextLeft
        {
            get { return Track.Right + Ui.S(12); }
        }

        int TitleTop
        {
            get { return Math.Max(0, Track.Top + (Track.Height - Font.Height) / 2); }
        }

        // Narrowest width that shows the whole title; the description wraps.
        public int MinimumWidth
        {
            get { return TextLeft + TextRenderer.MeasureText(Text, Font, Size.Empty, TextFlags.Line).Width; }
        }

        public int MeasureHeight(int width)
        {
            int bottom = TitleTop + Font.Height;
            if (description.Length > 0)
            {
                var room = new Size(Math.Max(1, width - TextLeft), int.MaxValue);
                bottom += Ui.S(2) + TextRenderer.MeasureText(description, DescriptionFont, room, TextFlags.Wrap).Height;
            }
            return Math.Max(bottom, Track.Bottom + Ui.S(2));
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            hover = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hover = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnCheckedChanged(EventArgs e)
        {
            Invalidate();
            base.OnCheckedChanged(e);
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            Invalidate();
            base.OnEnabledChanged(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            Shapes.Smooth(g);

            Rectangle track = Track;
            float radius = track.Height / 2f;
            bool active = Enabled && hover;
            Color thumb;
            if (!Enabled)
            {
                if (Checked) Shapes.Fill(g, theme.BorderStrong, track, radius);
                else Shapes.Stroke(g, theme.BorderStrong, Ui.Scale, track, radius);
                thumb = Checked ? theme.Surface : theme.BorderStrong;
            }
            else if (Checked)
            {
                Shapes.Fill(g, active ? theme.AccentHover : theme.Accent, track, radius);
                thumb = theme.OnAccent;
            }
            else
            {
                if (active) Shapes.Fill(g, theme.SurfaceHover, track, radius);
                Shapes.Stroke(g, theme.Muted, Ui.Scale, track, radius);
                thumb = theme.Muted;
            }
            float size = Ui.S(active ? 14 : 12);
            float centerX = Checked ? track.Right - radius : track.Left + radius;
            float centerY = track.Top + radius;
            using (var brush = new SolidBrush(thumb))
                g.FillEllipse(brush, centerX - size / 2, centerY - size / 2, size, size);
            if (Focused && ShowFocusCues)
                Shapes.Stroke(g, theme.AccentText, 1.5f * Ui.Scale, RectangleF.Inflate(track, Ui.S(2), Ui.S(2)), radius + Ui.S(2));

            int left = TextLeft, width = Math.Max(0, Width - left), top = TitleTop;
            TextRenderer.DrawText(g, Text, Font, new Rectangle(left, top, width, Font.Height), Enabled ? theme.Text : theme.Muted, TextFlags.Ellipsis);
            if (description.Length > 0)
            {
                int descriptionTop = top + Font.Height + Ui.S(2);
                TextRenderer.DrawText(g, description, DescriptionFont, new Rectangle(left, descriptionTop, width, Height - descriptionTop),
                    theme.Muted, TextFlags.Wrap);
            }
        }
    }

    // A rounded button: primary (filled with the accent) or secondary (outlined).
    sealed class FlatButton : Button
    {
        readonly Theme theme;
        readonly bool primary;
        bool hover;
        bool pressed;

        public FlatButton(Theme theme, bool primary)
        {
            this.theme = theme;
            this.primary = primary;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            UseMnemonic = false;
        }

        public int PreferredWidth
        {
            get { return Math.Max(Ui.S(120), TextRenderer.MeasureText(Text, Font).Width + Ui.S(40)); }
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            hover = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hover = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                pressed = true;
                Invalidate();
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            pressed = false;
            Invalidate();
            base.OnMouseUp(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            Shapes.Smooth(g);

            // The face is inset so the focus ring can go around it.
            float ring = Ui.S(2), radius = Ui.S(6);
            var face = new RectangleF(ring, ring, Width - 2 * ring, Height - 2 * ring);
            bool active = Enabled && hover;
            bool down = active && pressed;
            Color text;
            if (primary)
            {
                Shapes.Fill(g, !Enabled ? theme.Track : down ? theme.AccentPressed : active ? theme.AccentHover : theme.Accent, face, radius);
                text = Enabled ? theme.OnAccent : theme.Muted;
            }
            else
            {
                Shapes.Fill(g, down ? theme.Track : active ? theme.SurfaceHover : theme.Surface, face, radius);
                Shapes.Stroke(g, theme.BorderStrong, Ui.Scale, face, radius);
                text = Enabled ? theme.Text : theme.Muted;
            }
            if (Focused && ShowFocusCues)
                Shapes.Stroke(g, theme.AccentText, 1.5f * Ui.Scale, new RectangleF(0, 0, Width, Height), radius + ring);
            TextRenderer.DrawText(g, Text, Font, Rectangle.Round(face), text, TextFlags.Centered);
        }
    }

    // A thin rounded progress bar from 0 to Maximum.
    sealed class SlimProgress : Control
    {
        public const int Maximum = 1000;
        readonly Theme theme;
        int current;

        public SlimProgress(Theme theme)
        {
            this.theme = theme;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            AccessibleRole = AccessibleRole.ProgressBar;
            AccessibleName = "Progresso";
        }

        public int Value
        {
            get { return current; }
            set
            {
                int clamped = Math.Max(0, Math.Min(Maximum, value));
                if (clamped == current) return;
                current = clamped;
                Invalidate();
            }
        }

        protected override AccessibleObject CreateAccessibilityInstance()
        {
            return new ProgressAccessible(this);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            Shapes.Smooth(g);
            float radius = Height / 2f;
            Shapes.Fill(g, theme.Track, new RectangleF(0, 0, Width, Height), radius);
            if (current > 0)
            {
                float width = Math.Max(Height, Width * (float)current / Maximum);
                Shapes.Fill(g, theme.AccentText, new RectangleF(0, 0, width, Height), radius);
            }
        }

        sealed class ProgressAccessible : ControlAccessibleObject
        {
            readonly SlimProgress owner;

            public ProgressAccessible(SlimProgress owner) : base(owner)
            {
                this.owner = owner;
            }

            public override string Value
            {
                get { return owner.current / 10 + "%"; }
            }
        }
    }

    // The totals of a run as four tiles.
    sealed class StatsStrip : Control
    {
        static readonly string[] Labels = { "prontos agora", "já estavam prontos", "sem legenda", "com problema" };
        readonly Theme theme;
        int[] values = new int[Labels.Length];
        Color[] colors;

        public Font ValueFont;

        public StatsStrip(Theme theme)
        {
            this.theme = theme;
            colors = Labels.Select(l => theme.Text).ToArray();
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            AccessibleRole = AccessibleRole.StaticText;
        }

        public void SetSummary(Summary summary)
        {
            values = new[] { summary.Done, summary.AlreadyReady, summary.Missing, summary.Failed };
            colors = new[]
            {
                summary.Done > 0 ? theme.Success : theme.Text,
                theme.Text,
                summary.Missing > 0 ? theme.Warning : theme.Text,
                summary.Failed > 0 ? theme.Danger : theme.Text,
            };
            AccessibleName = string.Join(", ", Labels.Select((label, i) => values[i] + " " + label));
            Invalidate();
        }

        public int MeasureHeight()
        {
            return 2 * Ui.S(10) + ValueFont.Height + Font.Height;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            Shapes.Smooth(g);
            int gap = Ui.S(8), padding = Ui.S(12), top = Ui.S(10);
            float tile = (Width - gap * (Labels.Length - 1)) / (float)Labels.Length;
            for (int i = 0; i < Labels.Length; i++)
            {
                var bounds = new RectangleF(i * (tile + gap), 0, tile, Height);
                Shapes.Fill(g, theme.Background, bounds, Ui.S(8));
                int left = (int)bounds.X + padding, width = Math.Max(0, (int)tile - 2 * padding);
                TextRenderer.DrawText(g, values[i].ToString(), ValueFont, new Rectangle(left, top, width, ValueFont.Height), colors[i], TextFlags.Ellipsis);
                TextRenderer.DrawText(g, Labels[i], Font, new Rectangle(left, top + ValueFont.Height, width, Font.Height), theme.Muted, TextFlags.Ellipsis);
            }
        }
    }
}
