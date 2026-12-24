using System.Drawing.Drawing2D;

namespace Ezdrop;

// Vector artwork scales with the window, including fractional Windows DPI settings.
static class Artwork
{
    static Color Rgb(int value) => Color.FromArgb(unchecked((int)0xff000000) | value);

    static readonly Lazy<Image> plane = new(() => {
        using var stream = typeof(Artwork).Assembly.GetManifestResourceStream("ezdrop.Plane")!;
        using var image = Image.FromStream(stream);
        return new Bitmap(image);
    });

    // Relative to the top centre of the 412 x 282 file well.
    public static void Plane(Graphics g)
    {
        using var ink = new LinearGradientBrush(new RectangleF(-187,0,220,170),
            Color.FromArgb(10, 66,193,255), Theme.Dark ? Rgb(0x67d9ff) : Rgb(0x177bff), 0f);
        using var trail = new Pen(ink, 1.7f) { DashPattern = [2.6f, 3.7f], DashCap = DashCap.Round };
        g.DrawBeziers(trail, new PointF[] {new(-184,179), new(-142,128), new(-90,169), new(-51,132),
            new(-20,101),new(-77,89),new(-69,124),new(-64,151),new(-12,148),new(23,122)});
        using var shadow = new GraphicsPath();
        shadow.AddEllipse(-19,94,174,84);
        using var shadowFill = new PathGradientBrush(shadow) {
            CenterColor = Color.FromArgb(82, 39,115,237), SurroundColors = [Color.FromArgb(0,39,115,237)] };
        g.FillPath(shadowFill, shadow);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.DrawImage(plane.Value, -34, 15, 190, 127);
    }

    // The child with index zero is always in front. Keep its frame clear of the other two.
    public static void Stack(Graphics g, IReadOnlyList<Image> previews, int count)
    {
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        for (int i = Math.Min(2, count-1); i >= 0; --i) {
            var state = g.Save();
            float x = count == 1 ? 0 : i switch { 0 => -11, 1 => 8, _ => 19 };
            g.TranslateTransform(x, count == 1 ? 0 : 8-i*8);
            g.RotateTransform(count == 1 ? 0 : i switch { 0 => -5, 1 => 2, _ => 6 });
            if (i > 0) g.ScaleTransform(.88f, .91f);
            var rect = new RectangleF(-47,-31,94,62);
            for (int layer=1; layer<=4; layer++) {
                using var shade = new SolidBrush(Color.FromArgb(16,4,18,48));
                var offset = RectangleF.Inflate(rect,layer*.8f,layer*.7f);
                offset.Offset(0,2.8f);
                using var shadow = Theme.Round(offset, 5+layer);
                g.FillPath(shade, shadow);
            }
            using var shape = Theme.Round(rect, 4);
            using var bg = new LinearGradientBrush(rect, Rgb(i==0 ? 0x5ad8ff : 0xa0cbff), Rgb(i==0 ? 0x3b57e3 : 0xb8adfc), 42f);
            g.FillPath(bg,shape);
            if (i < previews.Count) {
                var clipped = g.Save();
                g.SetClip(shape, CombineMode.Intersect);
                var image = previews[i];
                float scale = Math.Max(94f/image.Width,62f/image.Height);
                float w = image.Width*scale, h = image.Height*scale;
                g.DrawImage(image,-w/2,-h/2,w,h);
                g.Restore(clipped);
            } else if (i == 0) {
                using var pen = new Pen(Color.White,2) { LineJoin = LineJoin.Round };
                g.DrawPolygon(pen, new PointF[] {new(-12,-16),new(3,-16),new(12,-7),new(12,16),new(-12,16)});
                g.DrawLines(pen, new PointF[] {new(3,-16),new(3,-7),new(12,-7)});
                g.DrawLine(pen,-6,1,6,1);
                g.DrawLine(pen,-6,7,3,7);
            }
            using var stroke = new Pen(Color.White,2);
            g.DrawPath(stroke,shape);
            g.Restore(state);
        }
    }

