using System.Drawing.Drawing2D;

namespace Ezdrop;

// Draw the in-flight state independently of the picker so a late discovery
// event cannot move the recipient or expose another send target.
sealed class TransferView : Panel
{
    readonly DropZone selection;
    public Device? Target;
    public double Progress;
    public string Detail = "";
    public string Total = "";
    public readonly Pill Cancel = new() {
        Text = "取消", AccessibleName = "取消发送", Font = Theme.Semibold(12), Radius = 11,
        Fill = Theme.Raised, Ink = Theme.Text, Outlined = true
    };

    public TransferView(DropZone selection)
    {
        this.selection = selection;
        DoubleBuffered = true;
        ResizeRedraw = true;
        AccessibleRole = AccessibleRole.Grouping;
        Controls.Add(Cancel);
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (Cancel == null) return;
        float k = this.K();
        Cancel.SetBounds((Width-(int)(154*k))/2, Height-(int)(54*k), (int)(154*k), (int)(38*k));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Target == null) return;
        var g = e.Graphics;
        float k = this.K(), h = Height/k;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        void Line(string value, float top, float height, float size, Color color, bool bold = false)
        {
            using var font = bold ? Theme.Semibold(size) : Theme.UI(size);
            var bounds = new Rectangle((int)(16*k),(int)(top*k),Width-(int)(32*k),(int)(height*k));
            TextRenderer.DrawText(g,value,font,bounds,color,Theme.Center | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }

        // Compress the space above the avatar on short displays. The avatar
        // itself uses the same 76 DIP diameter as a device in the nearby list.
        float radius = Math.Clamp(63+(h-406)*.075f, 63, 72);
        float ringY = h - 204 - (radius-63), stackHeight = Math.Max(58, ringY - 162);
        var state = g.Save();
        g.TranslateTransform(Width/2f, stackHeight*.49f*k);
        float zoom = Math.Min(1.81f,stackHeight/91)*k;
        g.ScaleTransform(zoom,zoom);
        Artwork.Stack(g,selection.Previews,selection.Count);
        g.Restore(state);
        Line(selection.Title, stackHeight, 36, 17, Theme.Text, true);
        Line(Total, stackHeight+36, 28, 13, Theme.Secondary);
        float cx = Width/2f, cy = ringY*k;
        float r = radius*k;
        var track = new RectangleF(cx-r, cy-r, 2*r, 2*r);
        using var glow = new GraphicsPath();
        glow.AddEllipse(track);
        using var light = new PathGradientBrush(glow) {
            CenterColor = Color.FromArgb(80, 25,145,255), SurroundColors = [Color.FromArgb(0,25,145,255)]
        };
        g.FillPath(light, glow);
        using var baseRing = new Pen(Theme.Border,8*k);
        g.DrawEllipse(baseRing,track);
        if (Progress > 0) {
            using var gradient = new LinearGradientBrush(RectangleF.Inflate(track,6*k,6*k),
                Color.FromArgb(0,137,255), Color.FromArgb(14,207,255), 80f);
            using var arc = new Pen(gradient,8*k) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawArc(arc, track, -90, (float)Math.Clamp(Progress*360,0,360));
        }
        Artwork.Device(g, new RectangleF(cx-38*k,cy-38*k,76*k,76*k), Target.Kind,false);
        Line(Target.Name,ringY+radius+11,34,16,Theme.Text,true);
        Line(Detail,ringY+radius+45,31,14f,Theme.Accent);
    }
}
