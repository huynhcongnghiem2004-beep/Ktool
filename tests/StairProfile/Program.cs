using System;
using System.Linq;
using SDK_HD.Dim;

internal static class Program
{
    static void Main()
    {
        foreach (var rise in new[] { 3770.0 / 23, 3600.0 / 19 })
        foreach (var offset in new[] { -850.0, 0.0, 8270.0 })
        foreach (var ends in new[] {
            new double[] { 250, 500, 750, 1000 },
            new double[] { 900, 900, 1150, 1400, 1650, 1900, 2800, 2800 },
            new double[] { 250, 500, 750, 1650, 1650 } })
        {
            var levels = ends.Select((x, i) => offset + (i + 1) * rise - 50).ToArray();
            var p = new StairSlabProfile(ends, levels, rise / 250, 2);
            for (int i = 0; i < ends.Length; i++)
                if (p.Height(ends[i]) > levels[i] + 1e-6) throw new Exception("Cut through tread");
            if (Math.Abs(p.VerticalDepth(100) * Math.Cos(Math.Atan(rise / 250)) - 100) > 1e-6)
                throw new Exception("Thickness");
            if (p.Height(0) != levels[0] || p.Height(ends.Last()) <= levels[0]) throw new Exception("Slope");
        }
        try
        {
            new StairSlabProfile(new double[] { 250, 500, 750, 500 }, new double[] { 160, 320, 480, 640 }, .64, 2);
            throw new Exception("Accepted reversing run");
        }
        catch (InvalidOperationException) { }
        Console.WriteLine("PASS: 18 profiles and reverse-run rejection");
    }
}
