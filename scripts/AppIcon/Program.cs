// Draws the NativeLichess app icon, the same original design as the Mac app's (scripts/draw-icon.swift
// there): an ivory king on a board in perspective, on a deep green tile.
// Writes src/NativeLichess.App/Assets/AppIcon.ico (16–256 px) and AppIcon.png (256 px).
// Usage: dotnet run --project scripts/AppIcon [output folder]

using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

const double Size = 1024;
string outDir = args.Length > 0 ? args[0] : Path.Combine(FindRepoRoot(), "src", "NativeLichess.App", "Assets");
Directory.CreateDirectory(outDir);

// WPF drawing needs an STA thread.
var worker = new Thread(() =>
{
    var master = Render();
    File.WriteAllBytes(Path.Combine(outDir, "AppIcon-1024.png"), Png(master));
    // Windows icons use more of the canvas than macOS ones: crop the margin around the tile (keeping room
    // for its shadow) so the icon reads at taskbar sizes.
    var tile = new CroppedBitmap(master, new Int32Rect(64, 64, 896, 896));

    int[] sizes = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256];
    var images = sizes.Select(s => Scale(tile, s)).ToList();
    // Small sizes as 32-bit bitmaps, which every Windows icon reader understands; 256 px as PNG.
    WriteIco(Path.Combine(outDir, "AppIcon.ico"), sizes, images.Select(i => i.PixelWidth >= 256 ? Png(i) : Dib(i)).ToList());
    File.WriteAllBytes(Path.Combine(outDir, "AppIcon.png"), Png(images[^1]));
    Console.WriteLine($"Wrote AppIcon.ico ({string.Join(", ", sizes)} px), AppIcon.png and AppIcon-1024.png to {outDir}");
});
worker.SetApartmentState(ApartmentState.STA);
worker.Start();
worker.Join();

