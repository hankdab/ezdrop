using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text;

namespace Ezdrop;

static class Theme
{
    public static bool Dark { get; private set; }
    static Color Tone(int light, int dark) => Color.FromArgb(unchecked((int)0xff000000) | (Dark ? dark : light));
    public static Color Back => Tone(0xf6f8fd, 0x0f1c36);
    public static Color Surface => Tone(0xffffff, 0x182743);
    public static Color Raised => Tone(0xe0eafa, 0x223453);
    public static Color Well => Tone(0xe6f2ff, 0x192e50);
    public static Color Border => Tone(0xd9e4f4, 0x304463);
    public static Color Text => Tone(0x09142a, 0xf6f8ff);
    public static Color Secondary => Tone(0x506382, 0xb2c4e2);
    public static Color Off => Tone(0x788ba5, 0x8598b6);
    public static Color Blue => Tone(0x135dff, 0x145df7);
    public static Color Accent => Tone(0x1455d7, 0x68cfff);
    public static Color Green => Tone(0x079446, 0x17cf58);
    public static Color SuccessText => Tone(0x08703b, 0x59de91);
    public static Color Orange => Tone(0xad630a, 0xffc573);
    public static Color Red => Tone(0xc23645, 0xff8795);
    static Color[] Palette() => [Back, Surface, Raised, Well, Border, Text, Secondary, Off, Blue, Accent, Green, SuccessText, Orange, Red];
    [DllImport("user32.dll", ExactSpelling = true)]
    static extern bool SystemParametersInfoW(uint action, uint param, out int enabled, uint flags);
    internal static bool AnimationsEnabled =>
        SystemParametersInfoW(0x1042 /* SPI_GETCLIENTAREAANIMATION */, 0, out int enabled, 0) && enabled != 0;

    public static void Initialize(bool forceDark, bool forceLight = false)
    {
        bool dark = forceDark || Preferences.Appearance == "dark";
        if (!forceDark && Preferences.Appearance == "system") {
            try { dark = Microsoft.Win32.Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1) is 0; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        }
        if (forceLight) dark = false;
        if (Dark == dark) return;
        var previous = Palette();
        Dark = dark;
        var next = Palette();
        Color Replace(Color color)
        {
            int index = Array.IndexOf(previous, color);
            return index >= 0 ? next[index] : color;
        }
        void PaintTree(Control c)
        {
            // Do not assign an inherited BackColor to a child unless needed.
            if (Replace(c.BackColor) != c.BackColor) c.BackColor = Replace(c.BackColor);
            if (Replace(c.ForeColor) != c.ForeColor) c.ForeColor = Replace(c.ForeColor);
            if (c is Pill p) { p.Fill = Replace(p.Fill); p.Ink = Replace(p.Ink); }
            if (c is IconButton b) b.Ink = Replace(b.Ink);
            if (c is Surface s) s.Border = Replace(s.Border);
            if (c is Dot d) d.Color = Replace(d.Color);
            if (c is Form f && f.IsHandleCreated) Chrome(f);
            foreach (Control child in c.Controls) PaintTree(child);
            c.Invalidate();
        }
        foreach (var form in Application.OpenForms.Cast<Form>().ToArray()) PaintTree(form);
    }

    static readonly string IconFamily = FontFamily.Families.Any(f => f.Name == "Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";
    public static Font UI(float size) => new("Microsoft YaHei UI", size);
    public static Font Semibold(float size) => new("Microsoft YaHei UI", size, FontStyle.Bold);
    public static Font Icons(float size) => new(IconFamily, size);
    public static float K(this Control c) => c.DeviceDpi / 96f;
    public static Color Shade(Color c, int d) => Color.FromArgb(c.A, Math.Clamp(c.R + d, 0, 255), Math.Clamp(c.G + d, 0, 255), Math.Clamp(c.B + d, 0, 255));
    public static GraphicsPath Round(RectangleF r, float radius)
    {
        var path = new GraphicsPath(); float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0) { path.AddRectangle(r); return path; }
        path.AddArc(r.X, r.Y, d, d, 180, 90); path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure(); return path;
    }
    public const TextFormatFlags Center = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;

