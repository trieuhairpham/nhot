namespace Nhot.Core;

/// <summary>What the parts of a computer say of themselves, put in words. A part that says nothing is left out, never guessed.</summary>
public static class Specs
{
    public sealed record Line(string Icon, string Title, string Text);
    public sealed record Stick(ulong Bytes, int Type, int Speed, string Maker, string Part);

    static readonly string[] Empty = ["unknown", "undefined", "to be filled by o.e.m.", "default string", "system manufacturer", "system product name", "not specified", "none", "n/a", "o.e.m.", "oem", "0000", "(standard disk drives)"];
    public static string Clean(string? s)
    {
        var t = string.Join(' ', (s ?? "").Replace("(R)", "", StringComparison.OrdinalIgnoreCase).Replace("(TM)", "", StringComparison.OrdinalIgnoreCase).Split([' ', '\0'], StringSplitOptions.RemoveEmptyEntries));
        return Empty.Contains(t.ToLowerInvariant()) ? "" : t;
    }

    public static string Ddr(int type) => type switch { 20 => "DDR", 21 => "DDR2", 24 => "DDR3", 26 => "DDR4", 27 => "LPDDR", 28 => "LPDDR2", 29 => "LPDDR3", 30 => "LPDDR4", 34 => "DDR5", 35 => "LPDDR5", _ => "" };

    /// <summary>Many boards give the number of the maker instead of its name.</summary>
    public static string RamMaker(string? s)
    {
        var t = Clean(s); var key = t.ToUpperInvariant().Replace("0X", "");
        foreach (var (id, name) in new[] { ("04CD", "G.Skill"), ("80CE", "Samsung"), ("CE00", "Samsung"), ("80AD", "SK hynix"), ("AD00", "SK hynix"), ("859B", "Crucial"), ("0198", "Kingston"), ("9801", "Kingston"), ("802C", "Micron"), ("2C00", "Micron"), ("029E", "Corsair"), ("04CB", "ADATA"), ("04EF", "TeamGroup"), ("0B85", "Apacer"), ("017A", "Apacer") })
            if (key.StartsWith(id)) return name;
        return key.Length >= 4 && key.All(Uri.IsHexDigit) ? "" : t; // a number nobody here knows
    }

    public static string Vendor(string? s) => Clean(s) switch { "GenuineIntel" => "Intel", "AuthenticAMD" => "AMD", var x => x };

    public static string Size(ulong bytes)
    {
        var g = bytes / 1e9;
        return g >= 1000 ? (g / 1000).ToString("0.#", System.Globalization.CultureInfo.GetCultureInfo("vi-VN")) + " TB" : g.ToString("0") + " GB";
    }

    public static List<Line> Ram(IReadOnlyList<Stick> sticks)
    {
        if (sticks.Count == 0) return [];
        static string Gb(ulong b) => $"{b / (double)(1UL << 30):0.#} GB";
        string Join(params string[] a) => string.Join(" · ", a.Where(x => x.Length > 0));
        var type = sticks.Select(s => Ddr(s.Type)).FirstOrDefault(x => x.Length > 0) ?? "";
        var total = Gb(sticks.Aggregate(0UL, (a, s) => a + s.Bytes));
        var speed = sticks.Min(s => s.Speed);
        var kinds = sticks.GroupBy(s => (s.Bytes, Maker: RamMaker(s.Maker), Part: Clean(s.Part)))
            .Select(g => Join($"{g.Count()} thanh {Gb(g.Key.Bytes)}", string.Join(' ', new[] { g.Key.Maker, g.Key.Part }.Where(x => x.Length > 0))));
        return [new("memory", ("RAM " + total + " " + type).TrimEnd(), string.Join("\n", new[] { speed > 0 ? speed + " MT/s" : "" }.Concat(kinds).Where(x => x.Length > 0)))];
    }
}
