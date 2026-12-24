using System.Drawing.Drawing2D;
using System.Text.Json;

namespace Ezdrop;

internal static class Preferences
{
    static readonly string FileName = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ezdrop", "ui.json");
    public static string Appearance { get; private set; } = "system";
    public static bool Sound { get; private set; } = true;

    static Preferences()
    {
        try {
            using var stream = File.OpenRead(FileName);
            if (stream.Length > 4096) return;
            using var data = JsonDocument.Parse(stream);
            var root = data.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return;
            if (root.TryGetProperty("appearance", out var value) && value.ValueKind == JsonValueKind.String &&
                value.GetString() is string mode && Valid(mode)) Appearance = mode;
            if (root.TryGetProperty("sound", out value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                Sound = value.GetBoolean();
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
    }

    static bool Valid(string mode) => mode is "system" or "light" or "dark";

    internal static void Save(string appearance, bool sound)
    {
        if (!Valid(appearance)) throw new ArgumentException("请选择有效的外观。");
        if (appearance == Appearance && sound == Sound) return;
        Directory.CreateDirectory(Path.GetDirectoryName(FileName)!);
        var pending = FileName + "." + Guid.NewGuid().ToString("N");
        try {
            using (var stream = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                JsonSerializer.Serialize(stream, new { appearance, sound });
            File.Move(pending, FileName, overwrite: true);
            Appearance = appearance;
            Sound = sound;
        } finally {
            try { File.Delete(pending); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}

internal sealed class PreferencesDialog : DarkDialog
{
    public bool Advanced { get; private set; }
    public event Action? Changed;
    readonly ToolTip hints = new();
    readonly ContextMenuStrip modes = new() {
        Renderer = new ToolStripProfessionalRenderer(new DarkMenuColors()), ShowImageMargin = false, ShowCheckMargin = true
    };

    public PreferencesDialog(Session session, bool preview = false) : base(356, 254)
    {
        Text = "ezdrop 设置";
        BackColor = Theme.Back;
        var title = Caption("设置", Theme.Semibold(15.5f), Theme.Text, new Rectangle(18, 10, 200, 38), ContentAlignment.MiddleLeft);
        Theme.Drag(this, title);
        var close = new IconButton { Glyph = "\uE8BB", Ink = Theme.Text, Font = Theme.Icons(10.5f), Bounds = new Rectangle(307, 13, 32, 32), AccessibleName = "关闭设置", DialogResult = DialogResult.Cancel };
        Controls.AddRange([title, close]);
        Panel Divider(int y) => new() { Bounds = new Rectangle(20, y, 318, 1), BackColor = Theme.Border };
        void Row(int y, string glyph, string label, Button action)
        {
            var icon = Caption(glyph, Theme.Icons(16.5f), Theme.Text, new Rectangle(19, y + 14, 34, 34));
            var text = Caption(label, Theme.UI(13), Theme.Text, new Rectangle(62, y + 14, 104, 34), ContentAlignment.MiddleLeft);
            icon.Cursor = text.Cursor = Cursors.Hand;
            icon.Click += (_, _) => action.PerformClick();
            text.Click += (_, _) => action.PerformClick();
            Controls.AddRange([Divider(y), icon, text, action]);
        }
        var profile = new Choice(false) { Bounds = new Rectangle(166, 70, 172, 38) };
        void UpdateName()
        {
            profile.Text = preview ? "我的电脑" : session.Name;
            profile.AccessibleName = "名称与机型，" + profile.Text;
        }
        UpdateName();
        profile.Click += (_, _) => {
            if (preview) return;
            using var dialog = new ProfileDialog(session);
            if (dialog.ShowDialog(this) == DialogResult.OK) UpdateName();
        };
        Row(58, "\uE7F4", "设备名称", profile);

        string appearance = preview ? "system" : Preferences.Appearance;
        bool Commit(string next, bool enabled)
        {
            if (preview) return true;
            try {
                Preferences.Save(next, enabled);
                Changed?.Invoke();
                foreach (ToolStripMenuItem item in modes.Items) item.ForeColor = Theme.Text;
                return true;
            } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
                MessageBox.Show(this, "无法保存设置，请检查磁盘空间和文件夹权限。", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
        }
        var mode = new Choice(true) { Bounds = new Rectangle(215, 132, 123, 38), AccessibleRole = AccessibleRole.ButtonDropDown };
        modes.Font = Theme.UI(11);
        foreach (var (key, caption) in new[] { ("system", "跟随系统"), ("light", "浅色"), ("dark", "深色") }) {
            var item = new ToolStripMenuItem(caption) { Tag = key, ForeColor = Theme.Text };
            item.Click += (_, _) => { if (Commit(key, Preferences.Sound)) { appearance = key; UpdateAppearance(); } };
            modes.Items.Add(item);
        }
        void UpdateAppearance()
        {
            foreach (ToolStripMenuItem item in modes.Items) {
                item.Checked = (string)item.Tag! == appearance;
                if (item.Checked) mode.Text = item.Text;
            }
            mode.AccessibleName = "外观，" + mode.Text;
            mode.Invalidate();
        }
        UpdateAppearance();
        mode.Click += (_, _) => modes.Show(mode, new Point(0, mode.Height));
        Row(120, "\uE790", "外观", mode);
        var sound = new SoundToggle { Bounds = new Rectangle(286, 198, 52, 30), On = preview || Preferences.Sound };
        void UpdateSound()
        {
            sound.AccessibleName = sound.On ? "提示音，已开启" : "提示音，已关闭";
            sound.Invalidate();
        }
        UpdateSound();
        sound.Click += (_, _) => { if (Commit(appearance, !sound.On)) { sound.On = !sound.On; UpdateSound(); } };
        Row(182, "\uEA8F", "提示音", sound);

        var more = new IconButton { Glyph = "\uE712", Ink = Theme.Text, Font = Theme.Icons(13),
            Bounds = new Rectangle(267, 13, 32, 32), AccessibleName = "更多设置" };
        more.Click += (_, _) => { Advanced = true; DialogResult = DialogResult.OK; };
        hints.SetToolTip(more, "更多设置");
        Controls.Add(more);
        CancelButton = close;
        Done();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { hints.Dispose(); modes.Dispose(); }
        base.Dispose(disposing);
    }

    sealed class SoundToggle : Button
    {
        public bool On;
        public SoundToggle()
        {
            AccessibleRole = AccessibleRole.CheckButton;
            Cursor = Cursors.Hand;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float k = this.K(), h = Height - 2 * k, d = h - 5 * k;
            var bounds = new RectangleF(k, k, Width - 2 * k, h);
            using var path = Theme.Round(bounds, h / 2);
            var color = On ? Theme.Blue : Theme.Dark ? Theme.Secondary : Theme.Off;
            using var fill = new LinearGradientBrush(bounds, Theme.Shade(color, 24), color, 90f);
            g.FillPath(fill, path);
            float x = On ? Width - d - 3.5f * k : 3.5f * k;
            using var shadow = new SolidBrush(Color.FromArgb(40, Color.Black));
            g.FillEllipse(shadow, x, 4.5f * k, d, d);
            g.FillEllipse(Brushes.White, x, 3.5f * k, d, d);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, ClientRectangle);
        }
    }

    sealed class Choice : Button
    {
        readonly bool dropdown;
        public Choice(bool dropdown)
        {
            this.dropdown = dropdown;
            Font = Theme.UI(dropdown ? 12 : 12.5f);
            Cursor = Cursors.Hand;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            float k = this.K();
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            bool hover = ClientRectangle.Contains(PointToClient(MousePosition)) || Focused && ShowFocusCues;
            using var path = Theme.Round(new RectangleF(k, k, Width - 2 * k, Height - 2 * k), 9 * k);
            if (hover) {
                using var fill = new SolidBrush(Theme.Raised);
                g.FillPath(fill, path);
            }
            if (dropdown || hover) {
                using var border = new Pen(hover ? Theme.Accent : Theme.Dark ? Theme.Off : Theme.Shade(Theme.Border, -9), k);
                g.DrawPath(border, path);
            }
            var ink = dropdown ? Theme.Text : Theme.Secondary;
            int glyphWidth = (int)((dropdown ? 34 : 25) * k);
            using var icons = Theme.Icons(10);
            TextRenderer.DrawText(g, dropdown ? "\uE70D" : "\uE76C", icons, new Rectangle(Width - glyphWidth, 0, glyphWidth, Height), ink, Theme.Center);
            TextRenderer.DrawText(g, Text, Font, new Rectangle((int)(6 * k), 0, Width - glyphWidth - (int)(8 * k), Height), ink,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix |
                (dropdown ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Right));
        }
    }
}
