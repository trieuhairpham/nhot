using System.Runtime.InteropServices;
using System.Windows.Threading;
using NAudio.CoreAudioApi;
using Nhot.Core;

namespace Nhot;

/// <summary>Notices what is done on the computer with no message of its own to listen to: the volume, the brightness, pasting, the screenshot key.</summary>
sealed class Deeds(Dispatcher ui, MMDeviceEnumerator devices)
{
    [DllImport("user32")] static extern short GetAsyncKeyState(int key);
    /// <summary>0 to 100, and whether the sound is off.</summary>
    public event Action<int, bool>? Volume;
    public event Action<int>? Brightness;
    public event Action? Pasted;
    /// <summary>When the screenshot key was last pressed.</summary>
    public DateTime Shot { get; private set; }
    /// <summary>nhot changed something itself: that needs no notice.</summary>
    public void Mine() => mine = DateTime.UtcNow;
    bool Ours => DateTime.UtcNow - mine < TimeSpan.FromMilliseconds(700);
    DateTime mine;
    MMDevice? speaker; string speakerId = "";
    (int, bool) last; bool queued;
    Timer? keys; readonly Dictionary<int, bool> held = [];
    global::System.Management.ManagementEventWatcher? light;

    public void Start()
    {
        Follow();
        // Only asks whether these few keys are down. No hook: that would sit between the keyboard and every other program, games too.
        keys = new(_ => Keys(), null, 500, 30);
        Task.Run(() =>
        {
            try
            {
                light = new(@"root\wmi", "SELECT * FROM WmiMonitorBrightnessEvent");
                light.EventArrived += (_, e) => { var v = Convert.ToInt32(e.NewEvent["Brightness"]); if (!Ours) ui.BeginInvoke(() => Brightness?.Invoke(v)); };
                light.Start();
            }
            catch (Exception e) when (e is global::System.Management.ManagementException or COMException or UnauthorizedAccessException) { light = null; /* a desktop screen */ }
        });
    }

    public void Stop() { keys?.Dispose(); try { light?.Stop(); } catch (Exception e) when (e is global::System.Management.ManagementException or COMException) { } }

    /// <summary>Listens to whichever speaker is in use. Call now and then: another one may have taken over.</summary>
    public void Follow()
    {
        try
        {
            var d = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            if (d.ID == speakerId) { d.Dispose(); return; }
            if (speaker != null) { speaker.AudioEndpointVolume.OnVolumeNotification -= Heard; speaker.Dispose(); }
            (speaker, speakerId) = (d, d.ID);
            last = Now(d); d.AudioEndpointVolume.OnVolumeNotification += Heard;
        }
        catch (Exception e) when (e is COMException or InvalidCastException or ArgumentException or InvalidOperationException) { (speaker, speakerId) = (null, ""); }
    }

    static (int, bool) Now(MMDevice d) => ((int)Math.Round(d.AudioEndpointVolume.MasterVolumeLevelScalar * 100), d.AudioEndpointVolume.Mute);

    /// <summary>Comes on a thread of Windows, many times while a slider is dragged.</summary>
    void Heard(AudioVolumeNotificationData n)
    {
        var at = ((int)Math.Round(n.MasterVolume * 100), n.Muted);
        if (at == last) return;
        last = at;
        if (!Ours) Say();
    }

    void Say()
    {
        if (queued) return; // the newest value is read when its turn comes
        queued = true;
        ui.BeginInvoke(() => { queued = false; Volume?.Invoke(last.Item1, last.Item2); });
    }

    bool Hit(int key)
    {
        var s = GetAsyncKeyState(key); var down = s < 0; var was = held.GetValueOrDefault(key); held[key] = down;
        return !was && (down || (s & 1) != 0); // the low bit: pressed and let go since the last look
    }
    static bool Down(int key) => GetAsyncKeyState(key) < 0;

    void Keys()
    {
        if (Hit(0x2C)) Shot = DateTime.UtcNow;
        var v = Hit(0x56); var insert = Hit(0x2D);
        if (v && Down(0x11) && !Down(0x12) || insert && Down(0x10)) ui.BeginInvoke(() => Pasted?.Invoke());
        // At either end of the scale the volume no longer changes, but the key was pressed.
        if (Hit(0xAF) | Hit(0xAE)) { if (last.Item1 is 0 or 100) Say(); }
    }
}
