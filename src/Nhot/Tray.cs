using System.Windows;
using Forms = System.Windows.Forms;

namespace Nhot;

/// <summary>The icon next to the clock, or behind its arrow. Either button opens the panel.</summary>
sealed class Tray : IDisposable
{
    readonly Forms.NotifyIcon icon;
    public Tray(Action open, Func<bool> ready, Action quit)
    {
        icon = new() { Text = "Nhot" };
        Dress(Logo.LightTaskbar); icon.Visible = true;
        // Should the panel be unable to open (no WebView2 on this computer), there must still be a way out.
        var menu = new Forms.ContextMenuStrip(); menu.Items.Add("Thoát Nhot", null, (_, _) => quit());
        icon.MouseUp += (_, e) => { if (e.Button is Forms.MouseButtons.Left || ready()) open(); else menu.Show(Forms.Cursor.Position); };
    }
    public void Dress(bool light) { var was = icon.Icon; icon.Icon = Logo.Icon(Forms.SystemInformation.SmallIconSize.Width, black: light); was?.Dispose(); }
    public void Text(string s) => icon.Text = s.Length > 120 ? s[..120] : s;
    public void Dispose() { icon.Visible = false; icon.Dispose(); }
}
