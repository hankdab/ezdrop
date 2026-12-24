using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Media;

namespace Ezdrop;

enum Cue { Request, Success, Failure }

// The request keeps its existing tone. The result sounds are bundled PCM clips.
static class Chime
{
    static readonly byte[] Wave = Build();
    static SoundPlayer? player;
    static Stream? playing;
    internal static Stream Open(Cue cue) => cue switch {
        Cue.Request => new MemoryStream(Wave, writable: false),
        Cue.Success or Cue.Failure => typeof(Chime).Assembly.GetManifestResourceStream("ezdrop." + cue)
            ?? throw new IOException("提示音资源不可用。"),
        _ => throw new ArgumentOutOfRangeException(nameof(cue))
    };

    internal static bool Play(Cue cue)
    {
        if (!Preferences.Sound) return false;
        try {
            Stop();
            playing = Open(cue);
            player = new SoundPlayer(playing);
            player.Load();
            player.Play();
            return true;
        } catch (Exception e) when (e is InvalidOperationException or IOException or TimeoutException or
            System.ComponentModel.Win32Exception or System.Runtime.InteropServices.ExternalException) {
            Stop();
            return false;
        }
    }

    internal static void Stop()
    {
        try { player?.Stop(); }
        catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.ExternalException) { }
        player?.Dispose(); player = null;
        playing?.Dispose(); playing = null;
    }
    static byte[] Build()
    {
        const int rate = 44100; int count = (int)(rate * 0.8);
        (double Freq, double Start)[] notes = [(1318.5, 0), (1760.0, 0.11)];
        using var stream = new MemoryStream(); using var w = new BinaryWriter(stream);
        w.Write("RIFF"u8); w.Write(36 + count * 2); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(count * 2);
        for (int i = 0; i < count; i++)
        {
            double t = (double)i / rate, v = 0;
            foreach (var (freq, start) in notes)
            {
                double u = t - start; if (u < 0) continue;
                double env = Math.Min(1, u / 0.005) * Math.Exp(-u * 6.5);
                v += env * (Math.Sin(2 * Math.PI * freq * u) + 0.22 * Math.Sin(4 * Math.PI * freq * u));
            }
            w.Write((short)(Math.Clamp(v * 0.28, -1, 1) * short.MaxValue));
        }
        w.Flush(); return stream.ToArray();
    }
}

class DarkDialog : Form
{
    public DarkDialog(int width, int height)
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F); AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.None; ClientSize = new Size(width, height); StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Surface; ForeColor = Theme.Text; Font = Theme.UI(10); ShowInTaskbar = false; KeyPreview = true; DoubleBuffered = true;
        Theme.Drag(this, this);
    }
    protected void Done() => ResumeLayout();
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.Chrome(this); }
    protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); } base.OnKeyDown(e); }
    protected static Label Caption(string text, Font font, Color color, Rectangle bounds, ContentAlignment align = ContentAlignment.MiddleCenter) =>
        new() { Text = text, Font = font, ForeColor = color, Bounds = bounds, TextAlign = align, AutoEllipsis = true, UseMnemonic = false };
    protected static Pill MakeButton(string text, bool primary, Rectangle bounds) =>
        new() { Text = text, Bounds = bounds, Fill = primary ? Theme.Blue : Theme.Raised, Ink = primary ? Color.White : Theme.Text };
}

sealed class ProfileDialog : DarkDialog
{
    public ProfileDialog(Session session) : base(380, 392)
    {
        Text = "名称与机型";
        string model = session.Model;
        var name = new TextBox { Text = session.Name, MaxLength = 40, BorderStyle = BorderStyle.None, BackColor = Theme.Well, ForeColor = Theme.Text, Font = Theme.UI(11), Bounds = new Rectangle(14, 11, 304, 26), AccessibleName = "隔空投送名称" };
        var field = new Surface { Bounds = new Rectangle(24, 96, 332, 46), BackColor = Theme.Well, Radius = 12, Cursor = Cursors.IBeam };
        field.Controls.Add(name); field.Click += (_, _) => name.Focus();
        var choices = Session.Models.Select((m, i) => new Pill { Text = m.Label, Tag = m.Model, Radius = 12, Font = Theme.UI(10), Bounds = new Rectangle(24 + i % 2 * 172, 184 + i / 2 * 52, 160, 44) }).ToArray();
        void Pick(string value)
        {
            model = value;
            foreach (var c in choices) {
                bool on = (string)c.Tag! == value;
                c.Fill = on ? Theme.Blue : Theme.Raised; c.Ink = on ? Color.White : Theme.Text;
                c.AccessibleName = on ? c.Text + "，已选中" : c.Text;
                c.Invalidate();
            }
        }
        foreach (var c in choices) c.Click += (_, _) => Pick((string)c.Tag!);
        Pick(model);
        var error = Caption("", Theme.UI(9), Theme.Red, new Rectangle(24, 142, 332, 20), ContentAlignment.MiddleLeft);
        var cancel = MakeButton("取消", false, new Rectangle(24, 324, 160, 44));
        var save = MakeButton("保存", true, new Rectangle(196, 324, 160, 44));
        cancel.Click += (_, _) => Close();
        save.Click += (_, _) =>
        {
            try { session.SaveProfile(name.Text, model); DialogResult = DialogResult.OK; Close(); }
            catch (ArgumentException ex) { error.Text = ex.Message; }
        };
        Controls.AddRange([
            Caption("名称与机型", Theme.Semibold(14), Theme.Text, new Rectangle(24, 20, 332, 32), ContentAlignment.MiddleLeft),
            Caption("手机在隔空投送中看到的电脑名称", Theme.UI(9.5f), Theme.Secondary, new Rectangle(24, 52, 332, 22), ContentAlignment.MiddleLeft),
            field, error,
            Caption("向附近设备报告的机型", Theme.UI(9.5f), Theme.Secondary, new Rectangle(24, 160, 332, 22), ContentAlignment.MiddleLeft),
            .. choices,
            Caption("头像由 iOS 决定。" + (session.Running ? "重新开启隔空投送后应用设置。" : ""), Theme.UI(9), Theme.Secondary, new Rectangle(24, 290, 332, 22), ContentAlignment.MiddleLeft),
            cancel, save]);
        AcceptButton = save; CancelButton = cancel;
        Done();
    }
}