    // Windows 11 rounded corners and a hairline border for borderless windows.
    public static void Chrome(Form form)
    {
        int round = 2, border = Border.R | Border.G << 8 | Border.B << 16;
        int dark = Dark ? 1 : 0;
        DwmSetWindowAttribute(form.Handle, 20, ref dark, 4);
        DwmSetWindowAttribute(form.Handle, 33, ref round, 4);
        DwmSetWindowAttribute(form.Handle, 34, ref border, 4);
    }
    public static void Drag(Form form, Control c) => c.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) { ReleaseCapture(); SendMessage(form.Handle, 0xA1, 2, 0); } };
    public static void DarkScroll(Control c) => c.HandleCreated += (_, _) => SetWindowTheme(c.Handle, Dark ? "DarkMode_Explorer" : "Explorer", null);
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd, int message, int wParam, int lParam);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr hwnd, string app, string? id);
}

sealed class Bar : Control
{
    public double Value;
    public Bar() => SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.Clear(Parent?.BackColor ?? Theme.Back); g.SmoothingMode = SmoothingMode.AntiAlias;
        float h = Height - 1, w = (float)Math.Clamp(Value, 0, 1) * (Width - 1);
        using (var path = Theme.Round(new RectangleF(0, 0, Width - 1, h), h / 2)) using (var brush = new SolidBrush(Theme.Raised)) g.FillPath(brush, path);
        if (w < 1) return;
        using (var path = Theme.Round(new RectangleF(0, 0, Math.Max(w, h), h), h / 2)) using (var brush = new SolidBrush(Theme.Blue)) g.FillPath(brush, path);
    }
}

// iOS-style switch; the owner sets On from real state, a click only requests a change.
sealed class Switch : Button
{
    public bool On;
    public Switch()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0; Cursor = Cursors.Hand; AccessibleRole = AccessibleRole.CheckButton;
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.Clear(Parent?.BackColor ?? Theme.Back); g.SmoothingMode = SmoothingMode.AntiAlias;
        float h = Height - 1, pad = h * 0.08f, knob = h - 2 * pad;
        var track = On ? Theme.Green : Color.FromArgb(70, 76, 92);
        if (!Enabled) track = Color.FromArgb(120, track);
        using (var path = Theme.Round(new RectangleF(0, 0, Width - 1, h), h / 2)) using (var brush = new SolidBrush(track)) g.FillPath(brush, path);
        using var thumb = new SolidBrush(!Enabled ? Color.FromArgb(200, 200, 205) : Theme.Dark && On ? Theme.Back : Color.White);
        g.FillEllipse(thumb, On ? Width - 1 - pad - knob : pad, pad, knob, knob);
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, ClientRectangle);
    }
}

// Rounded panel; children inherit its fill as their BackColor.
class Surface : Panel
{
    public float Radius = 14;
    public Color Border = Color.Empty;
    public bool Dashed;
    public Surface() { DoubleBuffered = true; ResizeRedraw = true; BackColor = Theme.Surface; }
    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var g = e.Graphics; float k = this.K();
        g.Clear(Parent?.BackColor ?? Theme.Back); g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = Theme.Round(new RectangleF(k / 2, k / 2, Width - 1 - k, Height - 1 - k), Radius * k);
        using (var brush = new SolidBrush(BackColor)) g.FillPath(brush, path);
        if (Border.IsEmpty) return;
        using var pen = new Pen(Border, k);
        if (Dashed) pen.DashPattern = [4f, 3f];
        g.DrawPath(pen, path);
    }
}

class Pill : Button
{
    public Color Fill = Theme.Blue, Ink = Color.White;
    public string Glyph = "";
    public float Radius = 12;
    public bool IsTab, Selected, Outlined;
    bool hover;
    public Pill()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0; Cursor = Cursors.Hand; Font = Theme.Semibold(10.5f);
    }
    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; float k = this.K();
        g.Clear(Parent?.BackColor ?? Theme.Back); g.SmoothingMode = SmoothingMode.AntiAlias;
        if (IsTab) {
            if (Parent != null) {
                g.Clear(Theme.Back);
                using var track = Theme.Round(new RectangleF(-Left, -Top, Parent.Width-1, Parent.Height-1), 15*k);
                using var trackColor = new SolidBrush(Theme.Raised);
                g.FillPath(trackColor,track);
            }
            if (Selected || hover) {
                using var shape = Theme.Round(new RectangleF(0, 0, Width - 1, Height - 1), Radius * k);
                var fillColor = Selected ? Theme.Blue : Theme.Border;
                using var colour = new LinearGradientBrush(ClientRectangle,Theme.Shade(fillColor,8),Theme.Shade(fillColor,-4),87f);
                g.FillPath(colour, shape);
            }
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, Selected ? Color.White : Theme.Text, Theme.Center);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -5, -5));
            return;
        }
        var fill = !Enabled ? Theme.Raised : hover ? Theme.Shade(Fill, -10) : Fill;
        using (var path = Theme.Round(new RectangleF(0, 0, Width - 1, Height - 1), Radius * k)) using (var brush = new SolidBrush(fill)) g.FillPath(brush, path);
        if (Outlined) {
            using var outline = Theme.Round(new RectangleF(k, k, Width - 2*k, Height - 2*k),Radius*k);
            using var edge = new Pen(Color.FromArgb(146, Theme.Text), 1.5f*k);
            g.DrawPath(edge, outline);
        }
        var ink = Enabled ? Ink : Theme.Off;
        if (Glyph.Length == 0) TextRenderer.DrawText(g, Text, Font, ClientRectangle, ink, Theme.Center);
        else
        {
            using var icons = Theme.Icons(Font.SizeInPoints + 2);
            var gs = TextRenderer.MeasureText(g, Glyph, icons, Size.Empty, TextFormatFlags.NoPadding);
            var ts = TextRenderer.MeasureText(g, Text, Font, Size.Empty, TextFormatFlags.NoPadding);
            int gap = (int)(14 * k), x = (Width - gs.Width - gap - ts.Width) / 2;
            TextRenderer.DrawText(g, Glyph, icons, new Rectangle(x, 0, gs.Width, Height), ink, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(x + gs.Width + gap, 0, ts.Width + 2, Height), ink, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -3, -3));
    }
}

