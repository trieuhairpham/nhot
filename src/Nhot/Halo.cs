using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Nhot;

/// <summary>Lies under a window that was cut to a round shape: cutting leaves steps along the edge, this covers them with a smooth rim and a shadow.</summary>
sealed class Halo : Window
{
    const double Pad = 30;
    readonly Border rim = new()
    {
        Margin = new(Pad - 1), Background = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x22)), BorderThickness = new(1), BorderBrush = new SolidColorBrush(Color.FromRgb(0x4A, 0x4A, 0x4E)),
        Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 5, Direction = 270, Opacity = 0.45, Color = Colors.Black },
    };
    public Halo()
    {
        Title = "Nhot"; WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ShowInTaskbar = false; ShowActivated = false; Topmost = true;
        ResizeMode = ResizeMode.NoResize; IsHitTestVisible = false; WindowStartupLocation = WindowStartupLocation.Manual; Left = Top = -30000; Width = Height = 100; Content = rim;
        SourceInitialized += (_, _) => Win32.ToolWindow(new WindowInteropHelper(this).Handle, true);
    }

    public void Under(nint window, int x, int y, int w, int h, double radius, double scale)
    {
        var me = new WindowInteropHelper(this).EnsureHandle();
        rim.CornerRadius = new(radius + 1);
        var pad = (int)Math.Round(Pad * scale);
        void Put() => Win32.SetWindowPos(me, window, x - pad, y - pad, w + 2 * pad, h + 2 * pad, Win32.NoActivate);
        Put(); if (!IsVisible) { Show(); Put(); }
    }
}
