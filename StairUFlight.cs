using System;
using System.Linq;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

namespace SDK_HD.Dim
{
    internal static class StairUFlight
    {
        // Use the three actual inclined soffit planes, not the twisted faces
        // of the winders. Each incoming plane ends in a horizontal landing.
        internal static Solid FromSoffit(StairsRun run, Solid body, double t, double gap, SolidOptions opts)
        {
            var path = run.GetStairsPath().ToList();
            var edges = run.GetFootprintBoundary().ToList();
            if (path.Count != 3 || path.Any(c => !(c is Line)) || edges.Count != 8 || edges.Any(c => !(c is Line)))
                throw new InvalidOperationException("Đáy xoắn cần vế chữ U ba đoạn và đường bao 8 cạnh để đặt hai chiếu nghỉ phẳng.");
            var x = ((Line)path[1]).Direction;
            var y = ((Line)path[2]).Direction;
            if (Math.Abs(x.DotProduct(y)) > 1e-6 || ((Line)path[0]).Direction.DotProduct(y) > -.999999 ||
                edges.Cast<Line>().Any(e => Math.Min(Math.Abs(e.Direction.DotProduct(x)), Math.Abs(e.Direction.DotProduct(y))) > 1e-6))
                throw new InvalidOperationException("Đường đi không phải chữ U vuông góc.");
            var p = edges.Select(e => e.GetEndPoint(0)).ToList();
            var o = x * p.Min(v => v.DotProduct(x)) + y * p.Min(v => v.DotProduct(y));
            double X(XYZ v) => (v-o).DotProduct(x);
            double Y(XYZ v) => (v-o).DotProduct(y);
            var xs = p.Select(X).OrderBy(v => v).ToArray();
            double left = xs[2], right = xs[4], length = xs[7];
            double width = p.Where(v => Math.Abs(X(v)-left)<.001).Min(Y);
            double area = length*width + left*(p.Where(v=>X(v)<left+.001).Max(Y)-width)
                + (length-right)*(p.Where(v=>X(v)>right-.001).Max(Y)-width);
            double actual = Math.Abs(edges.Sum(e => X(e.GetEndPoint(0))*Y(e.GetEndPoint(1)) -
                X(e.GetEndPoint(1))*Y(e.GetEndPoint(0))))*.5;
            if (Math.Abs(area-actual)>.0001 || width<=0 || right<=left || left<=0 || length<=right)
                throw new InvalidOperationException("Biên không khớp mặt bằng chữ U.");

            var planes = body.Faces.OfType<PlanarFace>().Where(f => f.FaceNormal.Z < -.01 && f.FaceNormal.Z > -.99999).ToList();
            PlanarFace Flight(XYZ axis)
            {
                var matches = planes.Where(f => f.FaceNormal.DotProduct(axis) > 0 &&
                    Math.Abs(f.FaceNormal.DotProduct(axis.CrossProduct(XYZ.BasisZ))) < 1e-5).ToList();
                if (matches.Count != 1) throw new InvalidOperationException("Không tách được ba mặt dốc thực của Stair.");
                return matches[0];
            }
            double Grade(PlanarFace f, XYZ axis) => -f.FaceNormal.DotProduct(axis)/f.FaceNormal.Z;
            double Z(PlanarFace f, XYZ at) => (f.Origin-at).DotProduct(f.FaceNormal)/f.FaceNormal.Z-gap;
            Solid Strip(XYZ origin, XYZ axis, XYZ across, double span, params (double u,double z)[] profile)
            {
                var pts = profile.Select(q => origin + axis*q.u + XYZ.BasisZ*q.z).ToList();
                var loop = new CurveLoop();
                for (int i=0;i<pts.Count;i++) loop.Append(Line.CreateBound(pts[i],pts[(i+1)%pts.Count]));
                return GeometryCreationUtilities.CreateExtrusionGeometry(new[]{loop},across,span,opts);
            }
            var a = Flight(-y); var b = Flight(x); var c = Flight(y);
            var va = a.Triangulate().Vertices;
            double cutA = va.Min(Y), endA = va.Max(Y), cutB = b.Triangulate().Vertices.Max(X);
            double endC = c.Triangulate().Vertices.Max(Y);
            double low = Z(a,o+y*cutA), high = Z(b,o+x*cutB);
            double start = Z(a,o+y*endA), finish = Z(c,o+y*endC);
            double joinB = Z(b,o+x*left), joinC = Z(c,o+y*width);
            if (cutA < width-.001 || cutB > right+.001 || cutB<=left+t || endC<=width+t ||
                joinB<low || joinC<high || high<=low)
                throw new InvalidOperationException("Mặt dốc không khớp phạm vi hai chiếu nghỉ.");
            double Joint(double slope) => t*slope/(Math.Sqrt(1+slope*slope)+1);
            double da = -t/a.FaceNormal.Z, db = -t/b.FaceNormal.Z, dc = -t/c.FaceNormal.Z;
            double toe = body.Faces.OfType<PlanarFace>().Where(f => f.FaceNormal.Z < -.99999 &&
                Math.Abs(f.Origin.Z-gap-start)<.001).SelectMany(f=>f.Triangulate().Vertices)
                .Where(v=>X(v)<=left+.001).Select(Y).DefaultIfEmpty(endA).Max();
            var first = new List<(double,double)> { (0,low),(cutA,low),(endA,start) };
            if (toe>endA+.001)
            {
                first.Add((toe,start)); first.Add((toe,start-t));
                first.Add((endA-Joint(Grade(a,-y)),start-t));
            }
            else first.Add((endA,start-da));
            first.Add((cutA-Joint(Grade(a,-y)),low-t)); first.Add((0,low-t));
            var one = Strip(o,y,x,left,first.ToArray());
            // The two vertical returns span the actual riser jumps. Keep
            // their thickness on the outgoing side, outside the flat pads.
            var two = Strip(o,x,y,width,(left,joinB),(cutB,high),(length,high),
                (length,high-t),(cutB+Joint(Grade(b,x)),high-t),
                (left+t,joinB+t*Grade(b,x)-db),(left+t,low-t),(left,low-t));
            var three = Strip(o+x*right,y,x,length-right,(width,joinC),(endC,finish),
                (endC,finish-dc),(width+t,joinC+t*Grade(c,y)-dc),(width+t,high-t),(width,high-t));
            var slab = BooleanOperationsUtils.ExecuteBooleanOperation(
                BooleanOperationsUtils.ExecuteBooleanOperation(one,two,BooleanOperationsType.Union),three,BooleanOperationsType.Union);
            if (SolidUtils.SplitVolumes(slab).Count!=1 || Math.Abs(slab.Volume-one.Volume-two.Volume-three.Volume)>.0001)
                throw new InvalidOperationException("Bản chiếu nghỉ chưa nối kín.");
            return slab;
        }

