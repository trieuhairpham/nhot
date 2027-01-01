using Microsoft.Win32;
using Windows.Devices.Radios;

namespace Nhot;

/// <summary>Bluetooth, and everything that sends at once. Windows lets no app press its own airplane switch, so ours turns off
/// each radio (Wi-Fi, Bluetooth, mobile) and later turns on again those that were on. A network cable is left alone.</summary>
static class Radios
{
    static IReadOnlyList<Radio> all = [];
    static List<RadioKind>? before; // what was on when we turned everything off

    /// <summary>Null where the computer has none.</summary>
    public static object Now => new { air = all.Count == 0 ? (bool?)null : Airplane, bt = all.FirstOrDefault(r => r.Kind == RadioKind.Bluetooth) is { } b ? b.State == RadioState.On : (bool?)null };

    static bool Airplane
    {
        get
        {
            var others = all.Where(r => r.Kind != RadioKind.Bluetooth).ToList();
            return (before != null || Windows) && (others.Count > 0 ? others : all).All(r => r.State != RadioState.On);
        }
    }
    /// <summary>Windows' own switch is on.</summary>
    static bool Windows { get { try { return Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\RadioManagement\SystemRadioState", "", 0) is 1; } catch (Exception e) when (e is System.Security.SecurityException or System.IO.IOException) { return false; } } }

    public static async Task Look()
    {
        try { all = [.. (await Radio.GetRadiosAsync()).Where(r => r.Kind != RadioKind.FM)]; }
        catch (Exception) { all = []; } // no radio service on this computer
    }

    /// <summary>False when Windows does not allow it, or there is nothing to turn.</summary>
    public static async Task<bool> FlipBluetooth()
    {
        try
        {
            if (await Radio.RequestAccessAsync() != RadioAccessStatus.Allowed) return false;
            await Look();
            return all.FirstOrDefault(r => r.Kind == RadioKind.Bluetooth) is { } b && await Set(b, b.State != RadioState.On);
        }
        catch (Exception) { return false; }
    }

    public static async Task<bool> FlipAirplane()
    {
        try
        {
            if (await Radio.RequestAccessAsync() != RadioAccessStatus.Allowed) return false;
            await Look();
            if (all.Count == 0) return false;
            var good = true;
            if (Airplane)
            {
                var back = before is { Count: > 0 } ? before : null; before = null;
                foreach (var r in all) if (back == null || back.Contains(r.Kind)) good &= await Set(r, true);
            }
            else
            {
                before = [.. all.Where(r => r.State == RadioState.On).Select(r => r.Kind)];
                foreach (var r in all) if (r.State == RadioState.On) good &= await Set(r, false);
            }
            return good;
        }
        catch (Exception) { return false; }
    }

    static async Task<bool> Set(Radio r, bool on) => await r.SetStateAsync(on ? RadioState.On : RadioState.Off) == RadioAccessStatus.Allowed;
}