sealed class IconButton : Button
{
    public string Glyph = "";
    public Color Ink = Theme.Secondary;
    bool hover;
    public IconButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0; Cursor = Cursors.Hand; Font = Theme.Icons(12);
    }
    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.Clear(Parent?.BackColor ?? Theme.Back); g.SmoothingMode = SmoothingMode.AntiAlias;
        if (hover && Enabled) { using var brush = new SolidBrush(Theme.Raised); g.FillEllipse(brush, 0, 0, Width - 1, Height - 1); }
        TextRenderer.DrawText(g, Glyph, Font, ClientRectangle, Enabled ? Ink : Theme.Off, Theme.Center);
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, ClientRectangle);
    }
}

sealed class Dot : Control
{
    public Color Color = Theme.Off;
    public Dot() => SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent?.BackColor ?? Theme.Back); e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var brush = new SolidBrush(Color); e.Graphics.FillEllipse(brush, 0, 0, Width - 1, Height - 1);
    }
}

// Click-to-choose file well. Uses WM_DROPFILES rather than OLE drag-drop so Explorer
// can still drop onto this elevated window (OLE drops are blocked by UIPI).
sealed class DropZone : Surface
{
    public string Title = "", Sub = "";
    public bool HasFiles;
    public readonly List<Image> Previews = [];
    public void ClearPreviews()
    {
        foreach (var image in Previews) image.Dispose();
        Previews.Clear();
    }
    public int Count;
    public event Action? Paste;
    protected override void Dispose(bool disposing)
    {
        if (disposing) ClearPreviews();
        base.Dispose(disposing);
    }
    public event Action<string[]>? FilesDropped;
    public DropZone()
    {
        Dashed = false; Border = Color.Empty; BackColor = Theme.Well; Radius = 22; Cursor = Cursors.Hand;
        SetStyle(ControlStyles.Selectable, true); TabStop = true; AccessibleRole = AccessibleRole.PushButton;
    }
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        DragAcceptFiles(Handle, true);
        foreach (uint message in new uint[] { 0x0233, 0x004A, 0x0049 }) ChangeWindowMessageFilterEx(Handle, message, 1, IntPtr.Zero);
    }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0233)
        {
            var count = DragQueryFile(m.WParam, uint.MaxValue, null, 0);
            var paths = new string[Math.Min(101, count)];
            var buffer = new StringBuilder(32768);
            for (uint i = 0; i < paths.Length; i++) { DragQueryFile(m.WParam, i, buffer, buffer.Capacity); paths[i] = buffer.ToString(); }
            DragFinish(m.WParam);
            FilesDropped?.Invoke(paths);
            return;
        }
        base.WndProc(ref m);
    }
    protected override void OnMouseEnter(EventArgs e) { Border = Theme.Blue; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { Border = Focused && ShowFocusCues ? Theme.Blue : Color.Empty; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnGotFocus(EventArgs e) { Border = Theme.Blue; Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Border = Color.Empty; Invalidate(); base.OnLostFocus(e); }
    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Enter or Keys.Space || base.IsInputKey(keyData);
    protected override void OnKeyDown(KeyEventArgs e) {
        if (e.KeyData is Keys.Enter or Keys.Space) { e.SuppressKeyPress = true; OnClick(e); }
        base.OnKeyDown(e);
    }
    bool Compact => Height < 210*this.K();
    int KeyTop => Height - (int)((Compact ? 42 : 58) * this.K());
    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var g = e.Graphics;
        float k = this.K();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Theme.Back);
        using var shape = Theme.Round(new RectangleF(k, k, Width - 2*k, Height - 2*k), Radius*k);
        using var wash = new LinearGradientBrush(ClientRectangle,
            Theme.Dark ? Color.FromArgb(26,60,103) : Color.FromArgb(206,234,255),
            Theme.Dark ? Color.FromArgb(25,37,72) : Color.FromArgb(207,226,255), 45f);
        g.FillPath(wash,shape);
        var state = g.Save();
        g.SetClip(shape, CombineMode.Intersect);
        using var ellipse = new GraphicsPath();
        ellipse.AddEllipse(-Width*.17f, -Height*.32f, Width*1.34f, Height*1.7f);
        using var bloom = new PathGradientBrush(ellipse) {
            CenterColor = Theme.Dark ? Color.FromArgb(96,60,103,180) : Color.FromArgb(220,254,253,255),
            SurroundColors = [Color.FromArgb(0,255,255,255)]
        };
        g.FillPath(bloom, ellipse);
        g.Restore(state);
        using var edge = new Pen(Border.IsEmpty ? (Theme.Dark ? Theme.Border : Color.White) : Border, k);
        g.DrawPath(edge,shape);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; float k = this.K();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float artHeight = Height - (Compact ? 79 : 107)*k;
        float scale = Math.Min(k, artHeight/175f);
        var clip = g.Save();
        if (HasFiles) {
            g.TranslateTransform(Width/2f, artHeight*.51f);
            float zoom = Math.Min(k*1.58f, artHeight/99f);
            g.ScaleTransform(zoom, zoom);
            Artwork.Stack(g, Previews, Count);
        } else {
            g.TranslateTransform(Width/2f, 0);
            g.ScaleTransform(scale, scale);
            Artwork.Plane(g);
        }
        g.Restore(clip);
        using var title = Theme.Semibold(Compact ? 14 : HasFiles ? 16 : 19.5f);
        using var sub = Theme.UI(12);
        var flags = Theme.Center | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        TextRenderer.DrawText(g, Title, title, new Rectangle((int)(15*k), (int)artHeight, Width-(int)(30*k), (int)(39*k)), Theme.Text, flags);
        if (HasFiles) TextRenderer.DrawText(g, Sub, sub, new Rectangle(0, KeyTop, Width, (int)(30*k)), Theme.Secondary, flags);
        else {
            using var key = Theme.UI(12.5f);
            foreach (var (name, x, w) in new[] { ("Ctrl", -81, 54), ("+", -26, 30), ("V", 5, 35), ("粘贴", 46, 54) }) {
                var rect = new Rectangle(Width/2 + (int)(x*k), KeyTop, (int)(w*k), (int)(32*k));
                if (name is "Ctrl" or "V") {
                    using var shape = Theme.Round(rect, 6*k);
                    using var fill = new SolidBrush(Theme.Back);
                    using var outline = new Pen(Theme.Dark ? Theme.Secondary : Color.FromArgb(182,197,218), k);
                    using var shade = new SolidBrush(Color.FromArgb(32,28,55,88));
                    g.TranslateTransform(0,1.8f*k); g.FillPath(shade,shape); g.TranslateTransform(0,-1.8f*k);
                    g.FillPath(fill, shape); g.DrawPath(outline, shape);
                }
                TextRenderer.DrawText(g, name, name=="粘贴" ? sub : key, rect, Theme.Text, Theme.Center | TextFormatFlags.NoPadding);
            }
        }
    }
    protected override void OnClick(EventArgs e)
    {
        if (e is MouseEventArgs mouse && !HasFiles &&
            mouse.X >= Width/2 - 90*this.K() && mouse.X <= Width/2 + 104*this.K() &&
            mouse.Y >= KeyTop - 6*this.K() && mouse.Y <= KeyTop + 38*this.K()) {
            Paste?.Invoke(); return;
        }
        base.OnClick(e);
    }
    [DllImport("shell32.dll")] static extern void DragAcceptFiles(IntPtr hwnd, bool accept);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern uint DragQueryFile(IntPtr drop, uint index, StringBuilder? file, int size);
    [DllImport("shell32.dll")] static extern void DragFinish(IntPtr drop);
    [DllImport("user32.dll")] static extern bool ChangeWindowMessageFilterEx(IntPtr hwnd, uint message, uint action, IntPtr filter);
}

