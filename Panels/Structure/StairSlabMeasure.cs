using System;
using System.Collections.Generic;
using System.Linq;

namespace SDK_HD.Dim
{
    internal sealed class StairSlabMeasure
    {
        private readonly string name;
        private readonly double maxMm, volumeM3;
        internal double MinMm { get; }

        internal StairSlabMeasure(string name, double minMm, double maxMm, double volumeM3)
        {
            this.name = name;
            MinMm = minMm;
            this.maxMm = maxMm;
            this.volumeM3 = volumeM3;
        }

        public override string ToString() =>
            $"{name}: Z {MinMm:F2} đến {maxMm:F2} mm • {volumeM3:F6} m³";

        internal static string Summary(List<StairSlabMeasure> rows, double topMm)
        {
            double highest = rows.Max(r => r.maxMm);
            double delta = highest - topMm;
            string relation = Math.Abs(delta) < .005 ? "ngang đỉnh Stair" :
                $"{(delta < 0 ? "thấp hơn" : "cao hơn")} đỉnh Stair {Math.Abs(delta):F2} mm";
            return $"{rows.Count} cấu kiện • Tổng thể tích riêng lẻ: {rows.Sum(r => r.volumeM3):F6} m³\n" +
                $"Z nội bộ: {rows.Min(r => r.MinMm):F2} đến {highest:F2} mm\n" +
                $"Đỉnh Stair: {topMm:F2} mm • Điểm cao nhất của bản {relation}.";
        }
    }
}
