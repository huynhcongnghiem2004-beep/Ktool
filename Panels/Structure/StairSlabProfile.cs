using System;
using System.Collections.Generic;
using System.Linq;

namespace SDK_HD.Dim
{
    // Coordinates are measured along the dominant flight axis, in model units.
    internal sealed class StairSlabProfile
    {
        internal readonly double Slope, Intercept, Lower, Upper;
        internal double Height(double x) => Math.Max(Lower, Math.Min(Upper, Slope * x + Intercept));
        internal double VerticalDepth(double normalDepth) => normalDepth * Math.Sqrt(1 + Slope * Slope);

        internal StairSlabProfile(IList<double> ends, IList<double> levels, double pitch, double tolerance)
        {
            if (ends.Count < 2 || levels.Count != ends.Count || !(pitch > 0))
                throw new InvalidOperationException("Không đủ mặt bậc để xác định độ dốc.");
            Slope = pitch;
            Lower = levels[0];
            Upper = levels[levels.Count - 1];
            // Repeated intercepts identify the straight steps. Wide triangular end
            // treads share a station and must not drag the whole flight down.
            var offsets = ends.Select((x, i) => levels[i] - pitch * x).ToArray();
            var best = offsets.OrderByDescending(a => offsets.Count(b => Math.Abs(a - b) <= tolerance)).First();
            var regular = Enumerable.Range(0, ends.Count).Where(i => Math.Abs(offsets[i] - best) <= tolerance).ToList();
            if (regular.Count < 2 || regular.Last() - regular.First() + 1 != regular.Count)
                throw new InvalidOperationException("Không xác định được một dãy bậc thẳng liên tục.");
            // Two winders can end at the same projected station. Let the
            // lower one govern the start instead of cutting through its tread.
            Intercept = offsets.Take(regular.Last() + 1).Min();
            if (best - Intercept > pitch * tolerance + (levels[1] - levels[0]) * 2.1)
                throw new InvalidOperationException("Góc đầu vế quá dài để dùng một mặt dốc.");
            for (int i = 0; i < ends.Count; i++)
            {
                if (i > 0 && (levels[i] <= levels[i - 1] || ends[i] < ends[i - 1] - tolerance))
                    throw new InvalidOperationException("Vế đổi hướng vượt phạm vi bậc quạt đầu/cuối.");
                if (levels[i] + tolerance >= Slope * ends[i] + Intercept) continue;
                Upper = Math.Min(Upper, levels[i]);
            }
            if (Upper <= Lower) throw new InvalidOperationException("Không đủ chiều cao để dựng bản nghiêng.");
        }
    }
}