sealed class DeviceRow : Button
{
    bool delivered;
    readonly ToolTip fullName = new() { InitialDelay = 300 };
    public Device Device { get; private set; }
    // When the radio stops hearing the phone; the row stays for a grace period instead of vanishing.
    public DateTime? LostAt { get; private set; }
    public DateTime VerifiedAt { get; private set; } = DateTime.UtcNow;
    protected override void Dispose(bool disposing)
    {
        if (disposing) fullName.Dispose();
        base.Dispose(disposing);
    }
    public void Verified(Device current)
    {
        if (Device != current) {
            Device = current;
            Text = current.Name;
            fullName.SetToolTip(this, current.Name);
            AccessibleName = "发送到 " + current.Name;
            SetDelivered(false);
        }
        VerifiedAt = DateTime.UtcNow;
        SetLost(false);
    }
    public void SetLost(bool lost)
    {
        LostAt = lost ? LostAt ?? DateTime.Now : null;
        UpdateDescription();
        Invalidate();
    }
    public void SetDelivered(bool value)
    {
        delivered = value;
        UpdateDescription();
        Invalidate();
    }
    void UpdateDescription() => AccessibleDescription = delivered ? "已发送" :
        LostAt.HasValue ? "暂时离线，点按重新连接" : "可投送";
    public DeviceRow(Device device)
    {
        Device = device; Size = new Size(130, 138); Margin = new Padding(1);
        fullName.SetToolTip(this, device.Name);
        Text = device.Name; AccessibleName = "发送到 " + device.Name;
        UpdateDescription();
        Font = Theme.UI(12.5f); Cursor = Cursors.Hand;
        SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
        FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0;
    }
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; float k = this.K(); g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Theme.Back);
        float d = 76 * k;
        bool showStatus = delivered || LostAt.HasValue;
        var circle = new RectangleF((Width - d) / 2, (showStatus ? 6 : 18) * k, d, d);
        Artwork.Device(g, circle, Device.Kind, !Enabled || LostAt.HasValue);
        if (Enabled && (ClientRectangle.Contains(PointToClient(MousePosition)) || Focused && ShowFocusCues)) {
            using var ring = new Pen(Theme.Blue, 2 * k);
            g.DrawEllipse(ring, RectangleF.Inflate(circle, 3 * k, 3 * k));
        }
        if (delivered) {
            using var ring = new Pen(Theme.Green, 3 * k);
            g.DrawEllipse(ring, RectangleF.Inflate(circle, 3 * k, 3 * k));
            using var success = new SolidBrush(Theme.Green);
            g.FillEllipse(success, circle.Right-16*k, circle.Bottom-17*k, 22*k, 22*k);
            using var check = new Pen(Theme.Dark ? Theme.Back : Color.White, 2*k);
            g.DrawLines(check, new PointF[] { new(circle.Right-11*k, circle.Bottom-6*k), new(circle.Right-7*k, circle.Bottom-2*k), new(circle.Right+k, circle.Bottom-10*k) });
        }
        var flags = Theme.Center | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
        string status = delivered ? "已发送" : LostAt.HasValue ? "点按重新连接" : "";
        bool wrap = status.Length == 0 && TextRenderer.MeasureText(g, Device.Name, Font).Width > Width;
        var nameFlags = wrap ? TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak |
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix : flags;
        var label = new Rectangle(0, (int)((showStatus ? 88 : wrap ? 94 : 100) * k), Width, (int)((wrap ? 44 : 26) * k));
        TextRenderer.DrawText(g, Device.Name, Font, label, Enabled ? Theme.Text : Theme.Off, nameFlags);
        if (status.Length > 0) {
            using var small = Theme.UI(8.5f);
            TextRenderer.DrawText(g, status, small, new Rectangle(0, (int)(113 * k), Width, (int)(22 * k)), delivered ? Theme.SuccessText : Theme.Secondary, flags);
        }
    }
}

sealed class DarkMenuColors : ProfessionalColorTable
{
    public override Color ToolStripDropDownBackground => Theme.Raised;
    public override Color ImageMarginGradientBegin => Theme.Raised;
    public override Color ImageMarginGradientMiddle => Theme.Raised;
    public override Color ImageMarginGradientEnd => Theme.Raised;
    public override Color MenuBorder => Theme.Border;
    public override Color MenuItemBorder => Theme.Shade(Theme.Raised, 18);
    public override Color MenuItemSelected => Theme.Shade(Theme.Raised, 18);
    public override Color SeparatorDark => Theme.Border;
    public override Color SeparatorLight => Theme.Raised;
}