static BitmapSource Render()
{
    var root = new ContainerVisual();
    var body = new Rect(100, 100, 824, 824);
    var bodyShape = new RectangleGeometry(body, 186, 186);

    // Drop shadow under the whole tile.
    root.Children.Add(Draw(dc => dc.DrawGeometry(Brush(0x14241F), null, bodyShape),
        new DropShadowEffect { Direction = 270, ShadowDepth = 12, BlurRadius = 28, Opacity = 0.35, Color = Colors.Black }));

    var inside = new ContainerVisual { Clip = bodyShape };
    root.Children.Add(inside);

    inside.Children.Add(Draw(dc =>
    {
        // Background: deep green, lighter at the top.
        dc.DrawRectangle(Linear(new Point(512, 100), new Point(512, 700), (0, 0x2F5A4B, 1), (1, 0x10241D, 1)), null, body);

        // A board floor in perspective, vanishing above the centre.
        const double vx = 512, vy = 300, h = 700;
        var zs = new List<double>();
        for (int k = 0; 1.0 + 0.3 * k <= 3.2 + 1e-9; k++) zs.Add(1.0 + 0.3 * k);
        zs.Reverse();
        for (int ri = 0; ri < zs.Count; ri++)
        {
            double zFar = zs[ri], zNear = zFar - 0.3;
            if (zNear <= 0.55) continue;
            double yFar = vy + h / zFar, yNear = vy + h / zNear;
            for (int i = -8; i < 8; i++)
            {
                double x0 = i * 200, x1 = x0 + 200;
                var quad = Polygon(new Point(vx + x0 / zFar, yFar), new Point(vx + x1 / zFar, yFar),
                                   new Point(vx + x1 / zNear, yNear), new Point(vx + x0 / zNear, yNear));
                dc.DrawGeometry(Brush(((i + ri) % 2 + 2) % 2 == 0 ? 0xEAD5AFu : 0xAB7D52u), null, quad);
            }
        }

        // Fade the far edge of the board into the background (and fill everything above it).
        double horizon = vy + h / zs[0];
        dc.DrawRectangle(Linear(new Point(512, horizon - 2), new Point(512, horizon + 150), (0, 0x1E3A31, 1), (1, 0x1E3A31, 0)),
            null, new Rect(0, 0, Size, horizon + 150));
        // Gentle darkening toward the bottom edge for depth.
        dc.DrawRectangle(Linear(new Point(512, 700), new Point(512, 924), (0, 0, 0), (1, 0, 0.28)), null, new Rect(0, 700, Size, 224));
    }));

    // The king's shadow on the board.
    inside.Children.Add(Draw(dc => dc.DrawEllipse(Brush(0, 0.55), null, new Point(512, 804), 215, 26),
        new BlurEffect { Radius = 30 }));

    // A soft light behind the piece.
    inside.Children.Add(Draw(dc =>
    {
        var glow = new RadialGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute,
            Center = new Point(512, 430), GradientOrigin = new Point(512, 430), RadiusX = 400, RadiusY = 400,
        };
        glow.GradientStops.Add(new GradientStop(Color(0x6FB89A, 0.38), 0));
        glow.GradientStops.Add(new GradientStop(Color(0x6FB89A, 0), 1));
        dc.DrawRectangle(glow, null, body);
    }));

    // The king, drawn part by part from back to front. Each part gets a dark outline and then its fill,
    // so parts in front draw their outline over the ones behind (like a printed piece).
    var bell = new StreamGeometry();
    using (var g = bell.Open())
    {
        g.BeginFigure(new Point(376, 700), true, true);
        g.QuadraticBezierTo(new Point(452, 620), new Point(446, 476), true, false);
        g.LineTo(new Point(578, 476), true, false);
        g.QuadraticBezierTo(new Point(572, 620), new Point(648, 700), true, false);
    }
    Geometry[][] parts =
    [
        [Rounded(458, 266, 566, 302, 10), Rounded(494, 230, 530, 366, 10)],  // cross
        [new EllipseGeometry(new Point(512, 410), 76, 58)],                   // head
        [bell],                                                               // body
        [Rounded(410, 444, 614, 486, 18)],                                    // upper collar
        [Rounded(352, 688, 672, 738, 20)],                                    // lower collar
        [Rounded(316, 728, 708, 802, 28)],                                    // base
    ];
    var outline = new Pen(Brush(0x231A12), 28) { LineJoin = PenLineJoin.Round };

    // One shadow for the whole piece.
    var union = new GeometryGroup { FillRule = FillRule.Nonzero };
    foreach (var part in parts) foreach (var p in part) union.Children.Add(p);
    inside.Children.Add(Draw(dc => dc.DrawGeometry(Brush(0x231A12), outline, union),
        new DropShadowEffect { Direction = 270, ShadowDepth = 12, BlurRadius = 26, Opacity = 0.5, Color = Colors.Black }));

    var ivory = Linear(new Point(420, 230), new Point(620, 800), (0, 0xFFFFFF, 1), (0.5, 0xF4EFE7, 1), (1, 0xD6CDBF, 1));
    var side = Linear(new Point(480, 0), new Point(700, 0), (0, 0, 0), (1, 0, 0.12));
    inside.Children.Add(Draw(dc =>
    {
        foreach (var part in parts)
        {
            var shape = new GeometryGroup { FillRule = FillRule.Nonzero };
            foreach (var p in part) shape.Children.Add(p);
            dc.DrawGeometry(null, outline, shape);
            dc.DrawGeometry(ivory, null, shape);
            dc.DrawGeometry(side, null, shape);
        }
    }));

    // A faint light edge around the tile.
    root.Children.Add(Draw(dc => dc.DrawGeometry(null, new Pen(Brush(0xFFFFFF, 0.10), 3), bodyShape)));

    var bitmap = new RenderTargetBitmap((int)Size, (int)Size, 96, 96, PixelFormats.Pbgra32);
    bitmap.Render(root);
    bitmap.Freeze();
    return bitmap;
}

