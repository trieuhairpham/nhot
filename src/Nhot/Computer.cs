using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Nhot.Core;

namespace Nhot;

/// <summary>The parts of this computer. Read once: they do not change while it is on.</summary>
static class Computer
{
    static Task<List<Specs.Line>>? read;
    /// <summary>Null as long as it is still being read.</summary>
    public static List<Specs.Line>? Parts { get { read ??= Task.Run(Read); return read.IsCompletedSuccessfully ? read.Result : null; } }

    static List<Dictionary<string, object?>> Ask(string query, string scope = @"root\cimv2")
    {
        try
        {
            using var s = new ManagementObjectSearcher(scope, query); using var all = s.Get();
            return [.. all.Cast<ManagementBaseObject>().Select(o => { using (o) return o.Properties.Cast<PropertyData>().ToDictionary(p => p.Name, p => (object?)p.Value); })];
        }
        catch (Exception e) when (e is ManagementException or COMException or UnauthorizedAccessException or InvalidOperationException) { return []; }
    }
    static string S(Dictionary<string, object?> o, string k) => Specs.Clean(o.GetValueOrDefault(k)?.ToString());
    static ulong N(Dictionary<string, object?> o, string k) => ulong.TryParse(o.GetValueOrDefault(k)?.ToString(), out var v) ? v : 0;
    static string Join(string with, params string[] a) => string.Join(with, a.Where(x => x.Length > 0));

    static List<Specs.Line> Read()
    {
        var l = new List<Specs.Line>();
        foreach (var c in Ask("SELECT Name, Manufacturer, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed FROM Win32_Processor"))
        {
            var mhz = N(c, "MaxClockSpeed");
            l.Add(new("cpu", S(c, "Name"), Join(" · ", Specs.Vendor(S(c, "Manufacturer")), N(c, "NumberOfCores") is > 0 and var n ? $"{n} nhân, {N(c, "NumberOfLogicalProcessors")} luồng" : "", mhz > 0 ? (mhz / 1000.0).ToString("0.0", System.Globalization.CultureInfo.GetCultureInfo("vi-VN")) + " GHz" : "")));
        }
        l.AddRange(Specs.Ram([.. Ask("SELECT * FROM Win32_PhysicalMemory").Select(m => new Specs.Stick(N(m, "Capacity"), (int)N(m, "SMBIOSMemoryType"), (int)(N(m, "ConfiguredClockSpeed") is > 0 and var v ? v : N(m, "Speed")), S(m, "Manufacturer"), S(m, "PartNumber")))]));
        foreach (var g in Ask("SELECT Name, PNPDeviceID, CurrentHorizontalResolution, CurrentVerticalResolution, CurrentRefreshRate FROM Win32_VideoController").Where(g => S(g, "PNPDeviceID").StartsWith("PCI")))
            l.Add(new("gpu", S(g, "Name"), Join(" · ", Video(S(g, "Name")), N(g, "CurrentHorizontalResolution") is > 0 and var w ? $"{w} × {N(g, "CurrentVerticalResolution")}, {N(g, "CurrentRefreshRate")} Hz" : "")));
        foreach (var b in Ask("SELECT Manufacturer, Product FROM Win32_BaseBoard")) if (S(b, "Product") is { Length: > 0 } name) l.Add(new("board", name, Join(" · ", "Mainboard", S(b, "Manufacturer"))));
        foreach (var d in Ask("SELECT FriendlyName, MediaType, BusType, Size FROM MSFT_PhysicalDisk", @"root\Microsoft\Windows\Storage"))
            l.Add(new("disk", S(d, "FriendlyName"), Join(" · ", N(d, "BusType") == 17 ? "SSD NVMe" : N(d, "BusType") == 7 ? "Ổ USB" : N(d, "MediaType") switch { 4 => "SSD", 3 => "HDD", _ => "Ổ đĩa" }, Specs.Size(N(d, "Size")))));
        foreach (var o in Ask("SELECT Caption, BuildNumber, OSArchitecture FROM Win32_OperatingSystem"))
            l.Add(new("monitor", S(o, "Caption").Replace("Microsoft ", ""), Join(" · ", (Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "DisplayVersion", "") as string) ?? "", "bản dựng " + S(o, "BuildNumber"), S(o, "OSArchitecture"))));
        return [.. l.Where(x => x.Title.Length > 0)];
    }

    /// <summary>The usual question stops counting at 4 GB, so the driver's own note is read.</summary>
    static string Video(string name)
    {
        try
        {
            using var all = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            foreach (var k in all?.GetSubKeyNames().Where(k => k.Length == 4 && k.All(char.IsDigit)) ?? [])
            {
                using var one = all!.OpenSubKey(k);
                if (Specs.Clean(one?.GetValue("DriverDesc") as string) == name && one!.GetValue("HardwareInformation.qwMemorySize") is long b and > 0) return $"{b / (double)(1L << 30):0.#} GB VRAM";
            }
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException) { }
        return "";
    }
}

/// <summary>Windows' own pop-ups in the corner, off for the apps whose messages Nhot shows. What was changed is noted, to be put back.</summary>
static class Banners
{
    const string Of = @"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings\", Noted = @"Software\Nhot\Banners";
    public static void Hide(string app)
    {
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(Of + app);
            if (k.GetValue("ShowBanner") is int v && v == 0) return; // off already, and not by us
            using var n = Registry.CurrentUser.CreateSubKey(Noted); n.SetValue(app, 1);
            k.SetValue("ShowBanner", 0, RegistryValueKind.DWord);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException) { }
    }
    public static void Restore()
    {
        try
        {
            using (var n = Registry.CurrentUser.OpenSubKey(Noted))
                foreach (var app in n?.GetValueNames() ?? []) { using var k = Registry.CurrentUser.OpenSubKey(Of + app, true); k?.DeleteValue("ShowBanner", false); }
            Registry.CurrentUser.DeleteSubKeyTree(Noted, false);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException) { }
    }
}