sealed class ActivityWindow : DarkDialog
{
    public ActivityWindow(TextBox activity) : base(520, 440)
    {
        StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false;
        var close = new IconButton { Glyph = "", Font = Theme.Icons(10), Bounds = new Rectangle(474, 14, 34, 34), AccessibleName = "关闭" };
        close.Click += (_, _) => Hide();
        var box = new Surface { Bounds = new Rectangle(16, 60, 488, 364), BackColor = Theme.Well, Radius = 12 };
        activity.Bounds = new Rectangle(14, 12, 464, 340); activity.BackColor = Theme.Well;
        box.Controls.Add(activity);
        Controls.AddRange([Caption("运行记录", Theme.Semibold(14), Theme.Text, new Rectangle(24, 14, 300, 34), ContentAlignment.MiddleLeft), close, box]);
        Done();
    }
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); }
        base.OnFormClosing(e);
    }
    protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Escape) Hide(); else base.OnKeyDown(e); }
}

// A received file. Clicking reveals it in Explorer rather than opening it: this app runs
// elevated, and opening an untrusted file from here would run its handler as administrator.
sealed class RecentRow : Surface
{
    Image? thumb;
    internal static FileInfo[] Latest(string root)
    {
        var latest = new PriorityQueue<FileInfo, DateTime>();
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        try {
            foreach (var directory in new DirectoryInfo(root).EnumerateDirectories("*", options)) {
                if (directory.Name.StartsWith(".incoming-")) continue;
                try {
                    foreach (var file in directory.EnumerateFiles("*", options)) {
                        latest.Enqueue(file, file.LastWriteTimeUtc);
                        if (latest.Count > 3) latest.Dequeue();
                    }
                } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return latest.UnorderedItems.OrderByDescending(item => item.Priority).Select(item => item.Element).ToArray();
    }

    public async void LoadThumbnail(FileInfo file)
    {
        if (file.Extension.ToLowerInvariant() is not (".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp")) return;
        try {
            var image = await Task.Run(() => {
                using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                if (stream.Length > 12L << 20) return null;
                using var source = Image.FromStream(stream);
                if ((long)source.Width * source.Height > 24000000) return null;
                return new Bitmap(source, Fit(source.Size, 80));
            });
            if (IsDisposed || Disposing) { image?.Dispose(); return; }
            thumb = image; Invalidate();
        } catch (Exception e) when (e is ArgumentException or IOException or OutOfMemoryException or UnauthorizedAccessException
            or System.Runtime.InteropServices.ExternalException or InvalidOperationException or NotSupportedException) { }
    }
    public RecentRow(FileInfo file)
    {
        Size = new Size(404, 60); Cursor = Cursors.Hand; AccessibleName = "在文件夹中查看 " + file.Name; AccessibleRole = AccessibleRole.PushButton;
        string size = file.Length < 1 << 20 ? $"{file.Length / 1024.0:0.#} KB" : $"{file.Length / 1048576.0:0.#} MB";
        var name = new Label { Text = file.Name, Font = Theme.Semibold(10), ForeColor = Theme.Text, AutoEllipsis = true, Bounds = new Rectangle(64, 10, 280, 22) };
        var sub = new Label { Text = size + " · " + file.LastWriteTime.ToString("M月d日 HH:mm"), Font = Theme.UI(8.5f), ForeColor = Theme.Secondary, Bounds = new Rectangle(64, 31, 280, 20) };
        var reveal = new IconButton { Glyph = "", Bounds = new Rectangle(356, 13, 34, 34), AccessibleName = "在文件夹中查看" };
        Controls.AddRange([name, sub, reveal]);
        void Reveal(object? s, EventArgs e) => Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { "/select,", file.FullName } });
        foreach (var c in new Control[] { this, name, sub, reveal }) c.Click += Reveal;
    }
    static Size Fit(Size s, int max) => s.Width >= s.Height ? new Size(max, Math.Max(1, s.Height * max / s.Width)) : new Size(Math.Max(1, s.Width * max / s.Height), max);
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; float k = this.K(); g.SmoothingMode = SmoothingMode.AntiAlias;
        var box = new RectangleF(10 * k, 10 * k, 40 * k, 40 * k);
        using var path = Theme.Round(box, 9 * k);
        using (var brush = new SolidBrush(Theme.Raised)) g.FillPath(brush, path);
        if (thumb != null)
        {
            g.SetClip(path); g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            float scale = Math.Max(box.Width / thumb.Width, box.Height / thumb.Height);
            float w = thumb.Width * scale, h = thumb.Height * scale;
            g.DrawImage(thumb, box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h); g.ResetClip();
        }
        else { using var icons = Theme.Icons(14); TextRenderer.DrawText(g, "", icons, Rectangle.Round(box), Theme.Secondary, Theme.Center); }
    }
    protected override void Dispose(bool disposing) { if (disposing) thumb?.Dispose(); base.Dispose(disposing); }
}