static DrawingVisual Draw(Action<DrawingContext> paint, Effect? effect = null)
{
    var visual = new DrawingVisual { Effect = effect };
    using (var dc = visual.RenderOpen()) paint(dc);
    return visual;
}

static Color Color(uint hex, double alpha = 1) =>
    System.Windows.Media.Color.FromArgb((byte)Math.Round(alpha * 255), (byte)(hex >> 16), (byte)(hex >> 8), (byte)hex);

static SolidColorBrush Brush(uint hex, double alpha = 1) => new(Color(hex, alpha));

static LinearGradientBrush Linear(Point start, Point end, params (double Offset, uint Hex, double Alpha)[] stops)
{
    var brush = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = start, EndPoint = end };
    foreach (var (offset, hex, alpha) in stops) brush.GradientStops.Add(new GradientStop(Color(hex, alpha), offset));
    return brush;
}

static Geometry Rounded(double x0, double y0, double x1, double y1, double r) =>
    new RectangleGeometry(new Rect(x0, y0, x1 - x0, y1 - y0), r, r);

static Geometry Polygon(params Point[] points)
{
    var geometry = new StreamGeometry();
    using (var g = geometry.Open())
    {
        g.BeginFigure(points[0], true, true);
        g.PolyLineTo(points[1..], true, false);
    }
    return geometry;
}

// Downscales in halving steps, so small sizes stay smooth instead of aliased.
static BitmapSource Scale(BitmapSource source, int size)
{
    BitmapSource current = source;
    while (current.PixelWidth / 2 >= size) current = Resize(current, current.PixelWidth / 2);
    return current.PixelWidth == size ? current : Resize(current, size);
}

static BitmapSource Resize(BitmapSource source, int size)
{
    var visual = new DrawingVisual();
    RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
    using (var dc = visual.RenderOpen()) dc.DrawImage(source, new Rect(0, 0, size, size));
    var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
    bitmap.Render(visual);
    bitmap.Freeze();
    return bitmap;
}

static byte[] Png(BitmapSource image)
{
    var encoder = new PngBitmapEncoder();
    encoder.Frames.Add(BitmapFrame.Create(image));
    using var stream = new MemoryStream();
    encoder.Save(stream);
    return stream.ToArray();
}

// An icon image as a bottom-up 32-bit DIB (straight alpha) followed by an all-opaque AND mask.
static byte[] Dib(BitmapSource image)
{
    int size = image.PixelWidth;
    var bgra = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
    var pixels = new byte[size * size * 4];
    bgra.CopyPixels(pixels, size * 4, 0);
    int maskStride = (size + 31) / 32 * 4;
    using var stream = new MemoryStream();
    using var w = new BinaryWriter(stream);
    w.Write(40); w.Write(size); w.Write(size * 2);
    w.Write((ushort)1); w.Write((ushort)32);
    w.Write(0); w.Write(size * size * 4 + maskStride * size);
    w.Write(0); w.Write(0); w.Write(0); w.Write(0);
    for (int y = size - 1; y >= 0; y--) w.Write(pixels, y * size * 4, size * 4);
    w.Write(new byte[maskStride * size]);
    w.Flush();
    return stream.ToArray();
}

// An .ico holding the images (PNG ones are supported since Windows Vista).
static void WriteIco(string path, int[] sizes, List<byte[]> images)
{
    using var w = new BinaryWriter(File.Create(path));
    w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)sizes.Length);
    int offset = 6 + 16 * sizes.Length;
    for (int i = 0; i < sizes.Length; i++)
    {
        w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
        w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
        w.Write((byte)0); w.Write((byte)0);
        w.Write((ushort)1); w.Write((ushort)32);
        w.Write(images[i].Length); w.Write(offset);
        offset += images[i].Length;
    }
    foreach (var image in images) w.Write(image);
}

static string FindRepoRoot()
{
    for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        if (File.Exists(Path.Combine(dir.FullName, "NativeLichess.slnx"))) return dir.FullName;
    return Directory.GetCurrentDirectory();
}
