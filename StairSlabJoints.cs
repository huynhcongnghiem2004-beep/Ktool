using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace SDK_HD.Dim
{
    internal static class StairSlabJoints
    {
        private const double Tol = 0.1 / 304.8;

        // Compare the original end faces, not the returns added at earlier joints.
        internal static void Connect(List<StairSolidItem> items, double thickness, double rise, ElementId material)
        {
            var source = items.ToArray();
            var opts = new SolidOptions(material, ElementId.InvalidElementId);
            for (int i = 0; i < source.Length; i++)
            {
                if (!source[i].Key.StartsWith("RUN|", StringComparison.Ordinal)) continue;
                for (int j = 0; j < source.Length; j++)
                {
                    if (!source[j].Key.StartsWith("LANDING|", StringComparison.Ordinal)) continue;
                    foreach (var end in Sides(source[i].Geometry))
                    foreach (var edge in Sides(source[j].Geometry))
                    {
                        var n = end.FaceNormal;
                        if (n.DotProduct(edge.FaceNormal) > -0.99999999 ||
                            Math.Abs((edge.Origin - end.Origin).DotProduct(n)) > Tol) continue;
                        var axis = XYZ.BasisZ.CrossProduct(n);
                        var a = end.Triangulate().Vertices;
                        var b = edge.Triangulate().Vertices;
                        double U(XYZ p) => p.DotProduct(axis);
                        double start = Math.Max(a.Min(U), b.Min(U));
                        double stop = Math.Min(a.Max(U), b.Max(U));
                        if (stop - start < thickness) continue;
                        double runTop = a.Max(p => p.Z), padTop = b.Max(p => p.Z);
                        double diff = Math.Abs(runTop - padTop);
                        if (diff < Tol || diff > 1.5 * rise) continue;
                        // Only bridge rectangular ends, never a sloping side.
                        double runBottom = a.Min(p => p.Z);
                        if (Math.Abs(end.Area - (a.Max(U) - a.Min(U)) * (runTop - runBottom)) > Tol * thickness)
                            continue;
                        double padBottom = b.Min(p => p.Z);
                        if (runTop > padTop)
                        {
                            Union(items[i].Geometry, items[j].Geometry);
                            continue;
                        }
                        // Continue the actual soffit plane under the landing until
                        // it intersects the horizontal underside. No vertical web.
                        var p0 = n * n.DotProduct(end.Origin) + axis * start + XYZ.BasisZ * runBottom;
                        var slope = source[i].Geometry.Faces.OfType<PlanarFace>().FirstOrDefault(f =>
                            f.FaceNormal.Z < -.01 && f.FaceNormal.DotProduct(n) > .01 &&
                            Math.Abs(f.FaceNormal.DotProduct(axis)) < 1e-7 &&
                            Math.Abs((p0 - f.Origin).DotProduct(f.FaceNormal)) < Tol);
                        if (slope == null || padBottom <= runBottom + Tol)
                        {
                            Union(items[i].Geometry, items[j].Geometry);
                            continue;
                        }
                        double height = padBottom - runBottom;
                        double length = -height * slope.FaceNormal.Z / slope.FaceNormal.DotProduct(n);
                        var p1 = p0 + XYZ.BasisZ * height;
                        var p2 = p1 + n * length;
                        var loop = new CurveLoop();
                        loop.Append(Line.CreateBound(p0, p1));
                        loop.Append(Line.CreateBound(p1, p2));
                        loop.Append(Line.CreateBound(p2, p0));
                        var extension = GeometryCreationUtilities.CreateExtrusionGeometry(
                            new[] { loop }, axis, stop - start, opts);
                        // The entire extension must sit beneath the landing, not
                        // project through a notch or out of a short landing.
                        var far = axis * (stop - start);
                        var footprint = CurveLoop.Create(new Curve[] {
                            Line.CreateBound(p1, p2), Line.CreateBound(p2, p2 + far),
                            Line.CreateBound(p2 + far, p1 + far), Line.CreateBound(p1 + far, p1) });
                        var probe = GeometryCreationUtilities.CreateExtrusionGeometry(
                            new[] { footprint }, XYZ.BasisZ, thickness);
                        var contact = BooleanOperationsUtils.ExecuteBooleanOperation(
                            probe, source[j].Geometry, BooleanOperationsType.Intersect);
                        if (Math.Abs(contact.Volume - probe.Volume) > 1e-6)
                            throw new InvalidOperationException("Chiếu nghỉ không đủ chỗ để kéo dài bản dốc.");
                        var joined = Union(items[i].Geometry, extension);
                        Union(joined, items[j].Geometry);
                        items[i] = new StairSolidItem(source[i].Key, joined);
                    }
                }
            }
        }

        private static IEnumerable<PlanarFace> Sides(Solid s) =>
            s.Faces.OfType<PlanarFace>().Where(f => Math.Abs(f.FaceNormal.Z) < 1e-9);

        private static Solid Union(Solid a, Solid b)
        {
            var result = BooleanOperationsUtils.ExecuteBooleanOperation(a, b, BooleanOperationsType.Union);
            if (SolidUtils.SplitVolumes(result).Count != 1)
                throw new InvalidOperationException("Không nối kín được bản vế với chiếu nghỉ.");
            return result;
        }
    }
}
