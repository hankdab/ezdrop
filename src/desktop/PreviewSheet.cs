using System.Drawing.Drawing2D;

namespace Ezdrop;

// Used only by --render --demo. Render live WinForms controls at the same
// relative size and position as the four windows in the design reference.
sealed class PreviewSheet : IDisposable
{
    readonly Bitmap canvas = new(1586, 992);
    readonly Graphics g;

    public PreviewSheet()
    {
        g = Graphics.FromImage(canvas);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        using var bg = new LinearGradientBrush(new Rectangle(0,0,1586,992),
            Color.FromArgb(223,237,255), Color.FromArgb(209,229,252), 65f);
        g.FillRectangle(bg,0,0,1586,992);
    }

    public void Render(Control view, Rectangle bounds)
    {
        view.PerformLayout();
        using var frame = new Bitmap(view.Width,view.Height);
        view.DrawToBitmap(frame,view.ClientRectangle);
        for (int layer = 26; layer > 0; --layer) {
            var box = RectangleF.Inflate(bounds, layer*.94f, layer);
            box.Offset(0,7);
            using var shadow = Theme.Round(box,16+layer);
            using var dim = new SolidBrush(Color.FromArgb(1+(26-layer)/9, 22,59,115));
            g.FillPath(dim, shadow);
        }
        var state = g.Save();
        using var shape = Theme.Round(bounds,16);
        g.SetClip(shape);
        g.DrawImage(frame,bounds);
        g.Restore(state);
        using var border = new Pen(Color.FromArgb(82,65,91,134),1.5f);
        g.DrawPath(border,shape);
    }

    public void Save() => canvas.Save(Path.Combine(AppContext.BaseDirectory,"preview-sheet.png"));

    public void Dispose()
    {
        g.Dispose();
        canvas.Dispose();
    }
}
