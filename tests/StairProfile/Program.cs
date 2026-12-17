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
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        var rows = new System.Collections.Generic.List<StairSlabMeasure> {
            new StairSlabMeasure("Upper", 2500, 3789.524, .492367),
            new StairSlabMeasure("Lower", -125.718, 2600, .2)
        };
        var report = StairSlabMeasure.Summary(rows, 4000);
        if (!report.Contains("0.692367") || !report.Contains("-125.72") ||
            !report.Contains("thấp hơn đỉnh Stair 210.48") ||
            !StairSlabMeasure.Summary(rows, 3789.524).Contains("ngang") ||
            !StairSlabMeasure.Summary(rows, 3700).Contains("cao hơn đỉnh Stair 89.52"))
            throw new Exception(report);
        Console.WriteLine("PASS: 18 profiles, reverse-run rejection and slab measurements");
    }
}
