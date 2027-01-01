namespace Nhot.Core;

/// <summary>Two deep colours from a cover: dark enough for white text, in the hue that stands out.</summary>
public static class CoverColors
{
    /// <param name="bgra">Pixels, four bytes each. A small copy of the cover is plenty.</param>
    public static (string, string) From(byte[] bgra)
    {
        var weight = new double[12]; var hue = new double[12]; var sat = new double[12];
        for (var i = 0; i + 3 < bgra.Length; i += 4)
        {
            var (h, s, l) = Hsl(bgra[i + 2] / 255.0, bgra[i + 1] / 255.0, bgra[i] / 255.0);
            var w = s * (1 - Math.Abs(2 * l - 1)) + 0.0001;
            var k = (int)(h / 30) % 12;
            weight[k] += w; hue[k] += h * w; sat[k] += s * w;
        }
        var best = Array.IndexOf(weight, weight.Max());
        var total = bgra.Length / 4.0;
        if (weight[best] / total < 0.004) // a cover in black and white: grey, lighter under a light one
        {
            double sum = 0; for (var i = 0; i + 3 < bgra.Length; i += 4) sum += (bgra[i] + bgra[i + 1] + bgra[i + 2]) / 765.0;
            var l = 0.16 + 0.18 * sum / total; return (Hex(0, 0, l), Hex(0, 0, l * 0.42));
        }
        var (H, S) = (hue[best] / weight[best], Math.Clamp(sat[best] / weight[best], 0.25, 0.68));
        // Yellow and green look lighter than they measure.
        var light = H is > 40 and < 190 ? 0.27 : 0.36;
        return (Hex(H, S, light), Hex((H + 350) % 360, S * 0.9, light * 0.42));
    }

    /// <summary>The cover as a background: blurred until only its light is left, a little stronger in colour, and never too light for white text.</summary>
    public static byte[] Soften(byte[] bgra, int w, int h)
    {
        var c = new double[w * h * 3];
        for (var i = 0; i < w * h; i++) for (var k = 0; k < 3; k++) c[i * 3 + k] = bgra[i * 4 + k];
        var r = Math.Max(1, w / 11);
        for (var pass = 0; pass < 3; pass++) { c = Smear(c, w, h, r, 1, 0); c = Smear(c, w, h, r, 0, 1); }
        var got = new byte[w * h * 4];
        for (var i = 0; i < w * h; i++)
        {
            var light = 0.11 * c[i * 3] + 0.59 * c[i * 3 + 1] + 0.3 * c[i * 3 + 2];
            // Dark places stay as they are, light ones are held back more and more.
            var down = 0.8 / (1 + light / 150);
            for (var k = 0; k < 3; k++) got[i * 4 + k] = (byte)Math.Clamp((light + (c[i * 3 + k] - light) * 1.35) * down + 6, 0, 255);
            got[i * 4 + 3] = 255;
        }
        return got;
    }

    static double[] Smear(double[] c, int w, int h, int r, int dx, int dy)
    {
        var to = new double[c.Length];
        for (var y = 0; y < h; y++) for (var x = 0; x < w; x++) for (var k = 0; k < 3; k++)
        {
            double sum = 0;
            for (var d = -r; d <= r; d++) sum += c[(Math.Clamp(y + d * dy, 0, h - 1) * w + Math.Clamp(x + d * dx, 0, w - 1)) * 3 + k];
            to[(y * w + x) * 3 + k] = sum / (2 * r + 1);
        }
        return to;
    }

    static (double, double, double) Hsl(double r, double g, double b)
    {
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min, l = (max + min) / 2;
        if (d < 1e-6) return (0, 0, l);
        var h = max == r ? (g - b) / d + 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        return (h % 6 * 60, d / (1 - Math.Abs(2 * l - 1)), l);
    }

    static string Hex(double h, double s, double l)
    {
        double a = s * Math.Min(l, 1 - l);
        int F(double n) { var k = (n + h / 30) % 12; return (int)Math.Round(255 * (l - a * Math.Max(-1, Math.Min(k - 3, Math.Min(9 - k, 1))))); }
        return $"#{F(0):X2}{F(8):X2}{F(4):X2}";
    }
}
