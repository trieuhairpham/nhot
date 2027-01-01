namespace Nhot;

/// <summary>A value on a spring: it sets off gently, arrives gently, and can be sent elsewhere on the way.</summary>
sealed class Spring(double at, double stiff, double damp)
{
    public double X = at, To = at; double v;
    /// <summary>Close enough to where it goes, and slow enough, that nobody sees the rest.</summary>
    public bool Near(double to, double by) => Math.Abs(X - to) < by && Math.Abs(v) < by * 12;
    public bool Busy => X != To || v != 0;
    public bool Step(double dt, bool still)
    {
        if (!Busy) return false;
        if (still) { X = To; v = 0; return true; }
        for (var n = (int)Math.Ceiling(dt / 0.004); n > 0; n--) { var h = Math.Min(dt, 0.004); dt -= h; v += ((To - X) * stiff - v * 2 * damp * Math.Sqrt(stiff)) * h; X += v * h; }
        var size = Math.Max(1, Math.Abs(To));
        if (Math.Abs(To - X) < 0.001 * Math.Min(size, 50) && Math.Abs(v) < 0.01 * Math.Min(size, 50)) { X = To; v = 0; }
        return true;
    }
}
