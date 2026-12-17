using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

namespace SDK_HD.Dim
{
    internal static class StairSlabFromTreads
    {
        private const double Mm = 1.0 / 304.8;

        internal static Solid Build(Element part, double thickness, double clearance, ElementId material, bool includeLanding = true)
        {
            var bodies = StairSlabNativeSoffit.Solids(part.get_Geometry(new Options { DetailLevel = ViewDetailLevel.Fine })).ToList();
            var faces = bodies.SelectMany(s => s.Faces.Cast<Face>()).OfType<PlanarFace>()
                .Where(f => f.FaceNormal.Z > .99999 && f.Area > .01).ToList();
            var opts = new SolidOptions(material, ElementId.InvalidElementId);
            if (part is StairsLanding landing)
            {
                var top = faces.OrderByDescending(f => f.Area).FirstOrDefault()
                    ?? throw new InvalidOperationException("Không đọc được mặt chiếu nghỉ.");
                var move = Transform.CreateTranslation(-XYZ.BasisZ * clearance);
                // Finish nosings project beyond the structural joint. Preserve
                // holes and curved outlines on the original face-based path.
                var boundaryEdges = landing.GetFootprintBoundary().ToList();
                if (top.GetEdgesAsCurveLoops().Count == 1 && boundaryEdges.Count >= 3 &&
                    boundaryEdges.All(e => e is Line))
                {
                    var footprint = CurveLoop.Create(boundaryEdges);
                    var offset = top.Origin.Z - clearance - boundaryEdges[0].GetEndPoint(0).Z;
                    return GeometryCreationUtilities.CreateExtrusionGeometry(
                        new[] { CurveLoop.CreateViaTransform(footprint, Transform.CreateTranslation(XYZ.BasisZ * offset)) },
                        -XYZ.BasisZ, thickness, opts);
                }
                return GeometryCreationUtilities.CreateExtrusionGeometry(
                    top.GetEdgesAsCurveLoops().Select(c => CurveLoop.CreateViaTransform(c, move)).ToList(),
                    -XYZ.BasisZ, thickness, opts);
            }

            var run = (StairsRun)part;
            var stair = run.GetStairs();
            var body = bodies.OrderByDescending(s => s.Volume).FirstOrDefault();
            if (body != null && part.Document.GetElement(stair.GetTypeId()) is StairsType type &&
                type.ConstructionMethod == StairsConstructionMethod.CastInPlace &&
                body.Faces.OfType<RuledFace>().Any(f =>
                {
                    var bounds = f.GetBoundingBox();
                    return f.ComputeNormal((bounds.Min + bounds.Max) * .5).Z < -.01;
                }))
                return StairUFlight.FromSoffit(run, body, thickness, clearance, opts);
            var path = run.GetStairsPath().OfType<Line>().OrderByDescending(l => l.Length).FirstOrDefault()
                ?? throw new InvalidOperationException("Không có đoạn đường đi thẳng.");
            var axis = new XYZ(path.Direction.X, path.Direction.Y, 0).Normalize();
            var boundary = run.GetFootprintBoundary().ToList();
            var outline = CurveLoop.Create(boundary);
            var vertices = boundary.SelectMany(c => c.Tessellate()).ToList();
            var origin = vertices[0];
            var depth = stair.ActualTreadDepth;
            var rise = stair.ActualRiserHeight;
            if (depth <= 0 || rise <= 0) throw new InvalidOperationException("Thiếu kích thước bậc.");

            // Prefer the highest exposed face at each riser, not the hidden
            // substrate below a separate tread finish or a thin nosing strip.
            var candidates = faces.Where(f => f.Area >= run.ActualRunWidth * depth * .3)
                .OrderByDescending(f => f.Origin.Z).ToList();
            var steps = new List<PlanarFace>();
            foreach (var f in candidates)
                if (steps.Count == 0 || steps.Last().Origin.Z - f.Origin.Z > rise * .55) steps.Add(f);
            steps.Reverse();
            if (steps.Count < 2) throw new InvalidOperationException("Cần ít nhất hai mặt bậc đọc được.");
            var points = steps.Select(f => f.Triangulate().Vertices.ToList()).ToList();
            var paths = run.GetStairsPath().ToList();
            if (paths.Count == 3 && paths.All(c => c is Line) &&
                ((Line)paths[0]).Direction.DotProduct(((Line)paths[2]).Direction) < -.999999)
                return StairUFlight.Build(run, points, thickness, clearance, opts);
            if (points.First().Average(v => v.DotProduct(axis)) > points.Last().Average(v => v.DotProduct(axis)))
                axis = -axis;
            var side = XYZ.BasisZ.CrossProduct(axis);
            double X(XYZ v) => (v - origin).DotProduct(axis);
            double Y(XYZ v) => (v - origin).DotProduct(side);
            var profile = new StairSlabProfile(points.Select(p => p.Max(X)).ToList(),
                steps.Select(f => f.Origin.Z - clearance).ToList(), rise / depth, 2 * Mm);

            // Extrude a longitudinal section then trim it to the native plan outline.
            // The two breakpoints of the soffit are offset independently to keep
            // the specified thickness perpendicular to the inclined segment.
            double left = vertices.Min(X) - Mm * 10, right = vertices.Max(X) + Mm * 10;
            double front = vertices.Min(Y) - Mm * 10, back = vertices.Max(Y) + Mm * 10;
            double drop = profile.VerticalDepth(thickness);
            double lower = profile.Lower;
            if (includeLanding && paths.Count == 1)
            {
                // At the foot of an outgoing flight the landing, not the first
                // tread, is the level at which the inclined planes terminate.
                double foot = vertices.Min(X);
                foreach (var id in stair.GetStairsLandings())
                {
                    var pad = (StairsLanding)part.Document.GetElement(id);
                    if (!pad.GetFootprintBoundary().OfType<Line>().Any(e =>
                        Math.Abs(X(e.GetEndPoint(0)) - foot) < Mm &&
                        Math.Abs(X(e.GetEndPoint(1)) - foot) < Mm &&
                        Math.Min(Math.Max(Y(e.GetEndPoint(0)), Y(e.GetEndPoint(1))), vertices.Max(Y)) -
                        Math.Max(Math.Min(Y(e.GetEndPoint(0)), Y(e.GetEndPoint(1))), vertices.Min(Y)) > thickness))
                        continue;
                    var padTop = StairSlabNativeSoffit.Solids(pad.get_Geometry(
                        new Options { DetailLevel = ViewDetailLevel.Fine }))
                        .SelectMany(s => s.Faces.OfType<PlanarFace>())
                        .Where(f => f.FaceNormal.Z > .99999 && f.Area > .01)
                        .OrderByDescending(f => f.Area).FirstOrDefault();
                    if (padTop == null) continue;
                    double level = padTop.Origin.Z - clearance;
                    if (Math.Abs(profile.Lower - level - rise) < rise * .25)
                        lower = level;
                }
            }
            List<XYZ> Surface(double floorDrop, double inclineDrop)
            {
                double intercept = profile.Intercept - inclineDrop;
                double low = lower - floorDrop, high = profile.Upper - floorDrop;
                var stations = new List<double> { left, right };
                foreach (double x in new[] { (low - intercept) / profile.Slope, (high - intercept) / profile.Slope })
                    if (x > left + Mm && x < right - Mm) stations.Add(x);
                return stations.OrderBy(x => x).Select(x => origin + axis * x + side * front +
                    XYZ.BasisZ * (Math.Max(low, Math.Min(high, profile.Slope * x + intercept)) - origin.Z)).ToList();
            }
            var polygon = Surface(0, 0).Concat(Surface(thickness, drop).AsEnumerable().Reverse()).ToList();
            var section = new CurveLoop();
            for (int i = 0; i < polygon.Count; i++)
                section.Append(Line.CreateBound(polygon[i], polygon[(i + 1) % polygon.Count]));
            var slab = GeometryCreationUtilities.CreateExtrusionGeometry(new[] { section }, side, back - front, opts);
            double bottom = lower - drop - 1;
            var baseLoop = CurveLoop.CreateViaTransform(outline, Transform.CreateTranslation(XYZ.BasisZ * (bottom - origin.Z)));
            var prism = GeometryCreationUtilities.CreateExtrusionGeometry(new[] { baseLoop }, XYZ.BasisZ, profile.Upper - bottom + 1, opts);
            var result = BooleanOperationsUtils.ExecuteBooleanOperation(slab, prism, BooleanOperationsType.Intersect);
            if (result.Volume <= 1e-8 || SolidUtils.SplitVolumes(result).Count != 1)
                throw new InvalidOperationException("Không tạo được bản liên tục trong biên vế.");
            return result;
        }
    }
}