    public static void Device(Graphics g, RectangleF circle, string kind, bool muted)
    {
        var state = g.Save();
        g.TranslateTransform(circle.X, circle.Y);
        g.ScaleTransform(circle.Width/80,circle.Height/80);
        bool computer = kind is "desktop" or "laptop";
        using var bubble = new LinearGradientBrush(new RectangleF(0,0,80,80),
            muted ? Theme.Raised : Rgb(computer ? 0xf1edff : 0xe1f6ff),
            muted ? Theme.Border : Rgb(computer ? 0xd1c7ff : 0xb4e1ff), 52f);
        g.FillEllipse(bubble,0,0,80,80);
        using var frame = new SolidBrush(muted ? Theme.Off : Rgb(0x162341));
        if (kind is "phone" or "tablet" || computer) {
            var bounds = kind switch {
                "tablet" => new RectangleF(21,15,38,50),
                "laptop" => new RectangleF(15,22,50,34),
                "desktop" => new RectangleF(13,19,54,37),
                _ => new RectangleF(26,13,28,54)
            };
            using var device = Theme.Round(bounds,computer ? 3 : 5);
            for (int layer=1; layer<=4; ++layer) {
                var offset = RectangleF.Inflate(bounds, layer*.65f, layer*.65f);
                offset.Offset(0,2.2f);
                using var shade = Theme.Round(offset, 5);
                using var soft = new SolidBrush(Color.FromArgb(14,18,30,94));
                g.FillPath(soft, shade);
            }
            g.FillPath(frame, device);
            var glass = RectangleF.Inflate(bounds,-1.75f,-1.75f);
            using var screen = Theme.Round(glass,computer ? 1.5f : 3.5f);
            using var gradient = new LinearGradientBrush(glass, Color.White, Rgb(0x817aff), 59) {
                InterpolationColors = new ColorBlend { Colors = muted ? [Theme.Surface, Theme.Border, Theme.Off] :
                    [Rgb(0xf2ffff), Rgb(computer ? 0x90a2ff : 0x65c5ff), Rgb(computer ? 0x8649ef : 0xb081fb)], Positions=[0,.56f,1] }
            };
            g.FillPath(gradient,screen);
            if (computer && !muted) {
                using var sky = new LinearGradientBrush(glass, Color.White, Rgb(0x775eee), 74f) {
                    InterpolationColors = new ColorBlend {
                        Colors = [Rgb(0x70cbff), Rgb(0x8da4ff), Rgb(0xf7c2fc), Rgb(0x9e80ee), Rgb(0x513baa)],
                        Positions = [0,.37f,.54f,.69f,1] }
                };
                g.FillPath(sky, screen);
            }
            if (kind == "phone") {
                using var island = Theme.Round(new RectangleF(35,16,10,3),1.5f);
                g.FillPath(frame,island);
            } else if (computer) {
                if (kind=="desktop") g.FillRectangle(frame,37,56,6,5);
                float w=kind=="desktop" ? 22 : 60;
                using var foot=Theme.Round(new RectangleF(40-w/2,kind=="desktop"?60:56,w,3),1.5f);
                g.FillPath(frame,foot);
            }
        } else {
            // An undisclosed model is never inferred from the receiver's chosen name.
            g.FillEllipse(frame,29,18,22,22);
            using var oval = Theme.Round(new RectangleF(19,44,42,18),9);
            g.FillPath(frame,oval);
        }
        g.Restore(state);
    }
}

sealed class SearchPulse : Control
{
    public bool Scanning;
    public SearchPulse() => SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
    protected override void OnPaint(PaintEventArgs e)
    {
        var g=e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Back);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        float phase = Scanning ? Environment.TickCount64%1800/1800f : 0.1f;
        for (int i=0; i<3; ++i) {
            float step=(phase+i/3f)%1;
            float r=(6+step*24)*this.K();
            using var pen = new Pen(Color.FromArgb((int)((1-step)*175), Theme.Accent),1.6f*this.K());
            g.DrawEllipse(pen,Width/2f-r,Height/2f-r,2*r,2*r);
        }
        using var center = new SolidBrush(Theme.Accent);
        float d=7*this.K();
        g.FillEllipse(center,(Width-d)/2,(Height-d)/2,d,d);
    }
}