        // A rectangular U with two end winders in one sketched Revit run.
        // Keep the tread geometry; only the support below each turn is level.
        internal static Solid Build(StairsRun run, List<List<XYZ>> steps, double thickness, double gap, SolidOptions opts)
        {
            var path = run.GetStairsPath().OfType<Line>().ToList();
            var x = path[1].Direction;
            var y = path[2].Direction;
            var edges = run.GetFootprintBoundary().ToList();
            if (Math.Abs(x.DotProduct(y)) > 1e-6 || path[0].Direction.DotProduct(y) > -.999999 ||
                edges.Count != 8 || edges.Any(e => !(e is Line)))
                throw new InvalidOperationException("Cần biên chữ U vuông góc gồm 8 cạnh.");
            var p = edges.Select(e => e.GetEndPoint(0)).ToList();
            var o = x * p.Min(v => v.DotProduct(x)) + y * p.Min(v => v.DotProduct(y));
            double X(XYZ v) => (v-o).DotProduct(x);
            double Y(XYZ v) => (v-o).DotProduct(y);
            var xs = p.Select(X).OrderBy(v => v).ToArray();
            double left = xs[2], right = xs[4], length = xs[7];
            double width = p.Where(v => Math.Abs(X(v)-left)<.001).Min(Y);
            double entry = p.Where(v => X(v)<left+.001).Max(Y);
            double exit = p.Where(v => X(v)>right-.001).Max(Y);
            double area = length*width + left*(entry-width) + (length-right)*(exit-width);
            double actual = Math.Abs(edges.Sum(e => X(e.GetEndPoint(0))*Y(e.GetEndPoint(1)) -
                X(e.GetEndPoint(1))*Y(e.GetEndPoint(0))))*.5;
            if (Math.Abs(area-actual)>.0001 || width<=0 || right<=left || entry<=width || exit<=width ||
                edges.Cast<Line>().Any(e => Math.Min(Math.Abs(e.Direction.DotProduct(x)), Math.Abs(e.Direction.DotProduct(y)))>1e-6))
                throw new InvalidOperationException("Biên Stair không khớp ba đoạn chữ U.");
            var first = steps.Where(s => s.Max(X)<=left+.01 && s.Min(Y)>=width-.01).ToList();
            var middle = steps.Where(s => s.Min(X)>=left-.01 && s.Max(X)<=right+.01).ToList();
            var last = steps.Where(s => s.Min(X)>=right-.01 && s.Min(Y)>=width-.01).ToList();
            if (first.Count==0 || middle.Count<2 || last.Count==0 || first.Last()[0].Z>=middle.First()[0].Z ||
                middle.Last()[0].Z>=last.First()[0].Z)
                throw new InvalidOperationException("Không phân tách được mặt bậc ba đoạn.");
            double high = middle.Last()[0].Z-gap;
            double pitch = run.GetStairs().ActualRiserHeight/run.GetStairs().ActualTreadDepth;
            double low = first.Min(s => s[0].Z-gap+pitch*Math.Max(0,s.Min(Y)-width-Joint(pitch)));
            double midPitch = (high-low)/(right-left);
            double Joint(double slope) => thickness*slope/(Math.Sqrt(1+slope*slope)+1);
            double j = Joint(pitch), k = Joint(midPitch);
            double startZ = low-pitch*(entry-width-j);
            double endZ = high+pitch*(exit-width);
            // Limit each incline against every observed tread corner.
            foreach (var s in steps)
            {
                double z = s[0].Z-gap;
                double top = s.Max(v => X(v)<=left+.001 ? low-pitch*Math.Max(0,Y(v)-width-j) :
                    X(v)>=right-.001 ? high+pitch*Math.Max(0,Y(v)-width) : low+midPitch*(X(v)-left));
                if (top>z+.001) throw new InvalidOperationException("Bản chữ U giao mặt bậc tại cao độ " + Math.Round((z+gap)*304.8));
            }
            Solid Strip(XYZ origin, XYZ axis, XYZ across, double span, params (double u,double z)[] section)
            {
                var vertices = section.Select(v => origin+axis*v.u+XYZ.BasisZ*v.z).ToList();
                var loop = new CurveLoop();
                for(int i=0;i<vertices.Count;i++) loop.Append(Line.CreateBound(vertices[i],vertices[(i+1)%vertices.Count]));
                return GeometryCreationUtilities.CreateExtrusionGeometry(new[]{loop},across,span,opts);
            }
            double vertical = thickness*Math.Sqrt(1+pitch*pitch);
            var a = Strip(o,y,x,left,(width,low),(width+j,low),(entry,startZ),
                (entry,startZ-vertical),(width,low-thickness));
            var b = Strip(o,x,y,width,(0,low),(left,low),(right,high),(length,high),
                (length,high-thickness),(right+k,high-thickness),(left+k,low-thickness),(0,low-thickness));
            var c = Strip(o+x*right,y,x,length-right,(width,high),(exit,endZ),
                (exit,endZ-vertical),(width+j,high-thickness),(width,high-thickness));
            var slab = BooleanOperationsUtils.ExecuteBooleanOperation(
                BooleanOperationsUtils.ExecuteBooleanOperation(a,b,BooleanOperationsType.Union),c,BooleanOperationsType.Union);
            if (SolidUtils.SplitVolumes(slab).Count!=1 || Math.Abs(slab.Volume-a.Volume-b.Volume-c.Volume)>.0001)
                throw new InvalidOperationException("Không nối được ba đoạn bản thang.");
            return slab;
        }
    }
}
