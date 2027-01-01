using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Nhot;

/// <summary>The logo with nothing behind it: white on a dark taskbar, black on a light one.</summary>
static class Logo
{
    static readonly Geometry face = Make();
    static Geometry Make() { var g = Geometry.Parse(Icons.Face).Clone(); g.Transform = new ScaleTransform(1, -1); g.Freeze(); return g; }

    /// <summary>What Windows uses for the taskbar, which may differ from what it uses for apps.</summary>
    public static bool LightTaskbar => Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0) is 1;

    /// <summary>Small sizes get thicker lines, or the eyes would be lost.</summary>
    public static void Draw(DrawingContext d, double size, Brush ink)
    {
        var b = face.Bounds; var thick = size < 40 ? size * 0.035 : 0;
        var k = (size - thick) / Math.Max(b.Width, b.Height);
        d.PushTransform(new MatrixTransform(k, 0, 0, k, size / 2 - (b.X + b.Width / 2) * k, size / 2 - (b.Y + b.Height / 2) * k));
        d.DrawGeometry(ink, new Pen(ink, thick / k) { LineJoin = PenLineJoin.Round }, face);
        d.Pop();
    }

    public static System.Drawing.Icon Icon(int size, bool black)
    {
        var v = new DrawingVisual();
        using (var d = v.RenderOpen()) Draw(d, size, black ? Brushes.Black : Brushes.White);
        var b = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32); b.Render(v);
        var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(b));
        using var png = new MemoryStream(); e.Save(png);
        // An .ico file holding that one picture.
        var ico = new MemoryStream(); var w = new BinaryWriter(ico);
        w.Write((short)0); w.Write((short)1); w.Write((short)1);
        w.Write((byte)size); w.Write((byte)size); w.Write((short)0); w.Write((short)1); w.Write((short)32); w.Write((int)png.Length); w.Write(22);
        w.Write(png.ToArray()); ico.Position = 0;
        return new(ico, size, size);
    }
}

sealed class Mark : FrameworkElement
{
    Brush ink = Brushes.White;
    public Brush Ink { get => ink; set { if (ink == value) return; ink = value; InvalidateVisual(); } }
    protected override void OnRender(DrawingContext d) => Logo.Draw(d, ActualWidth, ink);
}
